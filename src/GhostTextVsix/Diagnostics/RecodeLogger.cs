using System;
using System.ComponentModel.Composition;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace GhostTextVsix.Diagnostics;

/// <summary>
/// エラーだけを出力ウィンドウの「re:code」に書く。ソースコードの内容は書かない。
/// </summary>
[Export]
internal sealed class RecodeLogger
{
    private static Guid _paneGuid = new("6F0B1C0E-9C53-4B0F-8E0B-6B1C0F3A7D52");

    private IVsOutputWindowPane _pane;

    public void Initialize(IVsOutputWindow outputWindow)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        ErrorHandler.ThrowOnFailure(outputWindow.CreatePane(ref _paneGuid, "re:code", 1, 0));
        ErrorHandler.ThrowOnFailure(outputWindow.GetPane(ref _paneGuid, out _pane));
    }

    public void Error(string message, Exception exception)
    {
        // どのスレッドからでも呼べるメソッドなので、UI スレッドに切り替えて入力を止める必要はない。
#pragma warning disable VSTHRD010
        _pane?.OutputStringThreadSafe(
            $"[{DateTime.Now:HH:mm:ss}] {message} {exception.GetType().Name}: {exception.Message}{Environment.NewLine}");
#pragma warning restore VSTHRD010
    }
}
