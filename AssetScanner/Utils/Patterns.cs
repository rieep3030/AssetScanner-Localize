using System;
using System.Linq;
using System.Text.RegularExpressions;
using AssetScanner.Config;

namespace AssetScanner.Utils;

/// <summary>
/// Pre-compiled regex patterns used by the various analyzers.
/// </summary>
public static class Patterns
{
    // URLs in source code
    public static readonly Regex UrlPattern = new(
        @"(?i)(https?|ftp|ws|wss)://[^\s""';)]+",
        RegexOptions.Compiled);

    // IP addresses (rough match)
    public static readonly Regex IpPattern = new(
        @"\b[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3}\b",
        RegexOptions.Compiled);

    // Long Base64 strings (>= 50 chars)
    public static readonly Regex Base64Long = new(
        @"[A-Za-z0-9+/]{50,}={0,2}",
        RegexOptions.Compiled);

    // Hex-encoded PE header
    public static readonly Regex HexPeHeader = new(
        @"(?i)4[Dd]5[Aa][0-9A-Fa-f]{10,}",
        RegexOptions.Compiled);

    // Registry key patterns
    public static readonly Regex RegistryKey = new(
        @"(?i)(HKEY_|SOFTWARE\\|SYSTEM\\CurrentControlSet)",
        RegexOptions.Compiled);

    // System paths
    public static readonly Regex SystemPath = new(
        @"(?i)(%APPDATA%|%TEMP%|C:\\Windows\\|C:\\Users\\|/etc/|/tmp/)",
        RegexOptions.Compiled);

    // Shell commands embedded in strings
    public static readonly Regex ShellCmd = new(
        @"(?i)\b(cmd\.exe|powershell|powershell\.exe|bash|/bin/sh|wget|curl\b|ncat|nc\.exe)\b",
        RegexOptions.Compiled);

    // Path traversal
    public static readonly Regex PathTraversal = new(
        @"(\.\.\/|\.\.\\)",
        RegexOptions.Compiled);

    // C# では、名前とピリオドの間に空白、改行、コメントを入れられる。
    // 長さに上限を付けて、細工されたファイルで照合に時間がかかり続けるのを防ぐ
    private const string Gap = @"(?:\s|/\*[^*]{0,200}\*/)*";
    private const string Dot = Gap + @"\." + Gap;

    // C# dangerous API patterns
    public static readonly Regex CsProcessStart = new(
        "Process" + Dot + @"Start\b|\bnew\s+(System" + Dot + "Diagnostics" + Dot + ")?Process" + Gap + @"[({]|\bProcessStartInfo\b",
        RegexOptions.Compiled);

    public static readonly Regex CsAssemblyLoad = new(
        "Assembly" + Dot + "Load(File|From)?" + Gap + @"\(",
        RegexOptions.Compiled);

    public static readonly Regex CsReflectionEmit = new(
        @"System\.Reflection\.Emit|ILGenerator|TypeBuilder|MethodBuilder",
        RegexOptions.Compiled);

    public static readonly Regex CsWebclient = new(
        @"(\bWebClient\b|\bHttpClient\b|\bHttpWebRequest\b|UnityWebRequest|TcpClient|UdpClient)",
        RegexOptions.Compiled);

    public static readonly Regex CsFileWrite = new(
        "(File" + Dot + "(WriteAll(Bytes|Text|Lines)|Delete|Move|Copy)|Directory" + Dot + "CreateDirectory"
        + @"|\bFile" + Dot + "(WriteAll(Bytes|Text|Lines)Async|AppendAll(Bytes|Text|Lines)(Async)?|AppendText|Create|CreateText|OpenWrite|Replace)"
        + @"|\bDirectory" + Dot + "(Delete|Move)"
        + @"|\bnew\s+(System" + Dot + "IO" + Dot + ")?StreamWriter)" + Gap + @"\("
        + @"|\bnew\s+(System" + Dot + "IO" + Dot + ")?FileStream" + Gap + @"\([^;]{0,500}?\b(FileMode" + Dot + "(Create|CreateNew|Append|OpenOrCreate|Truncate)|FileAccess" + Dot + @"(Write|ReadWrite))\b",
        RegexOptions.Compiled);

