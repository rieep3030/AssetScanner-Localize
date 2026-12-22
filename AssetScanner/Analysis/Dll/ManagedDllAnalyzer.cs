using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using AssetScanner.Config;
using AssetScanner.Models;
using AssetScanner.Utils;

namespace AssetScanner.Analysis.Dll;

/// <summary>
/// .NET の DLL が呼び出す機能と、埋め込まれた文字列を調べる。
/// DLL を読み込んだり実行したりはせず、ファイル内の一覧（メタデータ）だけを読む。
/// C# を DLL に変えるだけで点数が下がらないよう、項目と点数は C# スクリプトとそろえる。
/// </summary>
public static class ManagedDllAnalyzer
{
    private sealed record Rule(FindingId Id, Severity Severity, uint Points, string Message, Regex Api);

    // 「名前空間.型::メンバー」に対する規則
    private static readonly Rule[] Rules =
    {
        new(FindingId.CsProcessStart, Severity.Critical, ScannerConfig.PtsCsProcessStart,
            "Process execution found in .NET DLL",
            Api(@"System\.Diagnostics\.(Process::(Start|\.ctor)|ProcessStartInfo::\.ctor)")),
        new(FindingId.CsReflectionEmit, Severity.Medium, ScannerConfig.PtsCsReflectionEmit,
            "Runtime code generation (System.Reflection.Emit) found in .NET DLL",
            Api(@"System\.Reflection\.Emit\.(ILGenerator|TypeBuilder|MethodBuilder|DynamicMethod|AssemblyBuilder)::.*")),
        new(FindingId.CsHttpClient, Severity.Medium, ScannerConfig.PtsCsHttpClient,
            "Network communication found in .NET DLL",
            Api(@"(System\.Net\.(WebClient|WebRequest|HttpWebRequest|Http\.HttpClient|Sockets\.(TcpClient|UdpClient|Socket))|UnityEngine\.Networking\.UnityWebRequest\w*)::.*")),
        new(FindingId.CsFileWrite, Severity.High, ScannerConfig.PtsCsFileWrite,
            "File write/delete operations found in .NET DLL",
            Api(@"System\.IO\.(File::(WriteAll\w+|AppendAll\w+|AppendText|Create|CreateText|OpenWrite|Delete|Move|Copy|Replace)|Directory::(CreateDirectory|Delete|Move)|StreamWriter::\.ctor|FileStream::Write)")),
        new(FindingId.CsBinaryFormatter, Severity.High, ScannerConfig.PtsCsBinaryFormatter,
            "BinaryFormatter (insecure deserialization) found in .NET DLL",
            Api(@"System\.Runtime\.Serialization\.Formatters\.Binary\.BinaryFormatter::.*")),
        new(FindingId.CsRegistryAccess, Severity.Medium, ScannerConfig.PtsCsRegistryAccess,
            "Windows Registry access found in .NET DLL",
            Api(@"Microsoft\.Win32\.Registry(Key)?::.*")),
        new(FindingId.CsEnvironmentAccess, Severity.Medium, ScannerConfig.PtsCsEnvironmentAccess,
            "Environment variable or machine identity access found in .NET DLL",
            Api(@"System\.Environment::(GetEnvironmentVariable|get_UserName|get_MachineName)")),
        new(FindingId.CsMarshalOps, Severity.Medium, ScannerConfig.PtsCsMarshalOps,
            "Marshal operations (unsafe memory access) found in .NET DLL",
            Api(@"System\.Runtime\.InteropServices\.Marshal::(Copy|AllocHGlobal|GetFunctionPointerForDelegate)")),
        new(FindingId.CsUnsafeBlock, Severity.Medium, ScannerConfig.PtsCsUnsafeBlock,
            "Unsafe code found in .NET DLL",
            Api(@"System\.Security\.UnverifiableCodeAttribute::\.ctor")),
    };

    private static readonly Regex AssemblyLoad =
        Api(@"System\.Reflection\.Assembly::(Load|LoadFile|LoadFrom|UnsafeLoadFrom)");

    private static readonly string[] KnownNativeDlls = { "kernel32", "user32", "advapi32", "ntdll", "ws2_32", "shell32" };

    private static Regex Api(string pattern) => new($@"^(?:{pattern})$", RegexOptions.CultureInvariant);

    /// <summary>
    /// .NET の DLL でなければ何もしない。versions には、版番号として記録されている文字列を加える。
    /// </summary>
    public static void Analyze(byte[] data, string location, List<Finding> findings, HashSet<string> versions)
    {
        using var pe = new PEReader(new MemoryStream(data));
        if (!pe.HasMetadata) return;
        var reader = pe.GetMetadataReader();

        var apis = new HashSet<string>(StringComparer.Ordinal);
        var loadsBytes = false;
        foreach (var handle in reader.MemberReferences)
        {
            var member = reader.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference) continue;
            var api = $"{TypeName(reader, (TypeReferenceHandle)member.Parent)}::{reader.GetString(member.Name)}";
            apis.Add(api);
            // 引数に byte[] を取る Assembly.Load は、ファイルを残さずにプログラムを読み込める
            if (AssemblyLoad.IsMatch(api) && reader.GetBlobBytes(member.Signature).AsSpan().IndexOf<byte>([0x1D, 0x05]) >= 0)
                loadsBytes = true;
        }

