using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using AssetScanner.Analysis;
using AssetScanner.Config;
using AssetScanner.Models;
using AssetScanner.Reporting;
using AssetScanner.ThreatIntel;
using SharpCompress.Archives;

namespace AssetScanner.Ingestion;

/// <summary>
/// パッケージやフォルダーの中にある圧縮ファイル（.zip、.unitypackage、.7z、.rar）を開き、
/// 1 つずつ独立したパッケージとして解析する。開けないものは検出項目として報告する。
/// </summary>
public sealed class NestedArchiveScanner
{
    private enum Kind { None, Zip, GzipTar, SevenZipOrRar, Unsupported }

    private const string Encrypted = "Archive contents could not be checked: password-protected";
    private const string Unreadable = "Archive contents could not be checked: damaged, split, or unreadable";
    private const string TooLarge = "Archive contents could not be checked: extraction size limit exceeded";
    private const string TooDeep = "Archive contents could not be checked: nested too deeply";
    private const string Unsupported = "Archive contents could not be checked: unsupported format";

    // 1 つのファイルとしてメモリに読み込める上限
    private static readonly long MaxEntryBytes = Array.MaxLength;

    private readonly ThreatIntelAnalyzer? _threatIntel;
    private long _remainingBytes;
    private bool _warned;

    public List<Finding> Findings { get; } = new();
    public List<ReportAsset> Assets { get; } = new();

    private NestedArchiveScanner(ThreatIntelAnalyzer? threatIntel, long maxBytes)
    {
        _threatIntel = threatIntel;
        _remainingBytes = maxBytes;
    }

    public static NestedArchiveScanner Scan(
        PackageTree tree, ThreatIntelAnalyzer? threatIntel, long maxBytes = ScannerConfig.MaxNestedArchiveBytes)
    {
        var scanner = new NestedArchiveScanner(threatIntel, maxBytes);
        scanner.ScanTree(tree, "", 1);
        return scanner;
    }

    private void ScanTree(PackageTree tree, string prefix, int depth)
    {
        foreach (var entry in tree.AllEntries)
        {
            var kind = Detect(entry);
            if (kind == Kind.None) continue;

            var location = prefix + entry.Path;
            if (kind == Kind.Unsupported)
            {
                Warn(location, Unsupported);
                continue;
            }
            if (depth > ScannerConfig.MaxNestedArchiveDepth)
            {
                Warn(location, TooDeep);
                continue;
            }

            // 直接スキャンしたファイルのパスは絶対パスなので、中身の場所にはファイル名だけを付ける
            var name = Path.IsPathRooted(entry.Path) ? Path.GetFileName(entry.Path) : entry.Path;
            var innerPrefix = $"{prefix}{name} > ";

            var problems = new HashSet<string>();
            PackageTree? inner = null;
            try
            {
                inner = Open(entry, kind, problems);
            }
            catch (Exception ex)
            {
                problems.Add(Classify(ex));
            }

            foreach (var problem in problems)
                Warn(location, problem);
            if (inner is null) continue;

            foreach (var finding in PackageAnalyzer.Analyze(inner, _threatIntel))
                Findings.Add(Relocate(finding, innerPrefix + finding.Location));
            foreach (var asset in inner.AllEntries)
            {
                Assets.Add(new ReportAsset
                {
                    Path = innerPrefix + asset.Path,
                    Type = asset.Type.ToString(),
                    SizeBytes = asset.Data.Length,
                });
            }

            ScanTree(inner, innerPrefix, depth + 1);
        }
    }

    // ---- 種類の判定 ----

    private static Kind Detect(PackageEntry entry)
    {
        var data = entry.Data;
        var ext = Path.GetExtension(entry.Path).ToLowerInvariant();

        // 中身が圧縮形式でも、配布物に普通に含まれるアセットは対象にしない
        // （.sbsar は 7z 形式、.aar は Android 用プラグインの ZIP 形式）
        if (ext is ".sbsar" or ".aar") return Kind.None;

        if (StartsWith(data, "PK\x03\x04"u8) || StartsWith(data, "PK\x05\x06"u8)) return Kind.Zip;
        if (StartsWith(data, [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C]) || StartsWith(data, "Rar!\x1A\x07"u8))
            return Kind.SevenZipOrRar;
        if (StartsWith(data, [0x1F, 0x8B]))
        {
            // .blend など、tar を含まない gzip のアセットは対象にしない
            if (ext == ".unitypackage" || IsGzipTar(data)) return Kind.GzipTar;
            return ext is ".gz" or ".tgz" ? Kind.Unsupported : Kind.None;
        }

        return ext switch
        {
            ".zip" or ".unitypackage" => Kind.Zip,
            ".7z" or ".rar" => Kind.SevenZipOrRar,
            ".tar" or ".gz" or ".tgz" or ".bz2" or ".xz" or ".lzh" or ".cab" => Kind.Unsupported,
            _ => Kind.None,
        };
    }