    public static readonly Regex CsBinaryFormatter = new(
        @"BinaryFormatter|System\.Runtime\.Serialization\.Formatters\.Binary",
        RegexOptions.Compiled);

    public static readonly Regex CsDllimport = new(
        @"\[DllImport\s*\(\s*""([^""]+)""",
        RegexOptions.Compiled);

    public static readonly Regex CsUnsafe = new(
        @"\bunsafe\b",
        RegexOptions.Compiled);

    public static readonly Regex CsRegistry = new(
        @"Microsoft\.Win32\.Registry|\bRegistry\.(LocalMachine|CurrentUser|ClassesRoot|Users|CurrentConfig|PerformanceData)\b|\bRegistryKey\b|HKEY_(LOCAL_MACHINE|CURRENT_USER|CLASSES_ROOT|USERS|CURRENT_CONFIG)",
        RegexOptions.Compiled);

    public static readonly Regex CsEnvironment = new(
        @"Environment\.(GetEnvironmentVariable|UserName|MachineName)",
        RegexOptions.Compiled);

    public static readonly Regex CsCrypto = new(
        @"(AesCryptoServiceProvider|RSACryptoServiceProvider|BCryptEncrypt|CryptEncrypt)",
        RegexOptions.Compiled);

    public static readonly Regex CsMarshal = new(
        @"(Marshal\.(Copy|AllocHGlobal|GetFunctionPointerForDelegate))",
        RegexOptions.Compiled);

    // VRChat context
    public static readonly Regex VrchatSdk = new(
        @"using\s+(VRC\.SDK3|UdonSharp|VRC\.Udon)",
        RegexOptions.Compiled);

    // Obfuscated identifiers (very short names, high density)
    public static readonly Regex ShortIdentifier = new(
        @"\b[a-zA-Z_][a-zA-Z0-9_]{0,1}\b",
        RegexOptions.Compiled);

    // Unicode escape sequences
    public static readonly Regex CsUnicodeEscape = new(
        @"\\u[0-9a-fA-F]{4}",
        RegexOptions.Compiled);

    // URL のホスト名。後ろに続いてよい文字を限り、"github.com。evil.test" のような偽装を許可しない
    private static readonly Regex UrlHost = new(
        @"^[a-z]+://(?:[^/\\?#]*@)?([a-z0-9.-]+)(?=$|[/\\?#:<>,&*|`\]}(])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// Check if a URL's host is in the whitelist (exact match or subdomain).
    /// </summary>
    public static bool IsSafeDomain(string url)
    {
        var match = UrlHost.Match(url);
        if (!match.Success) return false;
        var host = match.Groups[1].Value.TrimEnd('.');
        return ScannerConfig.SafeDomains.Any(d =>
            host.Equals(d, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));
    }

    // 直前にあれば版番号とみなす記述（[assembly: AssemblyVersion("1.2.3.4")] と "Version=1.2.3.4"）
    private static readonly Regex VersionPrefix = new(
        @"(\bAssembly(File|Informational)?Version(Attribute)?\s*\(\s*""|\bVersion=)$",
        RegexOptions.Compiled);

    /// <summary>
    /// IpPattern に一致した箇所のうち、IP アドレスではなく版番号などと判断できるもの。
    /// </summary>
    public static bool IsNotIpAddress(string text, Match match)
    {
        var parts = match.Value.Split('.').Select(int.Parse).ToArray();
        if (parts.Any(p => p > 255)) return true;
        // 0.x.x.x と x.0.0.0 は、通信先として使えない
        if (parts[0] == 0 || parts.Skip(1).All(p => p == 0)) return true;

        var start = Math.Max(0, match.Index - 64);
        return VersionPrefix.IsMatch(text.Substring(start, match.Index - start));
    }
}

