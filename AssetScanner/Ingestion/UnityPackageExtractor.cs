using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AssetScanner.Config;
using AssetScanner.Models;

namespace AssetScanner.Ingestion;

/// <summary>
/// Extracts contents from .unitypackage files (modern ZIP or legacy gzip+tar)
/// as well as plain .zip archives and directories.
/// </summary>
public static class UnityPackageExtractor
{
    public const string UnreadableFile = "File could not be checked: unreadable";
    public const string Unreadable = "Archive contents could not be checked: damaged, split, or unreadable";
    public const string UnknownFileType = "File could not be checked: original file name is missing";
    public const string TooLarge = "Archive contents could not be checked: extraction size limit exceeded";

    /// <summary>
    /// Extract a file path and return a populated PackageTree.
    /// </summary>
    public static PackageTree Extract(string filePath)
    {
        if (Directory.Exists(filePath))
            return ExtractDirectory(filePath);

        var data = File.ReadAllBytes(filePath);
        return ExtractBytes(data, filePath);
    }

    public static PackageTree ExtractBytes(byte[] data, string sourcePath)
    {
        var fileType = TypeDetection.DetectType(data, sourcePath);

        return fileType switch
        {
            FileType.UnityPackage => ExtractUnityPackage(data, sourcePath),
            FileType.Zip => ExtractZip(data, sourcePath),
            _ => SingleFileTree(data, sourcePath),
        };
    }

    /// <summary>
    /// Walk a directory and return a PackageTree with all files found.
    /// </summary>
    public static PackageTree ExtractDirectory(string dirPath)
    {
        var tree = new PackageTree();

        foreach (var file in Directory.EnumerateFiles(dirPath, "*.*", SearchOption.AllDirectories))
        {
            var relativePath = System.IO.Path.GetRelativePath(dirPath, file).Replace('\\', '/');
            try
            {
                var data = File.ReadAllBytes(file);
                var type = ClassifyAssetType(file);
                var text = TryGetText(data, file);
                tree.Add(new PackageEntry(relativePath, type, data, text));
            }
            catch
            {
                // 調べられなかったことを知らせ、残りのファイルを続ける
                tree.Problems.Add((relativePath, UnreadableFile));
            }
        }

        return tree;
    }

    private static PackageTree ExtractUnityPackage(byte[] data, string sourcePath)
    {
        var tree = ReadUnityPackage(data, sourcePath);
        // 空や壊れたパッケージを、検出なしと表示しない
        if (tree.Entries.Count == 0 && tree.Problems.Count == 0)
            tree.Problems.Add((sourcePath, Unreadable));
        return tree;
    }

    private static PackageTree ReadUnityPackage(byte[] data, string sourcePath)
    {
        var tree = new PackageTree();

        // Modern UnityPackage: ZIP
        if (data.Length >= 4 && data[0] == 0x50 && data[1] == 0x4B)
        {
            using var ms = new MemoryStream(data);
            using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
            ParseZipArchive(archive, tree, new ExtractionBudget(tree, sourcePath));
            return tree;
        }

        // Legacy UnityPackage: gzip + tar
        if (data.Length >= 2 && data[0] == 0x1F && data[1] == 0x8B)
        {
            using var gzStream = new MemoryStream(data);
            using var gzip = new GZipStream(gzStream, CompressionMode.Decompress);
            ParseTarArchive(gzip, tree, new ExtractionBudget(tree, sourcePath));
            return tree;
        }

        return tree;
    }

    private static PackageTree ExtractZip(byte[] data, string sourcePath)
    {
        var tree = new PackageTree();
        var budget = new ExtractionBudget(tree, sourcePath);
        using var ms = new MemoryStream(data);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);

        if (IsUnityPackageZip(archive))
        {
            ParseZipArchive(archive, tree, budget);
        }
        else
        {
            ParsePlainZipArchive(archive, tree, budget);
        }

