using System;
using System.Collections.Generic;

namespace GhostTextVsix.Completion;

/// <summary>
/// 最近の補完を覚えておく。同じ場所に戻ったときや、補完の途中まで打ったときに再利用する。
/// </summary>
internal sealed class SuggestionCache
{
    private const int MaxEntries = 64;

    // 同じ場所かどうかの判定に使う、前後の文字数。
    private const int ContextLength = 256;

    // 補完は長くても十数行なので、それより前の行から始まった補完は探さない。
    private const int MaxLinesBack = 16;

    private readonly LinkedList<Entry> _entries = new();
    private readonly object _lock = new();

    public void Add(CompletionContext context, Suggestion suggestion)
    {
        var entry = new Entry(
            GetTail(context.Before, context.Before.Length),
            context.LinePrefix,
            GetFollowing(context),
            suggestion);

        lock (_lock)
        {
            _entries.AddFirst(entry);
            if (_entries.Count > MaxEntries)
            {
                _entries.RemoveLast();
            }
        }
    }

    /// <summary>
    /// 今のカーソル位置で使える補完を返す。なければ null を返す。
    /// </summary>
    public Suggestion Find(CompletionContext context)
    {
        var left = context.Before + context.LinePrefix;
        var following = GetFollowing(context);

        lock (_lock)
        {
            // 補完を出した行を、カーソル行から上へ順に仮定して探す。
            var lineStart = context.Before.Length;
            for (var i = 0; i < MaxLinesBack; i++)
            {
                var before = GetTail(left, lineStart);
                var typed = left.Substring(lineStart);
                foreach (var entry in _entries)
                {
                    if (entry.Before != before || entry.Following != following)
                    {
                        continue;
                    }

                    var rest = entry.Suggestion.Follow(entry.LinePrefix, typed);
                    if (rest != null && !rest.IsEmpty)
                    {
                        return rest;
                    }
                }

                if (lineStart == 0)
                {
                    return null;
                }

                lineStart = lineStart < 2 ? 0 : left.LastIndexOf('\n', lineStart - 2) + 1;
            }
        }

        return null;
    }

    private static string GetTail(string text, int end)
    {
        var start = Math.Max(0, end - ContextLength);
        return text.Substring(start, end - start);
    }

    private static string GetFollowing(CompletionContext context)
    {
        var after = context.After;
        return context.LineSuffix.TrimEnd() + "\n" + after.Substring(0, Math.Min(ContextLength, after.Length));
    }

    private sealed class Entry
    {
        public Entry(string before, string linePrefix, string following, Suggestion suggestion)
        {
            Before = before;
            LinePrefix = linePrefix;
            Following = following;
            Suggestion = suggestion;
        }

        public string Before { get; }

        public string LinePrefix { get; }

        public string Following { get; }

        public Suggestion Suggestion { get; }
    }
}
