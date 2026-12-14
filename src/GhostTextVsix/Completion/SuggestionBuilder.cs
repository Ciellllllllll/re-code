using System;
using System.Collections.Generic;
using System.Linq;

namespace GhostTextVsix.Completion;

/// <summary>
/// モデルの出力を、そのまま確定できる補完に整える。
/// </summary>
internal static class SuggestionBuilder
{
    /// <summary>
    /// 補完を作る。表示する価値がなければ null を返す。
    /// </summary>
    /// <param name="generated">モデルの出力。</param>
    /// <param name="context">補完を頼んだときの文脈。</param>
    /// <param name="isCutOff">生成量の上限で打ち切られたか。最後の行は書きかけの可能性がある。</param>
    public static Suggestion Build(string generated, CompletionContext context, bool isCutOff)
    {
        var text = CompletionContext.NormalizeNewLines(generated);

        // 行の途中では1行だけ使い、カーソルの右にある文字と重なる部分を除く。
        if (context.IsMidLine)
        {
            var firstLine = text.Split('\n')[0];
            var inline = CutAtExistingCloser(firstLine, context);
            inline = RemoveRepeatedLineSuffix(inline, context.LineSuffix);
            return string.IsNullOrWhiteSpace(inline) ? null : new Suggestion(null, inline);
        }

        // 行頭では、先頭の空行を飛ばして今の行から書き始める。
        if (context.IsLineStart)
        {
            text = RemoveLeadingBlankLines(text);
        }

        var prefix = context.IsLineStart ? string.Empty : context.LinePrefix;
        text = text.Substring(0, FindBlockEnd(prefix, text, context.After));
        var lines = text.Split('\n').ToList();
        if (isCutOff && lines.Count > 1)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        RemoveRepeatedFollowingLines(lines, prefix, context.After);
        text = string.Join("\n", lines).TrimEnd();
        if (text.Length == 0)
        {
            return null;
        }

        if (!context.IsLineStart)
        {
            return new Suggestion(null, text);
        }

        var indentLength = Suggestion.SkipIndent(text, 0);
        return new Suggestion(text.Substring(0, indentLength), text.Substring(indentLength));
    }

    /// <summary>
    /// これ以上生成しても補完に使わないかを返す。使わない分の生成を早く止めるために使う。
    /// </summary>
    public static bool IsComplete(string generated, CompletionContext context)
    {
        var text = CompletionContext.NormalizeNewLines(generated);
        if (context.IsMidLine)
        {
            return text.IndexOf('\n') >= 0;
        }

        if (context.IsLineStart)
        {
            text = RemoveLeadingBlankLines(text);
        }

        var prefix = context.IsLineStart ? string.Empty : context.LinePrefix;
        var end = FindBlockEnd(prefix, text, context.After);
        return !string.IsNullOrWhiteSpace(text.Substring(end));
    }

    /// <summary>
    /// ひとまとまりの処理が終わる位置を返す。
    /// 開いた波括弧が閉じた行、または波括弧の外にある空行を、まとまりの終わりとする。
    /// 小さなモデルは同じ行を延々と繰り返すことがあるので、直前と同じ行が来た場合も終わりとする。
    /// カーソルのすぐ下にある行を書き始めた場合も、その先は既存のコードと重なるので終わりとする。
    /// </summary>
    private static int FindBlockEnd(string prefix, string text, string after)
    {
        var followingLine = after.Split('\n').FirstOrDefault(line => !string.IsNullOrWhiteSpace(line))?.TrimEnd();
        var scanner = new BraceScanner();
        scanner.ReadPrefix(prefix);

        var hasContent = false;
        var previousLine = string.Empty;
        var lineStart = 0;
        while (lineStart < text.Length)
        {
            var lineEnd = text.IndexOf('\n', lineStart);
            lineEnd = lineEnd < 0 ? text.Length : lineEnd;
            var line = text.Substring(lineStart, lineEnd - lineStart);
            var isBlank = string.IsNullOrWhiteSpace(line);

            // 波括弧の外の空行で終わる。
            if (isBlank && hasContent && scanner.Depth <= 0)
            {
                return lineStart;
            }

            // 改行まで届いていない行は、続きが違うかもしれないので比べない。
            // "}" のような記号だけの行は、正しいコードでも続く。
            var fullLine = (lineStart == 0 ? prefix + line : line).TrimEnd();
            var isRepeated = fullLine.Trim() == previousLine || fullLine == followingLine;
            if (lineEnd < text.Length && isRepeated && fullLine.Any(Suggestion.IsWordCharacter))
            {
                return lineStart;
            }

            previousLine = fullLine.Trim();
            var depthBefore = scanner.Depth;
            scanner.Read(line + "\n");
            hasContent |= !isBlank;

            // 波括弧が閉じた行で終わる。else などが続く場合は、まとまりの途中とみなす。
            var hasClosed = scanner.Depth <= 0 && scanner.Depth < depthBefore;
            if (hasClosed && !ContinuesStatement(text, lineEnd))
            {
                return lineEnd;
            }

            lineStart = lineEnd + 1;
        }

        return text.Length;
    }

    private static bool ContinuesStatement(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        return StartsWithWord(text, index, "else")
            || StartsWithWord(text, index, "catch")
            || StartsWithWord(text, index, "while");
    }

    private static bool StartsWithWord(string text, int index, string word)
    {
        if (string.CompareOrdinal(text, index, word, 0, word.Length) != 0)
        {
            return false;
        }

        var end = index + word.Length;
        return end >= text.Length || !Suggestion.IsWordCharacter(text[end]);
    }

