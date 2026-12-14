using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GhostTextVsix.Completion;

/// <summary>
/// 秘密情報のファイルと、ビルドで生成されたファイルを補完の対象から外す。
/// </summary>
internal static class PathFilter
{
    private static readonly string[] ExcludedNamePrefixes = { ".env.", "secrets.", "credentials." };

    private static readonly HashSet<string> ExcludedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".env", ".key", ".pem", ".pfx", ".cer", ".crt"
    };

    private static readonly HashSet<string> ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", "build", "out", "x64", "x86", "Debug", "Release", ".vscode", "node_modules", "vcpkg_installed"
    };

    public static bool IsAllowed(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        // ".env" は Path.GetExtension でも ".env" になるので、拡張子の一覧で判定できる。
        var fileName = Path.GetFileName(filePath);
        if (ExcludedExtensions.Contains(Path.GetExtension(fileName))
            || ExcludedNamePrefixes.Any(prefix => fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var directories = (Path.GetDirectoryName(filePath) ?? string.Empty).Split('\\', '/');
        return !directories.Any(ExcludedDirectories.Contains);
    }
}
