using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace GhostTextVsix.Completion;

/// <summary>
/// 編集中のファイルに関係するファイルを集める。
/// 対象は、対になるヘッダー/ソース、#include しているプロジェクト内のヘッダー、最近開いたファイル。
/// </summary>
internal sealed class RelatedFileCollector
{
    private const int MaxFileLength = 4000;
    private const long MaxReadableBytes = 512 * 1024;

    // #include を探すために遡る、親フォルダーの段数。
    private const int MaxParentLevels = 3;

    private static readonly string[] SourceExtensions = { ".cpp", ".cc", ".cxx", ".c" };
    private static readonly string[] HeaderExtensions = { ".h", ".hpp", ".hh", ".hxx" };
    private static readonly string[] SubDirectories = { string.Empty, "include", "src" };

    private static readonly Regex IncludeRegex = new(
        @"^[ \t]*#[ \t]*include[ \t]*""([^""\r\n]+)""",
        RegexOptions.Multiline | RegexOptions.Compiled);

    private readonly ConcurrentDictionary<string, CachedFile> _cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 関係するファイルを、重要なものほど後ろに並べて返す。モデルは近くにある文脈を重視するため。
    /// </summary>
    /// <param name="filePath">編集中のファイル。</param>
    /// <param name="fileHead">#include を読み取るための、編集中のファイルの先頭部分。</param>
    /// <param name="recentFiles">最近開いたファイル。新しい順。</param>
    /// <param name="maxLength">全体の最大文字数。</param>
    public IReadOnlyList<RelatedFile> Collect(
        string filePath,
        string fileHead,
        IReadOnlyList<string> recentFiles,
        int maxLength)
    {
        var candidates = GetCounterparts(filePath)
            .Concat(GetIncludes(filePath, fileHead))
            .Concat(recentFiles)
            .Where(path => !string.Equals(path, filePath, StringComparison.OrdinalIgnoreCase))
            .Where(PathFilter.IsAllowed)
            .Distinct(StringComparer.OrdinalIgnoreCase);

        var files = new List<RelatedFile>();
        var remaining = maxLength;
        foreach (var path in candidates)
        {
            var text = Read(path);
            if (string.IsNullOrEmpty(text))
            {
                continue;
            }

            if (text.Length > remaining)
            {
                break;
            }

            files.Add(new RelatedFile(Path.GetFileName(path), text));
            remaining -= text.Length;
        }

        files.Reverse();
        return files;
    }

    /// <summary>
    /// コメントと空行を除く。限られた文脈の量を、宣言のために使う。
    /// </summary>
    public static string Compact(string source)
    {
        var text = CompletionContext.NormalizeNewLines(source);
        var result = new StringBuilder(text.Length);
        var index = 0;
        while (index < text.Length)
        {
            var next = index + 1 < text.Length ? text[index + 1] : '\0';
            if (text[index] == '/' && next == '/')
            {
                var end = text.IndexOf('\n', index);
                index = end < 0 ? text.Length : end;
            }
            else if (text[index] == '/' && next == '*')
            {
                var end = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                index = end < 0 ? text.Length : end + 2;
            }
            else if (text[index] == '"')
            {
                // 文字列の中の "//" はコメントではないので、文字列ごと写す。
                var end = FindStringEnd(text, index);
                result.Append(text, index, end - index);
                index = end;
            }
            else
            {
                result.Append(text[index]);
                index++;
            }
        }

        var lines = result.ToString().Split('\n')
            .Select(line => line.TrimEnd())
            .Where(line => line.Length > 0);
        return string.Join("\n", lines);
    }

    private static int FindStringEnd(string text, int start)
    {
        for (var i = start + 1; i < text.Length && text[i] != '\n'; i++)
        {
            if (text[i] == '\\')
            {
                i++;
            }
            else if (text[i] == '"')
            {
                return i + 1;
            }
        }

        return start + 1;
    }

    private static IEnumerable<string> GetCounterparts(string filePath)
    {
        var isSource = SourceExtensions.Contains(Path.GetExtension(filePath), StringComparer.OrdinalIgnoreCase);
        var name = Path.GetFileNameWithoutExtension(filePath);
        return GetSearchDirectories(filePath, 1)
            .SelectMany(directory => (isSource ? HeaderExtensions : SourceExtensions)
                .Select(extension => Path.Combine(directory, name + extension)))
            .Where(File.Exists);
    }

    private static IEnumerable<string> GetIncludes(string filePath, string fileHead)
    {
        var directories = GetSearchDirectories(filePath, MaxParentLevels).ToList();
        foreach (Match match in IncludeRegex.Matches(fileHead))
        {
            var include = match.Groups[1].Value.Replace('/', '\\');

            // 絶対パスは、プロジェクトの外や、ネットワーク上の別の PC を指すことがあるので読まない。
            if (include.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || Path.IsPathRooted(include))
            {
                continue;
            }

            var path = directories
                .Select(directory => Path.Combine(directory, include))
                .FirstOrDefault(File.Exists);
            if (path != null)
            {
                yield return Path.GetFullPath(path);
            }
        }
    }

    private static IEnumerable<string> GetSearchDirectories(string filePath, int parentLevels)
    {
        var directory = Path.GetDirectoryName(filePath);
        for (var i = 0; i <= parentLevels && !string.IsNullOrEmpty(directory); i++)
        {
            foreach (var subDirectory in SubDirectories)
            {
                yield return Path.Combine(directory, subDirectory);
            }

            directory = Path.GetDirectoryName(directory);
        }
    }

    private string Read(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxReadableBytes)
            {
                return null;
            }

            if (_cache.TryGetValue(path, out var cached) && cached.LastWriteTime == info.LastWriteTimeUtc)
            {
                return cached.Text;
            }

            var text = Compact(SourceFile.ReadAllText(path));
            if (text.Length > MaxFileLength)
            {
                text = text.Substring(0, text.LastIndexOf('\n', MaxFileLength) + 1);
            }

            _cache[path] = new CachedFile(info.LastWriteTimeUtc, text);
            return text;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 参考情報なので、読めないファイルは使わずに続ける。
            return null;
        }
    }

    private sealed class CachedFile
    {
        public CachedFile(DateTime lastWriteTime, string text)
        {
            LastWriteTime = lastWriteTime;
            Text = text;
        }

        public DateTime LastWriteTime { get; }

        public string Text { get; }
    }
}
