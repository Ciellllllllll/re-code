using System;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.TextManager.Interop;

namespace GhostTextVsix.Editor;

/// <summary>
/// 補完の表示中だけ、Tab（すべて確定）、Ctrl+→（次の単語まで確定）、Esc（消す）を受け取る。
/// キーではなくコマンドで判定するので、ショートカットを変えている場合もそのまま働く。
/// </summary>
internal sealed class GhostTextCommandFilter : IOleCommandTarget
{
    private readonly GhostTextController _controller;
    private readonly IOleCommandTarget _next;

    private GhostTextCommandFilter(GhostTextController controller, IVsTextView textView)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _controller = controller;
        ErrorHandler.ThrowOnFailure(textView.AddCommandFilter(this, out _next));
    }

    public static void Attach(GhostTextController controller, IVsTextView textView)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _ = new GhostTextCommandFilter(controller, textView);
    }

    public int QueryStatus(ref Guid commandGroup, uint commandCount, OLECMD[] commands, IntPtr text)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        return _next.QueryStatus(ref commandGroup, commandCount, commands, text);
    }

    public int Exec(ref Guid commandGroup, uint commandId, uint options, IntPtr input, IntPtr output)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (_controller.IsVisible && commandGroup == VSConstants.VSStd2K && TryHandle((VSConstants.VSStd2KCmdID)commandId))
        {
            return VSConstants.S_OK;
        }

        var result = _next.Exec(ref commandGroup, commandId, options, input, output);
        if (commandGroup == VSConstants.VSStd2K && IsTyping((VSConstants.VSStd2KCmdID)commandId))
        {
            _controller.NotifyTyped();
        }

        return result;
    }

    private static bool IsTyping(VSConstants.VSStd2KCmdID command)
    {
        return command is VSConstants.VSStd2KCmdID.TYPECHAR or VSConstants.VSStd2KCmdID.TAB;
    }

    private bool TryHandle(VSConstants.VSStd2KCmdID command)
    {
        switch (command)
        {
            case VSConstants.VSStd2KCmdID.TAB:
                _controller.AcceptAll();
                return true;
            case VSConstants.VSStd2KCmdID.WORDNEXT:
                _controller.AcceptNextWord();
                return true;
            case VSConstants.VSStd2KCmdID.CANCEL:
                _controller.Dismiss();
                return true;
            default:
                return false;
        }
    }
}
