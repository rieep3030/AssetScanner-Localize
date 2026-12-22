using System;
using System.Text.RegularExpressions;
using System.Globalization;
using Avalonia.Data.Converters;

namespace AssetScanner.Desktop.Converters;

public sealed class JapaneseLabelConverter : IValueConverter
{
    // master のソースでは "— "（em dash + 空白）が "鈥?" に文字化けしている。
    // 化けたままでも、修正された後でも照合できるよう、正しい表記にそろえる。
    private const string MojibakeDash = "\u9225?";
    private const string EmDash = "\u2014 ";

    // Finding.WithContext は既存のコンテキストに "; " で連結する。
    // 許可リストの改変ファイルでは "DLL: x; Modified whitelisted file (y)" になる。
    private const string ModifiedWhitelistSeparator = "; Modified whitelisted file (";

    public static string Label(string value)
    {
        value = value.Replace(MojibakeDash, EmDash, StringComparison.Ordinal);

        var index = value.IndexOf(ModifiedWhitelistSeparator, StringComparison.Ordinal);
        if (index > 0)
            return LabelCore(value[..index]) + "; " + LabelCore(value[(index + 2)..]);

        return LabelCore(value);
    }

    private static string LabelCore(string value) => value switch
    {
        "CLEAN" => "検出なし",
        "LOW" => "低",
        "MEDIUM" => "中",
        "HIGH" => "高",
        "CRITICAL" => "重大",
        "ERROR" => "エラー",
        "UNKNOWN" or "Unknown" => "不明",
        "Script" => "スクリプト",
        "Shader" => "シェーダー",
        "Prefab" => "プレハブ",
        "Material" => "マテリアル",
        "Texture" => "テクスチャ",
        "Audio" => "音声",
        "Model" => "モデル",
        "Animation" => "アニメーション",
        "Scene" => "シーン",
        "Meta" => "メタデータ",
        "Dll" => "DLL",
        "Other" => "その他",
        @"PE file does not start with valid MZ header" => @"PE ファイルの先頭に有効な MZ ヘッダーがありません",
        @"PE section has no name" => @"名前のない PE セクションがあります",
        @"Import from kernel32.dll — possible process creation (CreateProcess/WinExec/etc.)" => @"kernel32.dll をインポート。プロセス作成の可能性があります（CreateProcess、WinExec など）",
        @"Import from shell32.dll — possible ShellExecute usage" => @"shell32.dll をインポート。ShellExecute を使用する可能性があります",
        @"Import from ntdll.dll — possible low-level process/thread manipulation" => @"ntdll.dll をインポート。低レベルのプロセス操作やスレッド操作の可能性があります",
        @"Import from ws2_32.dll — raw socket networking" => @"ws2_32.dll をインポート。ソケット通信の可能性があります",
        @"Import from wininet.dll — WinInet HTTP operations" => @"wininet.dll をインポート。WinInet による HTTP 通信の可能性があります",
        @"Import from winhttp.dll — WinHTTP operations" => @"winhttp.dll をインポート。WinHTTP を使用する可能性があります",
        @"Process execution found in .NET DLL" => @".NET の DLL に、プログラムを起動する処理があります",
        @"Runtime code generation (System.Reflection.Emit) found in .NET DLL" => @".NET の DLL に、実行時にコードを生成する処理（System.Reflection.Emit）があります",
        @"Network communication found in .NET DLL" => @".NET の DLL に、通信を行う処理があります",
        @"File write/delete operations found in .NET DLL" => @".NET の DLL に、ファイルの書き込みまたは削除を行う処理があります",
        @"BinaryFormatter (insecure deserialization) found in .NET DLL" => @".NET の DLL が BinaryFormatter を使用しています。安全でない逆シリアル化により任意のコードが実行されるおそれがあります",
        @"Windows Registry access found in .NET DLL" => @".NET の DLL に、Windows レジストリへアクセスする処理があります",
        @"Environment variable or machine identity access found in .NET DLL" => @".NET の DLL に、環境変数または端末識別情報を取得する処理があります",
        @"Marshal operations (unsafe memory access) found in .NET DLL" => @".NET の DLL に、安全でないメモリアクセスを伴う Marshal 操作があります",
        @"Unsafe code found in .NET DLL" => @".NET の DLL に unsafe コードがあります",
        @"Dynamic assembly loading found in .NET DLL" => @".NET の DLL に、別のプログラム（アセンブリ）を動的に読み込む処理があります",
        @"P/Invoke ([DllImport]) found in .NET DLL" => @".NET の DLL に P/Invoke（[DllImport]）があります",
        @"Shell command strings found in .NET DLL" => @".NET の DLL にシェルコマンドの文字列があります",
        @"Suspicious system path found in DLL strings" => @"DLL の文字列に不審なシステムパスがあります",
        @"URL to unknown domain found in DLL strings" => @"DLL の文字列に未知のドメインを指す URL があります",
        @"Hardcoded IP address found in DLL strings" => @"DLL の文字列に IP アドレスが直接記述されています",
        @"Path traversal (../ or ..\) detected in asset path" => @"アセットのパスに上位ディレクトリへの参照（../ または ..\）があります",
        @".meta file references assets not included in the package" => @".meta ファイルがパッケージ外のアセットを参照しています",
        @"DLL found outside Assets/Plugins/ folder" => @"Assets/Plugins/ 以外の場所に DLL があります",
        @"Archive contents could not be checked: password-protected" => @"圧縮ファイルの中身を確認できませんでした（パスワード付き）",
        @"Archive contents could not be checked: damaged, split, or unreadable" => @"圧縮ファイルの中身を確認できませんでした（破損、分割、または読み取り不可）",
        @"Archive contents could not be checked: extraction size limit exceeded" => @"圧縮ファイルの中身を確認できませんでした（展開サイズの上限超過）",
        @"Archive contents could not be checked: nested too deeply" => @"圧縮ファイルの中身を確認できませんでした（入れ子が深すぎる）",
        @"Archive contents could not be checked: unsupported format" => @"圧縮ファイルの中身を確認できませんでした（未対応の形式）",
        @"File could not be checked: unreadable" => @"ファイルを読み取れず、確認できませんでした（使用中、アクセス権なし、またはサイズ超過）",
        @"File could not be checked: original file name is missing" => @"元のファイル名が記録されていないため、種類を判定できず、確認できませんでした",
        @"PE file could not be fully analyzed: damaged or unusual structure" => @"DLL または実行ファイルの構造が壊れているか特殊なため、一部を確認できませんでした",
        @"DLL with a different file extension detected (possible disguise)" => @"別の拡張子が付いた DLL があります。偽装の可能性があります",
        @"Executable program with a different file extension detected (possible disguise)" => @"別の拡張子が付いた実行ファイルがあります。偽装の可能性があります",
        @"Long Base64 string detected in C# script" => @"C# スクリプトに長い Base64 文字列があります",
        @"XOR decryption loop detected in C# script" => @"C# スクリプトに XOR 復号ループがあります",
        @"Process.Start() detected in C# script — executes arbitrary process" => @"C# で任意のプロセスを起動できる Process.Start() を検出しました",
        @"Assembly.Load/LoadFile detected in C# script (dynamic assembly loading)" => @"C# でアセンブリを動的に読み込む Assembly.Load/LoadFile を検出しました",
        @"System.Reflection.Emit detected (runtime code generation)" => @"実行時にコードを生成する System.Reflection.Emit を検出しました",
        @"HTTP client (WebClient/HttpClient/UnityWebRequest) detected in C# script" => @"C# で HTTP クライアント（WebClient、HttpClient、UnityWebRequest）を検出しました",
        @"File write/delete operations detected in C# script" => @"C# でファイルの書き込みまたは削除操作を検出しました",
        @"BinaryFormatter detected (insecure deserialization — arbitrary object execution)" => @"BinaryFormatter を検出しました。安全でない逆シリアル化により任意のコードが実行されるおそれがあります",
        @"P/Invoke ([DllImport]) detected in C# script" => @"C# で P/Invoke（[DllImport]）を検出しました",
        @"Unsafe block detected in C# script" => @"C# で unsafe ブロックを検出しました",
        @"Windows Registry access detected in C# script" => @"C# で Windows レジストリへのアクセスを検出しました",
        @"System environment variable or machine identity access in C# script" => @"C# で環境変数または端末識別情報へのアクセスを検出しました",
        @"Marshal operations (unsafe memory access) detected in C# script" => @"C# で安全でないメモリアクセスを伴う Marshal 操作を検出しました",
        @"Shell command strings found in C# script" => @"C# スクリプトにシェルコマンドの文字列があります",
        @"Unicode escape sequences detected in C# script (possible obfuscation)" => @"C# で Unicode エスケープを検出しました。難読化の可能性があります",
        @"URL pointing to unknown domain detected in C# script" => @"C# スクリプトに未知のドメインを指す URL があります",
        @"Hardcoded IP address detected in C# script" => @"C# スクリプトに IP アドレスが直接記述されています",
        _ => TranslateDetails(value)
    };