        // FileStream への書き込みは Stream の呼び出しとして記録され、名前だけでは区別できない。
        // そのため、書き込み用にファイルを開いているかどうかを調べる
        if (OpensFileForWriting(pe, reader, apis, out var hasUnreadableMethod))
            apis.Add("System.IO.FileStream::Write");

        foreach (var rule in Rules)
            AddApiFinding(rule.Id, rule.Severity, rule.Points, rule.Message, rule.Api);
        AddApiFinding(FindingId.CsAssemblyLoadBytes, Severity.Critical,
            loadsBytes ? ScannerConfig.PtsCsAssemblyLoadBytes : ScannerConfig.PtsCsAssemblyLoadFile,
            "Dynamic assembly loading found in .NET DLL", AssemblyLoad);

        AnalyzeNativeImports(reader, location, findings);
        AnalyzeUserStrings(reader, location, findings);
        CollectVersions(reader, versions);

        // 読めない命令があったことは、ほかの検出結果をすべて加えてから知らせる（呼び出し元が警告にする）
        if (hasUnreadableMethod)
            throw new BadImageFormatException();

        void AddApiFinding(FindingId id, Severity severity, uint points, string message, Regex pattern)
        {
            var hits = apis.Where(a => pattern.IsMatch(a)).Order(StringComparer.Ordinal).ToList();
            if (hits.Count == 0) return;
            var shown = string.Join(", ", hits.Take(5).Select(h => h.Replace("::.ctor", "").Replace("::", ".")));
            findings.Add(new Finding(id, severity, points, location, message)
                .WithContext("API: " + shown + (hits.Count > 5 ? ", …" : "")));
        }
    }

    /// <summary>
    /// new FileStream(...) と File.Open(...) の直前に積まれる引数（FileMode と FileAccess）を読み、
    /// 書き込み用に開く箇所があるか調べる。引数が定数でなければ、書き込みの呼び出しがあるかどうかで判断する。
    /// </summary>
    private static bool OpensFileForWriting(PEReader pe, MetadataReader reader, HashSet<string> apis, out bool hasUnreadableMethod)
    {
        hasUnreadableMethod = false;
        // 命令の 4 バイトの番号 → 引数の数と、最初の引数がパス（string）かどうか
        var targets = new Dictionary<int, (int Count, bool HasPath)>();
        foreach (var handle in reader.MemberReferences)
        {
            var member = reader.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference) continue;
            var api = $"{TypeName(reader, (TypeReferenceHandle)member.Parent)}::{reader.GetString(member.Name)}";
            if (api is not ("System.IO.FileStream::.ctor" or "System.IO.File::Open")) continue;
            var signature = reader.GetBlobBytes(member.Signature);
            targets[MetadataTokens.GetToken(handle)] = (signature[1], signature.AsSpan(2).IndexOf((byte)0x0E) >= 0);
        }
        if (targets.Count == 0) return false;

        var writesStream = apis.Any(a => a.StartsWith("System.IO.Stream::Write", StringComparison.Ordinal)
            || a.StartsWith("System.IO.Stream::BeginWrite", StringComparison.Ordinal)
            || a.StartsWith("System.IO.Stream::CopyTo", StringComparison.Ordinal));
        foreach (var handle in reader.MethodDefinitions)
        {
            var method = reader.GetMethodDefinition(handle);
            // C++/CLI の DLL には、.NET の命令ではないメソッドも含まれる
            if (method.RelativeVirtualAddress == 0
                || (method.ImplAttributes & MethodImplAttributes.CodeTypeMask) != MethodImplAttributes.IL)
                continue;

            byte[]? code;
            try
            {
                code = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes();
            }
            catch (BadImageFormatException)
            {
                hasUnreadableMethod = true;
                continue;
            }
            for (var i = 0; code is not null && i + 5 <= code.Length; i++)
            {
                // newobj（0x73）と call（0x28）
                if (code[i] is not (0x73 or 0x28)
                    || !targets.TryGetValue(BitConverter.ToInt32(code, i + 1), out var target))
                    continue;

                var values = ReadConstants(code, i, target.Count - 1);
                // FileMode.Open だけを指定した場合は読み書き両用で開くため、定数でない場合と同じく判断する
                if (values is null || (target.HasPath && values is [3]))
                {
                    if (writesStream) return true;
                    continue;
                }
                var mode = target.HasPath && values.Length > 0 ? values[0] : 0;
                var access = target.HasPath ? values.ElementAtOrDefault(1) : values.ElementAtOrDefault(0);
                // FileMode.Open（3）以外は、ファイルを作成または変更する。FileAccess は 2 のビットが書き込み
                if (mode is 1 or 2 or 4 or 5 or 6 || (access & 2) != 0) return true;
            }
        }
        return false;
    }

    /// <summary>end の直前に並ぶ count 個の整数の定数を読む。定数だけでなければ null を返す。</summary>
    private static int[]? ReadConstants(byte[] code, int end, int count)
    {
        for (var start = end - count; start >= 0 && start >= end - count * 5; start--)
        {
            var values = new int[count];
            var position = start;
            var read = 0;
            for (; read < count && position < end; read++)
            {
                var op = code[position];
                if (op is >= 0x16 and <= 0x1E) // ldc.i4.0 ～ ldc.i4.8
                {
                    values[read] = op - 0x16;
                    position += 1;
                }
                else if (op == 0x1F && position + 2 <= end) // ldc.i4.s
                {
                    values[read] = (sbyte)code[position + 1];
                    position += 2;
                }
                else if (op == 0x20 && position + 5 <= end) // ldc.i4
                {
                    values[read] = BitConverter.ToInt32(code, position + 1);
                    position += 5;
                }
                else
                {
                    break;
                }
            }
            if (read == count && position == end) return values;
        }
        return null;
    }

    private static string TypeName(MetadataReader reader, TypeReferenceHandle handle)
    {
        var type = reader.GetTypeReference(handle);
        var ns = reader.GetString(type.Namespace);
        var name = reader.GetString(type.Name);
        return ns.Length == 0 ? name : $"{ns}.{name}";
    }

    /// <summary>
    /// [DllImport] で呼び出す DLL を、DLL ごとに 1 件ずつ報告する。
    /// 件数が多いだけで危険と判定されないよう、点数は最も高い 1 件だけに付ける。
    /// </summary>
    private static void AnalyzeNativeImports(MetadataReader reader, string location, List<Finding> findings)
    {
        var modules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var handle in reader.MethodDefinitions)
        {
            var import = reader.GetMethodDefinition(handle).GetImport();
            if (!import.Module.IsNil)
                modules.Add(reader.GetString(reader.GetModuleReference(import.Module).Name));
        }

        var scored = false;
        foreach (var (module, isKnown) in modules
            .Select(m => (Name: m, IsKnown: KnownNativeDlls.Any(k => m.Contains(k, StringComparison.OrdinalIgnoreCase))))
            .OrderBy(m => m.IsKnown).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
        {
            var points = isKnown ? ScannerConfig.PtsCsDllimportKnown : ScannerConfig.PtsCsDllimportUnknown;
            findings.Add(new Finding(
                FindingId.CsDllimportUnknown,
                isKnown ? Severity.Medium : Severity.High,
                scored ? 0 : points,
                location,
                "P/Invoke ([DllImport]) found in .NET DLL")
                .WithContext($"DLL: {module}"));
            scored = true;
        }
    }

    /// <summary>コード内の文字列（"..."）から、コマンド、URL、IP アドレスを探す。</summary>
    private static void AnalyzeUserStrings(MetadataReader reader, string location, List<Finding> findings)
    {
        string? command = null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (reader.GetHeapSize(HeapIndex.UserString) == 0) return;

        // 先頭（0）は空の文字列なので、その次から順に読む
        var handle = MetadataTokens.UserStringHandle(0);
        while (!(handle = reader.GetNextHandle(handle)).IsNil)
        {
            var text = reader.GetUserString(handle);
            if (command is null && Patterns.ShellCmd.Match(text) is { Success: true } match)
                command = match.Value;

            foreach (Match m in Patterns.UrlPattern.Matches(text))
            {
                if (Patterns.IsSafeDomain(m.Value) || !seen.Add(m.Value)) continue;
                findings.Add(new Finding(
                    FindingId.DllUrlUnknownDomain, Severity.High, ScannerConfig.PtsDllUrlUnknownDomain,
                    location, "URL to unknown domain found in DLL strings").WithContext($"URL: {m.Value}"));
            }
            foreach (Match m in Patterns.IpPattern.Matches(text))
            {
                if (Patterns.IsNotIpAddress(text, m) || !seen.Add(m.Value)) continue;
                findings.Add(new Finding(
                    FindingId.DllIpHardcoded, Severity.High, ScannerConfig.PtsDllIpHardcoded,
                    location, "Hardcoded IP address found in DLL strings").WithContext($"IP: {m.Value}"));
            }
        }

        if (command is not null)
        {
            findings.Add(new Finding(
                FindingId.CsShellStrings, Severity.High, ScannerConfig.PtsCsShellStrings,
                location, "Shell command strings found in .NET DLL").WithContext($"String: {command}"));
        }
    }

    /// <summary>AssemblyFileVersion などの値。DLL 内の文字列として見つかっても IP アドレスとして扱わない。</summary>
    private static void CollectVersions(MetadataReader reader, HashSet<string> versions)
    {
        if (!reader.IsAssembly) return;
        foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;
            var parent = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
            if (parent.Kind != HandleKind.TypeReference
                || TypeName(reader, (TypeReferenceHandle)parent) is not
                    ("System.Reflection.AssemblyFileVersionAttribute" or "System.Reflection.AssemblyInformationalVersionAttribute"))
                continue;

            var value = reader.GetBlobReader(attribute.Value);
            if (value.Length > 2 && value.ReadUInt16() == 1 && value.ReadSerializedString() is { } version)
                versions.Add(version);
        }
    }
}
