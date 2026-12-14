using System;
using System.Globalization;
using System.Linq;
using System.Security;
using Microsoft.Win32;

namespace GhostTextVsix.LocalAi;

/// <summary>
/// GPU 専用メモリの容量を調べる。
/// </summary>
internal static class VideoMemory
{
    private const string DisplayAdaptersKey =
        @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    /// <summary>
    /// 最も大きい GPU の専用メモリをバイト数で返す。分からなければ 0 を返す。
    /// 内蔵 GPU がメインメモリから借りる分は含まない。
    /// </summary>
    public static long GetDedicatedBytes()
    {
        using (var adapters = Registry.LocalMachine.OpenSubKey(DisplayAdaptersKey))
        {
            if (adapters == null)
            {
                return 0;
            }

            // GPU は "0000" のような4桁の番号で並んでいる。
            return adapters.GetSubKeyNames()
                .Where(name => int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                .Select(name => ReadMemorySize(adapters, name))
                .DefaultIfEmpty(0)
                .Max();
        }
    }

    private static long ReadMemorySize(RegistryKey adapters, string name)
    {
        try
        {
            using (var adapter = adapters.OpenSubKey(name))
            {
                // 型はドライバーによって異なる。
                switch (adapter?.GetValue("HardwareInformation.qwMemorySize"))
                {
                    case long size:
                        return size;
                    case byte[] { Length: 8 } bytes:
                        return BitConverter.ToInt64(bytes, 0);
                    default:
                        return 0;
                }
            }
        }
        catch (SecurityException)
        {
            return 0;
        }
    }
}
