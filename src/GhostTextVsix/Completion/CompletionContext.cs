using System;
using System.Collections.Generic;

namespace GhostTextVsix.Completion;

/// <summary>
/// モデルに渡す文脈。改行はすべて "\n" に揃えて持つ。
/// </summary>
internal sealed class CompletionContext
{
    // 先頭行をこの行数の倍数に揃える。1行進むたびに先頭がずれると、
    // サーバー側のプロンプトキャッシュが毎回無効になるため。
    private const int AnchorLines = 64;

    private CompletionContext(
        string before,
        string linePrefix,
        string lineSuffix,
        string after,
        IReadOnlyList<RelatedFile> relatedFiles)
    {
        Before = before;
        LinePrefix = linePrefix;
        LineSuffix = lineSuffix;
        After = after;
        RelatedFiles = relatedFiles;
    }

    /// <summary>カーソル行より前の行。空でなければ改行で終わる。</summary>
    public string Before { get; }

    /// <summary>行頭からカーソルまで。</summary>
    public string LinePrefix { get; }

    /// <summary>カーソルから行末まで。</summary>
    public string LineSuffix { get; }

    /// <summary>カーソル行より後ろの行。</summary>
    public string After { get; }

    public IReadOnlyList<RelatedFile> RelatedFiles { get; }

    /// <summary>カーソルの左が空白だけか。字下げはモデルに決めさせる。</summary>
    public bool IsLineStart => string.IsNullOrWhiteSpace(LinePrefix);

    /// <summary>カーソルの右に文字があるか。ある場合は1行だけ補完する。</summary>
    public bool IsMidLine => !string.IsNullOrWhiteSpace(LineSuffix);

    /// <summary>
    /// 文脈として読む最初の行番号を返す。
    /// </summary>
    public static int GetFirstLine(int caretLine, int maxPrefixLines)
    {
        var anchor = Math.Min(AnchorLines, maxPrefixLines);
        var overflow = caretLine - maxPrefixLines;
        return overflow <= 0 ? 0 : (overflow + anchor - 1) / anchor * anchor;
    }

    /// <summary>
    /// 切り出した文字列とカーソル位置から文脈を作る。
    /// </summary>
    public static CompletionContext Create(string window, int caret, IReadOnlyList<RelatedFile> relatedFiles)
    {
        var left = NormalizeNewLines(window.Substring(0, caret));
        var right = NormalizeNewLines(window.Substring(caret));

        var lineStart = left.LastIndexOf('\n') + 1;
        var lineEnd = right.IndexOf('\n');

        return new CompletionContext(
            left.Substring(0, lineStart),
            left.Substring(lineStart),
            lineEnd < 0 ? right : right.Substring(0, lineEnd),
            lineEnd < 0 ? string.Empty : right.Substring(lineEnd + 1),
            relatedFiles);
    }

    /// <summary>
    /// 補完を確定した後の文脈を作る。続きの先読みに使う。
    /// </summary>
    public CompletionContext Advance(Suggestion suggestion)
    {
        var left = Before + suggestion.GetFirstLinePrefix(LinePrefix) + suggestion.Text;
        return Create(left + LineSuffix + "\n" + After, left.Length, RelatedFiles);
    }

    public CompletionContext WithRelatedFiles(IReadOnlyList<RelatedFile> relatedFiles)
    {
        return new CompletionContext(Before, LinePrefix, LineSuffix, After, relatedFiles);
    }

    public static string NormalizeNewLines(string text)
    {
        return text.Replace("\r\n", "\n").Replace('\r', '\n');
    }
}

/// <summary>
/// 補完の参考としてモデルに渡す、編集中ではないファイル。
/// </summary>
internal sealed class RelatedFile
{
    public RelatedFile(string name, string text)
    {
        Name = name;
        Text = text;
    }

    public string Name { get; }

    public string Text { get; }
}
