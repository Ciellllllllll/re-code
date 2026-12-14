using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace GhostTextVsix.LocalAi;

/// <summary>
/// llama-server を入れておく、Windows のジョブオブジェクト。
/// 「最後のハンドルが閉じたら中のプロセスを終了する」設定にしてあるので、
/// Visual Studio が強制終了しても、OS が llama-server を終了させる。
/// 名前付きなので複数の Visual Studio で共有でき、最後の1つが閉じるまで動き続ける。
/// </summary>
internal sealed class SharedJob : IDisposable
{
    private const int BasicAccountingInformation = 1;
    private const int ExtendedLimitInformation = 9;
    private const uint KillOnJobClose = 0x2000;
    private const int AccessDenied = 5;

    // KillAll の後片付けは、大きなモデルでも1秒ほどで終わる。
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(10);

    private readonly SafeFileHandle _handle;

    public SharedJob(string name)
    {
        _handle = NativeMethods.CreateJobObject(IntPtr.Zero, name);
        ThrowIfFailed(!_handle.IsInvalid);

        var limits = default(NativeMethods.ExtendedLimits);
        limits.Basic.LimitFlags = KillOnJobClose;
        ThrowIfFailed(NativeMethods.SetInformationJobObject(
            _handle, ExtendedLimitInformation, ref limits, Marshal.SizeOf(limits)));
    }

    public bool HasProcess
    {
        get
        {
            ThrowIfFailed(NativeMethods.QueryInformationJobObject(
                _handle,
                BasicAccountingInformation,
                out var accounting,
                Marshal.SizeOf<NativeMethods.BasicAccounting>(),
                IntPtr.Zero));
            return accounting.ActiveProcesses > 0;
        }
    }

    /// <summary>
    /// プロセスを入れる。KillAll の直後は、OS が終了したプロセスを片付け終えるまで拒否されるので、入るまで待つ。
    /// </summary>
    public void Add(Process process)
    {
        var watch = Stopwatch.StartNew();
        while (!NativeMethods.AssignProcessToJobObject(_handle, process.SafeHandle))
        {
            var error = Marshal.GetLastWin32Error();
            if (error != AccessDenied || process.HasExited || watch.Elapsed > CleanupTimeout)
            {
                throw new Win32Exception(error);
            }

            Thread.Sleep(50);
        }
    }

    public void KillAll()
    {
        ThrowIfFailed(NativeMethods.TerminateJobObject(_handle, 0));
    }

    public void Dispose()
    {
        _handle.Dispose();
    }

    private static void ThrowIfFailed(bool succeeded)
    {
        if (!succeeded)
        {
            throw new Win32Exception();
        }
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern SafeFileHandle CreateJobObject(IntPtr attributes, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetInformationJobObject(
            SafeFileHandle job, int informationClass, ref ExtendedLimits information, int length);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool QueryInformationJobObject(
            SafeFileHandle job, int informationClass, out BasicAccounting information, int length, IntPtr returnLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);

        [StructLayout(LayoutKind.Sequential)]
        public struct BasicAccounting
        {
            public long TotalUserTime;
            public long TotalKernelTime;
            public long ThisPeriodTotalUserTime;
            public long ThisPeriodTotalKernelTime;
            public uint TotalPageFaultCount;
            public uint TotalProcesses;
            public uint ActiveProcesses;
            public uint TotalTerminatedProcesses;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BasicLimits
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct IoCounters
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ExtendedLimits
        {
            public BasicLimits Basic;
            public IoCounters Io;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }
    }
}
