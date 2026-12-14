using System;
using GhostTextVsix.Completion;

namespace GhostTextVsix.Tests;

/// <summary>
/// "|" をカーソル位置とした文字列から、補完の文脈を作る。
/// </summary>
internal static class TestContexts
{
    public static CompletionContext Create(string code)
    {
        var caret = code.IndexOf('|');
        return CompletionContext.Create(code.Remove(caret, 1), caret, Array.Empty<RelatedFile>());
    }
}