    private static bool StartsWith(byte[] data, ReadOnlySpan<byte> magic) => data.AsSpan().StartsWith(magic);

    private static bool IsGzipTar(byte[] data)
    {
        try
        {
            using var gzip = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
            var header = new byte[512];
            return gzip.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length
                && header.AsSpan(257, 5).SequenceEqual("ustar"u8);
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    // ---- 展開 ----

    private PackageTree? Open(PackageEntry entry, Kind kind, HashSet<string> problems)
    {
        var tree = kind switch
        {
            Kind.Zip => OpenZip(entry, problems),
            Kind.GzipTar => OpenGzipTar(entry),
            _ => OpenSevenZipOrRar(entry, problems),
        };

        // 中身があるはずなのに 1 つも取り出せなかった場合も、確認できなかったものとして扱う
        if (tree is not null && !tree.AllEntries.Any())
        {
            if (problems.Count == 0 && !StartsWith(entry.Data, "PK\x05\x06"u8))
                problems.Add(Unreadable);
            return null;
        }
        return tree;
    }

    private PackageTree? OpenZip(PackageEntry entry, HashSet<string> problems)
    {
        var data = entry.Data;
        using (var archive = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read))
        {
            // 展開後のサイズはヘッダーの値を信用せず、実際に読んで確かめる
            var readable = new List<ZipArchiveEntry>();
            foreach (var item in archive.Entries)
            {
                if (item.FullName.EndsWith('/')) continue;
                if (item.IsEncrypted)
                {
                    problems.Add(Encrypted);
                    continue;
                }
                try
                {
                    using var stream = item.Open();
                    CopyLimited(stream, Stream.Null);
                    readable.Add(item);
                }
                catch (Exception ex)
                {
                    problems.Add(Classify(ex));
                }
            }

            if (problems.Count > 0)
            {
                // 読めるものだけの ZIP を作り直して解析する
                if (readable.Count == 0) return null;
                data = Repack(readable);
            }
        }

        var tree = UnityPackageExtractor.ExtractBytes(data, entry.Path);
        using (var archive = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read))
        {
            foreach (var item in archive.Entries)
            {
                if (item.FullName.EndsWith('/') || IsUnityPackagePart(item.FullName)) continue;
                using var stream = item.Open();
                AddSkippedFile(tree, item.FullName, stream);
            }
        }
        return tree;
    }