    private static string RemoveLeadingBlankLines(string text)
    {
        var start = 0;
        for (var i = 0; i < text.Length && char.IsWhiteSpace(text[i]); i++)
        {
            if (text[i] == '\n')
            {
                start = i + 1;
            }
        }

        return text.Substring(start);
    }

    /// <summary>
    /// 補完の末尾が、カーソル行より後ろの行をそのまま繰り返していれば取り除く。
    /// </summary>
    private static void RemoveRepeatedFollowingLines(List<string> lines, string prefix, string after)
    {
        var following = after.Split('\n')
            .Select(line => line.TrimEnd())
            .Where(line => line.Length > 0)
            .Take(lines.Count)
            .ToList();

        for (var i = 0; i < lines.Count; i++)
        {
            var tail = lines
                .Skip(i)
                .Select((line, offset) => (i + offset == 0 ? prefix + line : line).TrimEnd())
                .Where(line => line.Length > 0)
                .ToList();
            if (tail.Count == 0)
            {
                return;
            }

            if (tail.SequenceEqual(following.Take(tail.Count)))
            {
                lines.RemoveRange(i, lines.Count - i);
                return;
            }
        }
    }

    /// <summary>
    /// カーソルの右にすでにある閉じ括弧や引用符を、補完が書き直そうとしたら、その手前で切る。
    /// エディターが自動で閉じた "foo(|)" に "a, b) {" を入れて、括弧が余るのを防ぐ。
    /// </summary>
    private static string CutAtExistingCloser(string text, CompletionContext context)
    {
        var existing = context.LineSuffix.TrimStart()[0];
        var isInString = IsInsideString(context.LinePrefix);
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
            }
            else if (text[i] == '"')
            {
                if (isInString && depth == 0 && existing == '"')
                {
                    return text.Substring(0, i);
                }

                isInString = !isInString;
            }
            else if (isInString)
            {
                continue;
            }
            else if (text[i] is '(' or '[' or '{')
            {
                depth++;
            }
            else if (IsCloser(text[i]))
            {
                if (depth == 0 && text[i] == existing)
                {
                    return text.Substring(0, i);
                }

                depth--;
            }
        }

        return text;
    }

    private static bool IsInsideString(string linePrefix)
    {
        var isInside = false;
        for (var i = 0; i < linePrefix.Length; i++)
        {
            if (linePrefix[i] == '\\')
            {
                i++;
            }
            else if (linePrefix[i] == '"')
            {
                isInside = !isInside;
            }
        }

        return isInside;
    }

    /// <summary>
    /// 補完の末尾が、カーソルの右にある文字（閉じ括弧や ";" など）と重なっていれば取り除く。
    /// </summary>
    private static string RemoveRepeatedLineSuffix(string text, string lineSuffix)
    {
        var suffix = lineSuffix.Trim();
        var trimmed = text.TrimEnd();
        for (var length = Math.Min(suffix.Length, trimmed.Length); length > 0; length--)
        {
            var overlap = suffix.Substring(0, length);
            if (!trimmed.EndsWith(overlap, StringComparison.Ordinal))
            {
                continue;
            }

            // 途中までしか重なっていない場合は、閉じ括弧か ";" から始まるものだけを重複とみなす。
            if (length < suffix.Length && !IsCloser(overlap[0]) && overlap[0] != ';')
            {
                continue;
            }

            // "foo(|)" に "bar(a)" を入れる場合、末尾の ")" は補完自身の括弧なので残す。
            var rest = trimmed.Substring(0, trimmed.Length - length);
            if (overlap.Any(IsCloser) && CountUnclosed(rest) > 0)
            {
                continue;
            }

            return rest;
        }

        return text;
    }

    private static int CountUnclosed(string text)
    {
        return text.Count(character => character is '(' or '[' or '{') - text.Count(IsCloser);
    }

    private static bool IsCloser(char character)
    {
        return character is ')' or ']' or '}';
    }

    /// <summary>
    /// 文字列とコメントを除いて、波括弧の深さを数える。
    /// </summary>
    private sealed class BraceScanner
    {
        private bool _inBlockComment;

        public int Depth { get; private set; }

        /// <summary>
        /// カーソルより左を読む。"} else {" の先頭のような、前の行に対する閉じ括弧は数えない。
        /// </summary>
        public void ReadPrefix(string text)
        {
            var firstOpen = text.IndexOf('{');
            Read(firstOpen < 0 ? string.Empty : text.Substring(firstOpen));
        }

        public void Read(string text)
        {
            for (var i = 0; i < text.Length; i++)
            {
                var next = i + 1 < text.Length ? text[i + 1] : '\0';
                if (_inBlockComment)
                {
                    if (text[i] == '*' && next == '/')
                    {
                        _inBlockComment = false;
                        i++;
                    }

                    continue;
                }

                switch (text[i])
                {
                    case '/' when next == '/':
                        var lineEnd = text.IndexOf('\n', i);
                        i = lineEnd < 0 ? text.Length : lineEnd;
                        break;
                    case '/' when next == '*':
                        _inBlockComment = true;
                        i++;
                        break;
                    case '"':
                        i = SkipLiteral(text, i);
                        break;
                    case '\'' when i == 0 || !char.IsLetterOrDigit(text[i - 1]):
                        // 1'000 のような桁区切りは文字リテラルではない。
                        i = SkipLiteral(text, i);
                        break;
                    case '{':
                        Depth++;
                        break;
                    case '}':
                        Depth--;
                        break;
                }
            }
        }

        private static int SkipLiteral(string text, int start)
        {
            for (var i = start + 1; i < text.Length && text[i] != '\n'; i++)
            {
                if (text[i] == '\\')
                {
                    i++;
                }
                else if (text[i] == text[start])
                {
                    return i;
                }
            }

            return start;
        }
    }
}
