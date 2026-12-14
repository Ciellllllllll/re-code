using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GhostTextVsix.Completion;

namespace RecodeBench;

/// <summary>
/// 実在する C/C++ の行を伏せて補完させ、一致率と応答時間を測る。
/// 使い方: RecodeBench &lt;ソースのフォルダー&gt; [--server URL] [--count N] [--seed N] [--no-related] [--show]
/// </summary>
internal static class Program
{
    private const int MaxPrefixLines = 256;
    private const int MaxSuffixLines = 64;
    private const int MaxRelatedLength = 12000;

    // 短い行や include は当てても価値が低いので、出題しない。
    private const int MinLineLength = 8;

    private static readonly string[] Extensions = { ".c", ".cc", ".cpp", ".cxx", ".h", ".hpp" };

    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || !Directory.Exists(args[0]))
        {
            await Console.Error.WriteLineAsync(
                "使い方: RecodeBench <ソースのフォルダー> [--server URL] [--count N] [--seed N] [--no-related] [--show]");
            return 1;
        }

        var client = new InfillClient(new Uri(GetOption(args, "--server", "http://127.0.0.1:8080")));
        var count = int.Parse(GetOption(args, "--count", "100"));
        var random = new Random(int.Parse(GetOption(args, "--seed", "1")));
        var usesRelated = !args.Contains("--no-related");
        var shows = args.Contains("--show");

        if (!await client.IsReadyAsync(CancellationToken.None))
        {
            await Console.Error.WriteLineAsync("llama-server に接続できません。");
            return 1;
        }

        var results = new List<Result>();
        foreach (var question in CreateQuestions(args[0], random).Take(count))
        {
            // 直前の行で一度補完させ、続けて書いているときと同じキャッシュの状態を作る。
            await client.CompleteAsync(question.CreateContext(usesRelated, isWarmUp: true), null, CancellationToken.None);

            var context = question.CreateContext(usesRelated, isWarmUp: false);
            var watch = Stopwatch.StartNew();
            var firstShown = TimeSpan.Zero;
            var suggestion = await client.CompleteAsync(
                context,
                _ => firstShown = watch.Elapsed,
                CancellationToken.None);
            var total = watch.Elapsed;

            var result = new Result(question, suggestion, firstShown == TimeSpan.Zero ? total : firstShown, total);
            results.Add(result);
            if (shows)
            {
                Print(result);
            }
        }

        PrintSummary("行頭から1行", results.Where(result => result.Question.IsLineStart).ToList());
        PrintSummary("行の途中から", results.Where(result => !result.Question.IsLineStart).ToList());
        PrintSummary("全体", results);
        return 0;
    }

    private static IEnumerable<Question> CreateQuestions(string directory, Random random)
    {
        var files = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Where(path => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .Where(PathFilter.IsAllowed)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();

        while (files.Count > 0)
        {
            var path = files[random.Next(files.Count)];
            var lines = CompletionContext.NormalizeNewLines(SourceFile.ReadAllText(path)).Split('\n');
            var lineNumber = random.Next(lines.Length);
            var line = lines[lineNumber].TrimEnd();
            var content = line.Trim();
            if (lineNumber == 0
                || content.Length < MinLineLength
                || content.StartsWith("#", StringComparison.Ordinal)
                || content.StartsWith("//", StringComparison.Ordinal)
                || content.StartsWith("*", StringComparison.Ordinal))
            {
                continue;
            }

            // 半分は行頭から、残りは行の途中の単語の切れ目から出題する。
            var indent = line.Length - line.TrimStart().Length;
            var column = random.Next(2) == 0 ? indent : PickWordBoundary(line, indent, random);
            yield return new Question(path, lines, lineNumber, column);
        }
    }

    private static int PickWordBoundary(string line, int indent, Random random)
    {
        var boundaries = Enumerable.Range(indent + 1, line.Length - indent - 3)
            .Where(i => Suggestion.IsWordCharacter(line[i - 1]) != Suggestion.IsWordCharacter(line[i]))
            .Where(i => line[i - 1] != ' ')
            .ToList();
        return boundaries.Count == 0 ? indent : boundaries[random.Next(boundaries.Count)];
    }

    private static void Print(Result result)
    {
        var mark = result.IsExact ? "○" : "×";
        Console.WriteLine($"{mark} {result.Question.Location}  {result.Total.TotalMilliseconds:0}ms");
        Console.WriteLine($"   入力: {result.Question.Typed}");
        Console.WriteLine($"   正解: {result.Question.Expected}");
        Console.WriteLine($"   補完: {result.Suggestion?.Text.Replace("\n", "\n         ") ?? "(なし)"}");
    }

    private static void PrintSummary(string title, IReadOnlyList<Result> results)
    {
        if (results.Count == 0)
        {
            return;
        }

        var shown = results.Where(result => result.Suggestion != null).ToList();
        Console.WriteLine(
            $"{title}: {results.Count}問"
            + $" / 完全一致 {Percent(results.Count(result => result.IsExact), results.Count)}"
            + $" / 表示 {Percent(shown.Count, results.Count)}"
            + $" / 最初の単語が一致 {Percent(results.Count(result => result.IsFirstWordCorrect), results.Count)}"
            + $" / 1行目まで p50 {Percentile(results, 0.5, r => r.FirstShown):0}ms p95 {Percentile(results, 0.95, r => r.FirstShown):0}ms"
            + $" / 全体 p50 {Percentile(results, 0.5, r => r.Total):0}ms p95 {Percentile(results, 0.95, r => r.Total):0}ms");
    }

    private static string Percent(int value, int total)
    {
        return $"{100.0 * value / total:0.0}%";
    }

    private static double Percentile(IReadOnlyList<Result> results, double ratio, Func<Result, TimeSpan> selector)
    {
        var sorted = results.Select(result => selector(result).TotalMilliseconds).OrderBy(value => value).ToList();
        return sorted[(int)Math.Ceiling(ratio * sorted.Count) - 1];
    }

    private static string GetOption(string[] args, string name, string defaultValue)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : defaultValue;
    }

    /// <summary>
    /// 1問分。lineNumber 行の column 以降を伏せる。
    /// </summary>
    private sealed class Question
    {
        private static readonly RelatedFileCollector Collector = new();

        private readonly string _path;
        private readonly string[] _lines;
        private readonly int _lineNumber;
        private readonly int _column;

        public Question(string path, string[] lines, int lineNumber, int column)
        {
            _path = path;
            _lines = lines;
            _lineNumber = lineNumber;
            _column = column;
        }

        public bool IsLineStart => string.IsNullOrWhiteSpace(Typed);

        public string Typed => _lines[_lineNumber].Substring(0, _column);

        public string Expected => _lines[_lineNumber].Substring(_column).TrimEnd();

        public string Location => $"{Path.GetFileName(_path)}:{_lineNumber + 1}";

        public CompletionContext CreateContext(bool usesRelated, bool isWarmUp)
        {
            var first = CompletionContext.GetFirstLine(_lineNumber, MaxPrefixLines);
            var before = _lines.Skip(first).Take(_lineNumber - first).ToList();
            var current = isWarmUp ? string.Empty : Typed;
            if (isWarmUp && before.Count > 0)
            {
                before.RemoveAt(before.Count - 1);
            }

            var left = string.Concat(before.Select(line => line + "\n")) + current;
            var right = "\n" + string.Join("\n", _lines.Skip(_lineNumber + 1).Take(MaxSuffixLines));
            var related = usesRelated
                ? Collector.Collect(_path, string.Join("\n", _lines), Array.Empty<string>(), MaxRelatedLength)
                : Array.Empty<RelatedFile>();
            return CompletionContext.Create(left + right, left.Length, related);
        }
    }

    private sealed class Result
    {
        public Result(Question question, Suggestion suggestion, TimeSpan firstShown, TimeSpan total)
        {
            Question = question;
            Suggestion = suggestion;
            FirstShown = firstShown;
            Total = total;
        }

        public Question Question { get; }

        public Suggestion Suggestion { get; }

        public TimeSpan FirstShown { get; }

        public TimeSpan Total { get; }

        public string FirstLine => Suggestion?.Text.Split('\n')[0].TrimEnd() ?? string.Empty;

        public bool IsExact => RemoveSpaces(FirstLine) == RemoveSpaces(Question.Expected);

        // 空白の入れ方の違いは、コードの正しさに影響しないので無視する。
        private static string RemoveSpaces(string text)
        {
            return string.Concat(text.Where(character => !char.IsWhiteSpace(character)));
        }

        public bool IsFirstWordCorrect
        {
            get
            {
                var length = Suggestion?.GetNextWordLength() ?? 0;
                return length > 0
                    && Question.Expected.StartsWith(Suggestion.Text.Substring(0, length), StringComparison.Ordinal);
            }
        }
    }
}
