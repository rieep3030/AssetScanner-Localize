using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AssetScanner.Analysis.Dll;
using AssetScanner.Analysis.Scripts;
using AssetScanner.Config;
using AssetScanner.Ingestion;
using AssetScanner.Models;

namespace AssetScanner.Analysis;

/// <summary>
/// Orchestrates all analysis passes over a PackageTree.
/// </summary>
public static class PackageAnalyzer
{
    public static List<Finding> Analyze(PackageTree tree)
    {
        var findings = new List<Finding>();
        var entries = tree.AllEntries.ToList();

        // Structural checks
        var cautionScored = false;
        foreach (var entry in entries)
        {
            findings.AddRange(StructuralChecks(entry));

            // 件数が多いだけで危険と判定されないよう、点数は最初の 1 件だけに付ける
            if (CheckCautionExtension(entry) is { } caution)
            {
                if (cautionScored) caution.Points = 0;
                cautionScored = true;
                findings.Add(caution);
            }
        }

        // Script analysis
        foreach (var entry in entries.Where(e => e.Type == AssetType.Script || Path.GetExtension(e.Path).Equals(".cs", StringComparison.OrdinalIgnoreCase)))
        {
            if (entry.Text is not null)
            {
                var whitelistResult = WhitelistChecker.Check(entry.Path, entry.Data, entry.Text);
                if (whitelistResult.Verdict == WhitelistVerdict.FullyTrusted)
                    continue;

                var scriptFindings = ScriptAnalyzer.Analyze(entry.Text, entry.Path);
                if (whitelistResult.Verdict == WhitelistVerdict.Modified)
                {
                    // In Modified mode, attach extra context to every finding
                    scriptFindings = scriptFindings.Select(f =>
                        f.WithContext($"Modified whitelisted file ({whitelistResult.Name})")).ToList();
                }
                findings.AddRange(scriptFindings);
            }
        }

        // DLL / EXE analysis
        foreach (var entry in entries.Where(e => e.Type == AssetType.Dll || Path.GetExtension(e.Path).Equals(".dll", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(e.Path).Equals(".exe", StringComparison.OrdinalIgnoreCase) || PeParser.HasPeSignature(e.Data)))
        {
            findings.AddRange(DllAnalyzer.Analyze(entry.Data, entry.Path));
        }

        // Prefab analysis
        foreach (var entry in entries.Where(e => e.Type == AssetType.Prefab))
        {
            if (entry.Text is not null)
                findings.AddRange(AnalyzePrefab(entry));
        }

        // Metadata analysis
        var packageGuids = CollectMetaGuids(entries);
        var externalRefScored = false;
        // Unity パッケージでは、.meta は独立したファイルではなく各アセットに付属している
        foreach (var entry in entries.Where(e => e.Type == AssetType.Meta || Path.GetExtension(e.Path).Equals(".meta", StringComparison.OrdinalIgnoreCase))
            .Concat(entries.Select(e => e.Meta).OfType<PackageEntry>()))
        {
            if (entry.Text is null) continue;
            foreach (var finding in AnalyzeMeta(entry, packageGuids))
            {
                // すべて表示するが、件数が多いだけで危険と判定されないよう、点数は最初の 1 件だけに付ける
                if (externalRefScored) finding.Points = 0;
                externalRefScored = true;
                findings.Add(finding);
            }
        }

        // Package-level checks
        findings.AddRange(PackageLevelChecks(tree));

        // Context reductions
        ApplyContextReductions(findings, tree);

        return findings;
    }

    private static List<Finding> StructuralChecks(PackageEntry entry)
    {
        var findings = new List<Finding>();
        var path = entry.Path;
        var fileName = Path.GetFileName(path);

        // Path traversal
        if (path.Contains("../") || path.Contains("..\\"))
        {
            findings.Add(new Finding(
                FindingId.PathTraversal,
                Severity.High,
                ScannerConfig.PtsPathTraversal,
                path,
                "Path traversal (../ or ..\\) detected in asset path"));
        }

        // Forbidden extension
        var ext = UnityPackageExtractor.GetExtension(fileName).TrimStart('.');
        if (ScannerConfig.ForbiddenExtensions.Contains(ext))
        {
            findings.Add(new Finding(
                FindingId.ForbiddenExtension,
                Severity.Critical,
                ScannerConfig.PtsForbiddenExtension,
                path,
                $"Forbidden executable extension (.{ext}) detected in package"));
        }
        else if (ext is not ("dll" or "winmd") && PeParser.HasPeSignature(entry.Data))
        {
            // 拡張子を変えた実行ファイル。プログラムは .exe と同じ扱いにし、DLL は別の点数にする
            var isDll = PeParser.HasDllFlag(entry.Data);
            findings.Add(new Finding(
                FindingId.MagicMismatch,
                isDll ? Severity.High : Severity.Critical,
                isDll ? ScannerConfig.PtsDisguisedDll : ScannerConfig.PtsForbiddenExtension,
                path,
                isDll
                    ? "DLL with a different file extension detected (possible disguise)"
                    : "Executable program with a different file extension detected (possible disguise)"));
        }

        // Double extension (e.g. texture.png.dll)
        var nameWithoutExt = Path.GetFileNameWithoutExtension(fileName);
        if (nameWithoutExt.Contains('.') && Path.GetExtension(nameWithoutExt).TrimStart('.').ToLowerInvariant() is "png" or "jpg" or "jpeg" or "txt" or "json")
        {
            if (ext is "dll" or "exe" or "bat" or "ps1")
            {
                findings.Add(new Finding(
                    FindingId.DoubleExtension,
                    Severity.High,
                    ScannerConfig.PtsDoubleExtension,
                    path,
                    $"Double extension detected (possible disguise): {fileName}"));
            }
        }

        return findings;
    }

    private static Finding? CheckCautionExtension(PackageEntry entry)
    {
        var ext = UnityPackageExtractor.GetExtension(entry.Path).TrimStart('.');
        if (!ScannerConfig.CautionExtensions.Contains(ext)) return null;
        return new Finding(
            FindingId.ForbiddenExtension,
            Severity.Medium,
            ScannerConfig.PtsCautionExtension,
            entry.Path,
            $"File type that Windows can run directly (.{ext}) detected in package");
    }

    private static List<Finding> AnalyzePrefab(PackageEntry entry)
    {
        var findings = new List<Finding>();
        var text = entry.Text ?? string.Empty;

        // Count GUID references
        var guidMatches = System.Text.RegularExpressions.Regex.Matches(text, @"guid:\s*([a-f0-9]{32})");
        if (guidMatches.Count > ScannerConfig.ThresholdPrefabExcessiveGuids)
        {
            findings.Add(new Finding(
                FindingId.PrefabExcessiveGuids,
                Severity.Low,
                ScannerConfig.PtsPrefabExcessiveGuids,
                entry.Path,
                $"Binary prefab has excessive GUID references ({guidMatches.Count})"));
        }

        // Count script references
        var scriptMatches = System.Text.RegularExpressions.Regex.Matches(text, @"m_Script:");
        if (scriptMatches.Count > ScannerConfig.ThresholdPrefabManyScripts)
        {
            findings.Add(new Finding(
                FindingId.PrefabManyScripts,
                Severity.Low,
                ScannerConfig.PtsPrefabManyScripts,
                entry.Path,
                $"Prefab references unusually many scripts ({scriptMatches.Count})"));
        }

        // Inline Base64
        var b64Matches = System.Text.RegularExpressions.Regex.Matches(text, @"[A-Za-z0-9+/]{100,}={0,2}");
        if (b64Matches.Count > 0)
        {
            findings.Add(new Finding(
                FindingId.PrefabInlineB64,
                Severity.Low,
                ScannerConfig.PtsPrefabInlineB64,
                entry.Path,
                $"Long inline Base64 field(s) detected in prefab ({b64Matches.Count} occurrences)"));
        }

        return findings;
    }

    // .meta 自身の ID（行頭の "guid: ..."）
    private static readonly Regex MetaOwnGuid = new(@"^guid:\s*([0-9a-fA-F]{32})", RegexOptions.Multiline | RegexOptions.Compiled);
    // ほかのアセットへの参照（"{fileID: ..., guid: ..., type: ...}"）
    private static readonly Regex MetaReferenceGuid = new(@"\{[^{}]*\bguid:\s*([0-9a-fA-F]{32})", RegexOptions.Compiled);
    // Unity に標準で入っている素材（0000000000000000e000000000000000 など）と、参照なし（すべて 0）
    private static readonly Regex BuiltInGuid = new(@"^0{16}[0-9a-fA-F]0{15}$", RegexOptions.Compiled);

    private static HashSet<string> CollectMetaGuids(List<PackageEntry> entries)
    {
        var guids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var text in entries.SelectMany(e => new[] { e.Type == AssetType.Meta ? e.Text : null, e.Meta?.Text }))
        {
            if (text is not null && MetaOwnGuid.Match(text) is { Success: true } match)
                guids.Add(match.Groups[1].Value);
        }
        return guids;
    }