    private static readonly (Regex Pattern, string Translation)[] Details =
    {
        (new(@"\APE section '(.*?)' has very high entropy \((.*?)\) — possible packing/encryption\z", RegexOptions.Singleline | RegexOptions.NonBacktracking), "PE セクション「$1」のエントロピーが非常に高く（$2）、パッキングや暗号化の可能性があります"),
        (new(@"\APE section '(.*?)' has elevated entropy \((.*?)\)\z", RegexOptions.Singleline | RegexOptions.NonBacktracking), "PE セクション「$1」のエントロピーが高めです（$2）"),
        (new(@"\APE section '(.*?)' is both writable and executable\z", RegexOptions.Singleline | RegexOptions.NonBacktracking), "PE セクション「$1」は書き込みと実行の両方が可能です"),
        (new(@"\APE section '(.*?)' is inflated \(virtual (.*?) > raw (.*?)\)\z", RegexOptions.Singleline | RegexOptions.NonBacktracking), "PE セクション「$1」の仮想サイズ（$2）が実サイズ（$3）を超えています"),
        (new(@"\AForbidden executable extension \(\.(.*?)\) detected in package\z", RegexOptions.Singleline | RegexOptions.NonBacktracking), "パッケージ内に禁止された実行形式の拡張子（.$1）があります"),
        (new(@"\AFile type that Windows can run directly \(\.(.*?)\) detected in package\z", RegexOptions.Singleline | RegexOptions.NonBacktracking), "Windows で直接実行できる種類のファイル（.$1）があります"),
        (new(@"\ADouble extension detected \(possible disguise\): (.*?)\z", RegexOptions.Singleline | RegexOptions.NonBacktracking), "二重拡張子による偽装の可能性があります：$1"),
        (new(@"\ABinary prefab has excessive GUID references \((.*?)\)\z", RegexOptions.Singleline | RegexOptions.NonBacktracking), "バイナリ形式のプレハブに多数の GUID 参照があります（$1 件）"),
        (new(@"\APrefab references unusually many scripts \((.*?)\)\z", RegexOptions.Singleline | RegexOptions.NonBacktracking), "プレハブが多数のスクリプトを参照しています（$1 件）"),
        (new(@"\ALong inline Base64 field\(s\) detected in prefab \((.*?) occurrences\)\z", RegexOptions.Singleline | RegexOptions.NonBacktracking), "プレハブに長い Base64 文字列が埋め込まれています（$1 件）"),
        (new(@"\APackage contains (.*?) DLLs \(excessive\)\z", RegexOptions.Singleline | RegexOptions.NonBacktracking), "パッケージに多数の DLL が含まれています（$1 件）"),
        (new(@"\AHigh Base64 character ratio detected \((.*?)/(.*?) chars\)\z", RegexOptions.Singleline | RegexOptions.NonBacktracking), "Base64 に使われる文字の割合が高くなっています（$1/$2 文字）"),
        (new(@"\AHigh density of short identifiers detected \((.*?)/(.*?) tokens, (.*?)\)\z", RegexOptions.Singleline | RegexOptions.NonBacktracking), "短い識別子の割合が高くなっています（$1/$2 トークン、$3）"),
        (new(@"\AModified whitelisted file \((.*?)\)\z", RegexOptions.Singleline | RegexOptions.NonBacktracking), "許可リストにあるファイルが変更されています（$1）"),
        (new(@"\AString: (.*?)\z", RegexOptions.Singleline | RegexOptions.NonBacktracking), "文字列：$1"),
        (new(@"\AHash: (.*?)\z", RegexOptions.Singleline | RegexOptions.NonBacktracking), "ハッシュ：$1"),
    };

    private static string TranslateDetails(string value)
    {
        foreach (var (pattern, translation) in Details)
        {
            var match = pattern.Match(value);
            if (match.Success)
                return match.Result(translation);
        }

        return value;
    }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Label(value?.ToString() ?? "");

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
