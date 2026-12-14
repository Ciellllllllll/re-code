using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;

namespace GhostTextVsix.Editor;

/// <summary>
/// 最近編集していたファイル。UI スレッドで使う。
/// </summary>
[Export]
internal sealed class RecentFiles
{
    private const int MaxFiles = 4;

    private readonly List<string> _paths = new();

    /// <summary>新しい順の一覧。</summary>
    public IReadOnlyList<string> Paths => _paths.ToArray();

    public void Add(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        _paths.RemoveAll(other => string.Equals(other, path, StringComparison.OrdinalIgnoreCase));
        _paths.Insert(0, path);
        if (_paths.Count > MaxFiles)
        {
            _paths.RemoveAt(MaxFiles);
        }
    }
}