        return tree;
    }

    /// <summary>
    /// Heuristic: if a ZIP contains entries named "pathname" or "asset" inside sub-folders,
    /// it's likely a UnityPackage. Otherwise treat as a plain folder ZIP.
    /// 素材が 1 つだけのパッケージもあるため、同じフォルダーに両方あれば 1 組でも Unity パッケージとみなす。
    /// </summary>
    private static bool IsUnityPackageZip(ZipArchive archive)
    {
        int markers = 0;
        var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            var parts = entry.FullName.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                var name = parts[^1];
                if (name.Equals("pathname", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("asset", StringComparison.OrdinalIgnoreCase))
                {
                    markers++;
                    if (markers >= 3)
                        return true;

                    var folder = string.Join('/', parts[..^1]);
                    if (folders.TryGetValue(folder, out var other) && !other.Equals(name, StringComparison.OrdinalIgnoreCase))
                        return true;
                    folders[folder] = name;
                }
            }
        }
        return false;
    }

    private static void ParseZipArchive(ZipArchive archive, PackageTree tree, ExtractionBudget budget)
    {
        // Unity packages store each asset under a GUID folder:
        //   <guid>/asset       — the actual file
        //   <guid>/asset.meta  — the .meta file
        //   <guid>/pathname   — the original asset path inside the project

        var assets = new Dictionary<string, UnityAsset>(StringComparer.OrdinalIgnoreCase);
        var others = new List<(string Path, byte[] Data)>();
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.EndsWith('/')) continue;
            if (ReadZipEntryBytes(entry, budget) is not { } data) continue;
            if (!CollectUnityAsset(assets, entry.FullName, data))
                others.Add((entry.FullName, data));
        }
        AddUnityAssets(assets, tree);
        AddOtherFiles(others, tree);
    }

    /// <summary>
    /// GUID フォルダー 1 つ分の内容。同じ名前のファイルが複数入っていても、読み飛ばさずにすべて残す。
    /// </summary>
    private sealed class UnityAsset
    {
        public List<byte[]> Assets { get; } = new();
        public List<string> Paths { get; } = new();
        public byte[]? Meta { get; set; }
    }

    /// <summary>Unity パッケージの構成ファイルなら取り込んで true を返す。それ以外は false を返す。</summary>
    private static bool CollectUnityAsset(Dictionary<string, UnityAsset> assets, string name, byte[] data)
    {
        // "./<guid>/asset" のように書かれることもあるため、"." は無視する
        var parts = name.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".").ToArray();
        if (parts.Length < 2) return false;

        var fileName = parts[^1].ToLowerInvariant();
        if (fileName is not ("asset" or "asset.meta" or "pathname")) return false;

        var guid = string.Join('/', parts[..^1]);
        if (!assets.TryGetValue(guid, out var asset))
            assets[guid] = asset = new UnityAsset();

        if (fileName == "asset")
            asset.Assets.Add(data);
        else if (fileName == "asset.meta")
            asset.Meta = data;
        else
            // 2 行目以降に "00" などが付くことがあるため、1 行目だけを使う
            asset.Paths.Add(Encoding.UTF8.GetString(data).Split('\n', '\r', '\0')[0]);
        return true;
    }

    /// <summary>
    /// Unity パッケージの構成ファイル以外も、見逃さないように通常のファイルとして加える。
    /// </summary>
    private static void AddOtherFiles(List<(string Path, byte[] Data)> files, PackageTree tree)
    {
        foreach (var (name, data) in files)
        {
            var path = name.Replace('\\', '/');
            // Unity が付けるサムネイルは、本当に PNG 画像のときだけ対象から外す
            if (System.IO.Path.GetFileName(path).Equals("preview.png", StringComparison.OrdinalIgnoreCase)
                && data.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
                continue;
            tree.Add(new PackageEntry(path, ClassifyAssetType(path), data, TryGetText(data, path)));
        }
    }

    private static void AddUnityAssets(Dictionary<string, UnityAsset> assets, PackageTree tree)
    {
        foreach (var (guid, asset) in assets)
        {
            if (asset.Paths.Count == 0)
            {
                asset.Paths.Add($"Assets/__unknown/{guid}");
                if (asset.Assets.Count > 0)
                    tree.Problems.Add(($"Assets/__unknown/{guid}", UnknownFileType));
            }

            foreach (var path in asset.Paths.Distinct())
            {
                foreach (var data in asset.Assets)
                {
                    var entry = new PackageEntry(path, ClassifyAssetType(path), data, TryGetText(data, path));
                    if (asset.Meta is not null)
                    {
                        entry.Meta = new PackageEntry(path + ".meta", AssetType.Meta, asset.Meta, TryGetText(asset.Meta, path + ".meta"));
                    }

                    tree.Add(entry);
                }
            }
        }
    }

    private static void ParsePlainZipArchive(ZipArchive archive, PackageTree tree, ExtractionBudget budget)
    {
        foreach (var entry in archive.Entries)
        {
            // Skip directories
            if (entry.FullName.EndsWith('/')) continue;

            var path = entry.FullName.Replace('\\', '/');
            var data = ReadZipEntryBytes(entry, budget);
            if (data is null) continue;

            var type = ClassifyAssetType(path);
            var text = TryGetText(data, path);
            tree.Add(new PackageEntry(path, type, data, text));
        }
    }

    private static void ParseTarArchive(Stream tarStream, PackageTree tree, ExtractionBudget budget)
    {
        using var reader = new System.Formats.Tar.TarReader(tarStream);

        var assets = new Dictionary<string, UnityAsset>(StringComparer.OrdinalIgnoreCase);
        var others = new List<(string Path, byte[] Data)>();
        while (!budget.IsExceeded && reader.GetNextEntry() is { } entry)
        {
            if (entry.EntryType is System.Formats.Tar.TarEntryType.Directory) continue;
            var data = entry.DataStream is null ? Array.Empty<byte>() : budget.Read(entry.DataStream);
            if (data is not null && !CollectUnityAsset(assets, entry.Name, data) && data.Length > 0)
                others.Add((entry.Name, data));
        }
        AddUnityAssets(assets, tree);
        AddOtherFiles(others, tree);
    }

    private static byte[]? ReadZipEntryBytes(ZipArchiveEntry? entry, ExtractionBudget budget)
    {
        if (entry is null || budget.IsExceeded) return null;
        using var s = entry.Open();
        return budget.Read(s);
    }

    /// <summary>
    /// 展開後のサイズを数える。小さな圧縮ファイルが巨大に展開されてメモリを使い切るのを防ぐため、
    /// 上限を超えたら残りを読まず、確認できなかったことを記録する。
    /// </summary>
    private sealed class ExtractionBudget(PackageTree tree, string sourcePath)
    {
        private long _remaining = ScannerConfig.MaxNestedArchiveBytes;

        public bool IsExceeded { get; private set; }

        public byte[]? Read(Stream source)
        {
            using var target = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                _remaining -= read;
                if (_remaining < 0 || target.Length + read > Array.MaxLength)
                {
                    IsExceeded = true;
                    tree.Problems.Add((sourcePath, TooLarge));
                    return null;
                }
                target.Write(buffer, 0, read);
            }
            return target.ToArray();
        }
    }

    /// <summary>
    /// 小文字の拡張子。Windows はファイル名の末尾の空白とピリオドを無視するため、除いてから判定する。
    /// </summary>
    public static string GetExtension(string path) =>
        System.IO.Path.GetExtension(path.TrimEnd(' ', '.')).ToLowerInvariant();

    public static AssetType ClassifyAssetType(string path)
    {
        var ext = GetExtension(path);
        return ext switch
        {
            ".cs" => AssetType.Script,
            ".shader" => AssetType.Shader,
            ".prefab" => AssetType.Prefab,
            ".mat" => AssetType.Material,
            ".png" or ".jpg" or ".jpeg" or ".tga" or ".bmp" or ".psd" or ".exr" or ".hdr" or ".dds" or ".webp" => AssetType.Texture,
            ".wav" or ".mp3" or ".ogg" or ".flac" or ".aiff" or ".aif" => AssetType.Audio,
            ".fbx" or ".obj" or ".blend" => AssetType.Model,
            ".anim" => AssetType.Animation,
            ".unity" => AssetType.Scene,
            ".meta" => AssetType.Meta,
            ".dll" => AssetType.Dll,
            _ => AssetType.Other,
        };
    }

    public static string? TryGetText(byte[] data, string path)
    {
        var ext = GetExtension(path);
        var isText = ext is ".cs" or ".shader" or ".txt" or ".json" or ".xml" or ".yaml" or ".yml" or ".meta" or ".prefab" or ".asset" or ".mat" or ".anim" or ".unity";
        if (!isText) return null;

        try
        {
            // UTF-16 などで保存されたファイルは、先頭の BOM を見て正しく読む
            using var reader = new StreamReader(new MemoryStream(data), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var text = reader.ReadToEnd();
            // BOM のない UTF-16 は、文字の間に NUL が残る。検出を妨げるため取り除く
            return ext == ".cs" ? text.Replace("\0", "") : text;
        }
        catch
        {
            return null;
        }
    }

    private static PackageTree SingleFileTree(byte[] data, string path)
    {
        var tree = new PackageTree();
        var type = ClassifyAssetType(path);
        var text = TryGetText(data, path);
        tree.Add(new PackageEntry(path, type, data, text));
        return tree;
    }
}