    /// <summary>
    /// Unity パッケージの構成ファイル（&lt;guid&gt;/asset など）かどうか。
    /// UnityPackageExtractor はこれ以外のファイルを読み飛ばす。
    /// </summary>
    private static bool IsUnityPackagePart(string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".").ToArray();
        return parts.Length >= 2
            && parts[^1].ToLowerInvariant() is "asset" or "asset.meta" or "pathname";
    }

    /// <summary>Unity パッケージとして読み飛ばされたファイルを、通常のファイルとして加える。</summary>
    private static void AddSkippedFile(PackageTree tree, string path, Stream stream)
    {
        path = path.Replace('\\', '/');
        // 通常の ZIP では読み込み済みのことが多いため、同じ内容ならメモリに溜めずに終える。
        // サイズは確認済みなので、展開量には数えない
        using var buffer = new MemoryStream();
        if (tree.TryGet(path, out var loaded) && IsSameContent(stream, loaded!.Data, buffer)) return;
        stream.CopyTo(buffer);
        var data = buffer.ToArray();

        // Unity が付けるサムネイルは、本当に PNG 画像のときだけ対象から外す
        if (Path.GetFileName(path).Equals("preview.png", StringComparison.OrdinalIgnoreCase)
            && StartsWith(data, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            return;

        // 同じパスで内容が違うものは、上書きせずに番号を付けて両方調べる
        var key = path;
        for (var n = 2; tree.TryGet(key, out var existing); n++)
        {
            if (existing!.Data.AsSpan().SequenceEqual(data)) return;
            key = $"[{n}] {path}";
        }
        tree.Add(CreateEntry(key, data));
    }

    private static byte[] Repack(List<ZipArchiveEntry> entries)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in entries)
            {
                using var source = entry.Open();
                using var target = archive.CreateEntry(entry.FullName, CompressionLevel.Fastest).Open();
                source.CopyTo(target);
            }
        }
        return buffer.ToArray();
    }

    /// <summary>内容が同じか調べる。違う場合は、そこまでに読んだ分を buffer に書き込む。</summary>
    private static bool IsSameContent(Stream stream, byte[] expected, MemoryStream buffer)
    {
        var chunk = new byte[81920];
        var position = 0;
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (read > expected.Length - position
                || !chunk.AsSpan(0, read).SequenceEqual(expected.AsSpan(position, read)))
            {
                buffer.Write(expected, 0, position);
                buffer.Write(chunk, 0, read);
                return false;
            }
            position += read;
        }
        if (position == expected.Length) return true;
        buffer.Write(expected, 0, position);
        return false;
    }

    private PackageTree OpenGzipTar(PackageEntry entry)
    {
        using (var gzip = new GZipStream(new MemoryStream(entry.Data), CompressionMode.Decompress))
            CopyLimited(gzip, Stream.Null);
        var tree = UnityPackageExtractor.ExtractBytes(entry.Data, entry.Path);
        using var tar = new TarReader(new GZipStream(new MemoryStream(entry.Data), CompressionMode.Decompress));
        while (tar.GetNextEntry() is { } item)
        {
            if (item.DataStream is not null && !IsUnityPackagePart(item.Name))
                AddSkippedFile(tree, item.Name, item.DataStream);
        }
        return tree;
    }

    private PackageTree OpenSevenZipOrRar(PackageEntry entry, HashSet<string> problems)
    {
        var tree = new PackageTree();
        using var archive = ArchiveFactory.OpenArchive(new MemoryStream(entry.Data));

        // まとめて圧縮されている形式は、先頭から順に読むほうが速い
        if ((archive.IsSolid || archive.Type == SharpCompress.Common.ArchiveType.SevenZip)
            && !archive.Entries.Any(e => e.IsEncrypted))
        {
            using var reader = archive.ExtractAllEntries();
            while (reader.MoveToNextEntry())
            {
                if (reader.Entry.IsDirectory || reader.Entry.LinkTarget is not null) continue;
                try
                {
                    using var stream = reader.OpenEntryStream();
                    AddFile(tree, reader.Entry.Key, stream);
                }
                catch (Exception ex)
                {
                    // 途中から読み続けられないため、ここまでに読めた分だけを解析する
                    problems.Add(Classify(ex));
                    break;
                }
            }
            return tree;
        }

        foreach (var item in archive.Entries)
        {
            if (item.IsDirectory || item.LinkTarget is not null) continue;
            if (item.IsEncrypted)
            {
                problems.Add(Encrypted);
                continue;
            }
            try
            {
                using var stream = item.OpenEntryStream();
                AddFile(tree, item.Key, stream);
            }
            catch (Exception ex)
            {
                problems.Add(Classify(ex));
            }
        }
        return tree;
    }

    private void AddFile(PackageTree tree, string? key, Stream stream)
    {
        using var buffer = new MemoryStream();
        CopyLimited(stream, buffer);
        tree.Add(CreateEntry((key ?? "unknown").Replace('\\', '/'), buffer.ToArray()));
    }

    private static PackageEntry CreateEntry(string path, byte[] data) =>
        new(path, UnityPackageExtractor.ClassifyAssetType(path), data, UnityPackageExtractor.TryGetText(data, path));

    /// <summary>残りの展開量を減らしながらコピーする。上限を超えたら例外にする。</summary>
    private void CopyLimited(Stream source, Stream target)
    {
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            _remainingBytes -= read;
            if (_remainingBytes < 0 || total > MaxEntryBytes)
                throw new SizeLimitException();
            target.Write(buffer, 0, read);
        }
    }

    // ---- 報告 ----

    private static string Classify(Exception ex) => ex switch
    {
        SizeLimitException or OutOfMemoryException => TooLarge,
        CryptographicException or SharpCompress.Common.CryptographicException => Encrypted,
        _ => Unreadable,
    };

    /// <summary>警告はすべて表示するが、点数を付けるのは 1 回のスキャンで最初の 1 件だけにする。</summary>
    private void Warn(string location, string message)
    {
        var points = _warned ? 0 : ScannerConfig.PtsArchiveNotInspected;
        _warned = true;
        Findings.Add(new Finding(FindingId.ArchiveNotInspected, Severity.Medium, points, location, message));
    }

    private static Finding Relocate(Finding finding, string location)
    {
        var moved = new Finding(
            finding.Id, finding.Severity, finding.Points, location, finding.Message, finding.LineNumbers);
        return finding.Context is null ? moved : moved.WithContext(finding.Context);
    }

    private sealed class SizeLimitException : Exception;
}
