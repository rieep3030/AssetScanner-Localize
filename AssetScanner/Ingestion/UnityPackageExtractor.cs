using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AssetScanner.Models;

namespace AssetScanner.Ingestion;

/// <summary>
/// Extracts contents from .unitypackage files (modern ZIP or legacy gzip+tar)
/// as well as plain .zip archives and directories.
/// </summary>
public static class UnityPackageExtractor
{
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
            FileType.UnityPackage => ExtractUnityPackage(data),
            FileType.Zip => ExtractZip(data),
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
            try
            {
                var relativePath = System.IO.Path.GetRelativePath(dirPath, file).Replace('\\', '/');
                var data = File.ReadAllBytes(file);
                var type = ClassifyAssetType(file);
                var text = TryGetText(data, file);
                tree.Add(new PackageEntry(relativePath, type, data, text));
            }
            catch
            {
                // Skip unreadable files
            }
        }

        return tree;
    }

    private static PackageTree ExtractUnityPackage(byte[] data)
    {
        var tree = new PackageTree();

        // Modern UnityPackage: ZIP
        if (data.Length >= 4 && data[0] == 0x50 && data[1] == 0x4B)
        {
            using var ms = new MemoryStream(data);
            using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
            ParseZipArchive(archive, tree);
            return tree;
        }

        // Legacy UnityPackage: gzip + tar
        if (data.Length >= 2 && data[0] == 0x1F && data[1] == 0x8B)
        {
            using var gzStream = new MemoryStream(data);
            using var gzip = new GZipStream(gzStream, CompressionMode.Decompress);
            using var tarMs = new MemoryStream();
            gzip.CopyTo(tarMs);
            tarMs.Position = 0;
            ParseTarArchive(tarMs, tree);
            return tree;
        }

        return tree;
    }

    private static PackageTree ExtractZip(byte[] data)
    {
        var tree = new PackageTree();
        using var ms = new MemoryStream(data);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);

        if (IsUnityPackageZip(archive))
        {
            ParseZipArchive(archive, tree);
        }
        else
        {
            ParsePlainZipArchive(archive, tree);
        }

        return tree;
    }

    /// <summary>
    /// Heuristic: if a ZIP contains entries named "pathname" or "asset" inside sub-folders,
    /// it's likely a UnityPackage. Otherwise treat as a plain folder ZIP.
    /// </summary>
    private static bool IsUnityPackageZip(ZipArchive archive)
    {
        int markers = 0;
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
                }
            }
        }
        return false;
    }

    private static void ParseZipArchive(ZipArchive archive, PackageTree tree)
    {
        // Unity packages store each asset under a GUID folder:
        //   <guid>/asset       — the actual file
        //   <guid>/asset.meta  — the .meta file
        //   <guid>/pathname   — the original asset path inside the project

        var assets = new Dictionary<string, UnityAsset>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
            CollectUnityAsset(assets, entry.FullName, () => ReadZipEntryBytes(entry)!);
        AddUnityAssets(assets, tree);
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

    private static void CollectUnityAsset(Dictionary<string, UnityAsset> assets, string name, Func<byte[]> read)
    {
        // "./<guid>/asset" のように書かれることもあるため、"." は無視する
        var parts = name.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".").ToArray();
        if (parts.Length < 2) return;

        var fileName = parts[^1].ToLowerInvariant();
        if (fileName is not ("asset" or "asset.meta" or "pathname")) return;

        var guid = string.Join('/', parts[..^1]);
        if (!assets.TryGetValue(guid, out var asset))
            assets[guid] = asset = new UnityAsset();

        var data = read();
        if (fileName == "asset")
            asset.Assets.Add(data);
        else if (fileName == "asset.meta")
            asset.Meta = data;
        else
            // 2 行目以降に "00" などが付くことがあるため、1 行目だけを使う
            asset.Paths.Add(Encoding.UTF8.GetString(data).Split('\n', '\r', '\0')[0]);
    }

    private static void AddUnityAssets(Dictionary<string, UnityAsset> assets, PackageTree tree)
    {
        foreach (var (guid, asset) in assets)
        {
            if (asset.Paths.Count == 0)
                asset.Paths.Add($"Assets/__unknown/{guid}");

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

    private static void ParsePlainZipArchive(ZipArchive archive, PackageTree tree)
    {
        foreach (var entry in archive.Entries)
        {
            // Skip directories
            if (entry.FullName.EndsWith('/')) continue;

            var path = entry.FullName.Replace('\\', '/');
            var data = ReadZipEntryBytes(entry);
            if (data is null) continue;

            var type = ClassifyAssetType(path);
            var text = TryGetText(data, path);
            tree.Add(new PackageEntry(path, type, data, text));
        }
    }

    private static void ParseTarArchive(Stream tarStream, PackageTree tree)
    {
        using var reader = new System.Formats.Tar.TarReader(tarStream);

        var assets = new Dictionary<string, UnityAsset>(StringComparer.OrdinalIgnoreCase);
        while (reader.GetNextEntry() is { } entry)
        {
            CollectUnityAsset(assets, entry.Name, () =>
            {
                using var ms = new MemoryStream();
                entry.DataStream?.CopyTo(ms);
                return ms.ToArray();
            });
        }
        AddUnityAssets(assets, tree);
    }

    private static byte[]? ReadZipEntryBytes(ZipArchiveEntry? entry)
    {
        if (entry is null) return null;
        using var s = entry.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public static AssetType ClassifyAssetType(string path)
    {
        var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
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
        var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        var isText = ext is ".cs" or ".shader" or ".txt" or ".json" or ".xml" or ".yaml" or ".yml" or ".meta" or ".prefab" or ".asset" or ".mat" or ".anim" or ".unity";
        if (!isText) return null;

        try
        {
            return Encoding.UTF8.GetString(data);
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
