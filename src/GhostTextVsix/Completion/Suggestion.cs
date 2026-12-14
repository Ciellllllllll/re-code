using System;

namespace GhostTextVsix.Completion;

/// <summary>
/// カーソル位置に表示する補完。改行は "\n" で持つ。
/// </summary>
internal sealed class Suggestion
{
    public Suggestion(string indent, string text)
    {
        Indent = indent;
        Text = text;
    }

    /// <summary>
    /// カーソル行の字下げ。行頭での補完だけが持ち、確定時に既存の空白と置き換える。それ以外は null。
    /// </summary>
    public string Indent { get; }

    /// <summary>カーソルの右に続く文字列。</summary>
    public string Text { get; }

    public bool IsEmpty => Text.Length == 0;

    /// <summary>
    /// 補完を入れる行の、行頭から補完直前までの文字列を返す。
    /// </summary>
    public string GetFirstLinePrefix(string linePrefix)
    {
        return Indent ?? linePrefix;
    }

    /// <summary>
    /// 入力追従。typed（補完を出した行の行頭から、今のカーソルまで）が補完どおりなら、
    /// まだ打っていない残りを返す。違う文字を打っていたら null を返す。
    /// 行頭の空白はエディターの自動字下げで変わるため、比べない。
    /// </summary>
    public Suggestion Follow(string linePrefix, string typed)
    {
        // 補完を出した位置より前まで消したら、消した文字を提案し直すことになるので使わない。
        if (typed.TrimStart().Length < linePrefix.TrimStart().Length)
        {
            return null;
        }

        var expected = GetFirstLinePrefix(linePrefix) + Text;
        var expectedIndex = 0;
        var typedIndex = 0;

        while (true)
        {
            // 行頭の空白を両方とも読み飛ばす。
            var indentStart = expectedIndex;
            expectedIndex = SkipIndent(expected, expectedIndex);
            typedIndex = SkipIndent(typed, typedIndex);
            var lineStart = typedIndex;

            // 行の終わりまで1文字ずつ照合する。
            while (typedIndex < typed.Length && typed[typedIndex] != '\n')
            {
                if (expectedIndex >= expected.Length || expected[expectedIndex] != typed[typedIndex])
                {
                    return null;
                }

                expectedIndex++;
                typedIndex++;
            }

            if (typedIndex == typed.Length)
            {
                var indent = typedIndex == lineStart
                    ? expected.Substring(indentStart, expectedIndex - indentStart)
                    : null;
                return new Suggestion(indent, expected.Substring(expectedIndex));
            }

            // 改行も補完どおりでなければならない。
            if (expectedIndex >= expected.Length || expected[expectedIndex] != '\n')
            {
                return null;
            }

            expectedIndex++;
            typedIndex++;
        }
    }

    /// <summary>
    /// 単語単位の確定で入れる文字数を返す。改行と空白は、次の単語に含める。
    /// </summary>
    public int GetNextWordLength()
    {
        var index = 0;
        while (index < Text.Length && char.IsWhiteSpace(Text[index]))
        {
            index++;
        }

        if (index == Text.Length)
        {
            return index;
        }

        // 識別子はまとめて、記号は連続する分だけ進める。
        var isWord = IsWordCharacter(Text[index]);
        while (index < Text.Length
            && !char.IsWhiteSpace(Text[index])
            && IsWordCharacter(Text[index]) == isWord)
        {
            index++;
        }

        return index;
    }

    public static bool IsWordCharacter(char character)
    {
        return char.IsLetterOrDigit(character) || character == '_';
    }

    public static int SkipIndent(string text, int index)
    {
        while (index < text.Length && (text[index] == ' ' || text[index] == '\t'))
        {
            index++;
        }

        return index;
    }
}