    private static List<Finding> AnalyzeMeta(PackageEntry entry, HashSet<string> packageGuids)
    {
        var findings = new List<Finding>();
        var text = entry.Text ?? string.Empty;

        // External references
        var hasExternalGuid = MetaReferenceGuid.Matches(text)
            .Select(m => m.Groups[1].Value)
            .Any(guid => !packageGuids.Contains(guid) && !BuiltInGuid.IsMatch(guid));
        if (hasExternalGuid || text.Contains("../../"))
        {
            findings.Add(new Finding(
                FindingId.MetaExternalRef,
                Severity.Low,
                ScannerConfig.PtsMetaExternalRef,
                entry.Path,
                ".meta file references assets not included in the package"));
        }

        return findings;
    }

    private static List<Finding> PackageLevelChecks(PackageTree tree)
    {
        var findings = new List<Finding>();
        var dlls = tree.AllEntries.Where(e => e.Type == AssetType.Dll).ToList();

        // Excessive DLLs
        if (dlls.Count > ScannerConfig.ThresholdExcessiveDlls)
        {
            findings.Add(new Finding(
                FindingId.ExcessiveDlls,
                Severity.Medium,
                ScannerConfig.PtsExcessiveDlls,
                "package",
                $"Package contains {dlls.Count} DLLs (excessive)"));
        }

        // DLL outside Plugins
        foreach (var dll in dlls)
        {
            if (!dll.Path.Contains("/Plugins/", StringComparison.OrdinalIgnoreCase) &&
                !dll.Path.Contains("\\Plugins\\", StringComparison.OrdinalIgnoreCase))
            {
                findings.Add(new Finding(
                    FindingId.DllOutsidePlugins,
                    Severity.Medium,
                    ScannerConfig.PtsDllOutsidePlugins,
                    dll.Path,
                    "DLL found outside Assets/Plugins/ folder"));
            }
        }

        return findings;
    }

    private static void ApplyContextReductions(List<Finding> findings, PackageTree tree)
    {
        var entries = tree.AllEntries.ToList();
        var hasVrchatSdk = entries.Any(e => e.Text is not null && AssetScanner.Utils.Patterns.VrchatSdk.IsMatch(e.Text));

        foreach (var finding in findings)
        {
            switch (finding.Id)
            {
                case FindingId.CsHttpClient when hasVrchatSdk:
                    finding.Points = ScannerConfig.ReduceHttpVrc;
                    break;
            }
        }
    }
}

