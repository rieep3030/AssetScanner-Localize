using System;
using System.Collections.Generic;

namespace AssetScanner.Models;

/// <summary>
/// Represents a single entry extracted from a Unity package or archive.
/// </summary>
public sealed class PackageEntry
{
    /// <summary>
    /// Internal path within the package (e.g. "Assets/Scripts/MyScript.cs").
    /// </summary>
    public string Path { get; }

    public AssetType Type { get; }

    /// <summary>
    /// Raw file bytes.
    /// </summary>
    public byte[] Data { get; }

    /// <summary>
    /// UTF-8 decoded text, if the file is textual (C#, shader, YAML, etc.).
    /// </summary>
    public string? Text { get; }

    /// <summary>
    /// The associated .meta file entry, if one exists.
    /// </summary>
    public PackageEntry? Meta { get; set; }

    public PackageEntry(string path, AssetType type, byte[] data, string? text = null)
    {
        Path = path ?? string.Empty;
        Type = type;
        Data = data ?? Array.Empty<byte>();
        Text = text;
    }
}

/// <summary>
/// Container for all entries extracted from a package.
/// </summary>
public sealed class PackageTree
{
    private readonly Dictionary<string, PackageEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _duplicateCounts = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, PackageEntry> Entries => _entries;

    /// <summary>
    /// 読み込めず、中身を確認できなかったもの。検出項目として利用者に知らせる。
    /// </summary>
    public List<(string Path, string Message)> Problems { get; } = new();

    /// <summary>
    /// 追加する。同じパスで内容が違うものがすでにあれば、上書きせずに "[2] パス" のような名前で両方残す。
    /// </summary>
    public void Add(PackageEntry entry)
    {
        if (!_entries.TryGetValue(entry.Path, out var existing)
            || existing.Data.AsSpan().SequenceEqual(entry.Data))
        {
            _entries[entry.Path] = entry;
            return;
        }

        string path;
        do
        {
            var number = _duplicateCounts.GetValueOrDefault(entry.Path, 1) + 1;
            _duplicateCounts[entry.Path] = number;
            path = $"[{number}] {entry.Path}";
        }
        while (_entries.ContainsKey(path));

        _entries[path] = new PackageEntry(path, entry.Type, entry.Data, entry.Text) { Meta = entry.Meta };
    }

    public bool TryGet(string path, out PackageEntry? entry) => _entries.TryGetValue(path, out entry);

    public IEnumerable<PackageEntry> AllEntries => _entries.Values;
}

