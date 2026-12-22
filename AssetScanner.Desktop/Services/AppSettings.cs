using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Styling;

namespace AssetScanner.Desktop.Services;

/// <summary>
/// ユーザー設定。%APPDATA%\AssetScanner\settings.json に JSON で保存する。
/// インストール先（Velopack は %LOCALAPPDATA%）とは別の場所なので、更新しても消えない。
/// </summary>
public sealed class AppSettings
{
    public WindowSettings? Window { get; set; }

    /// <summary>System（Windows と同じ）、Light、Dark のいずれか。</summary>
    public string Theme { get; set; } = "System";

    /// <summary>コンピューターの起動時に自動で起動する。更新時の再登録で参照する。</summary>
    public bool StartWithWindows { get; set; } = true;

    /// <summary>ウィンドウを閉じたとき、終了せずトレイに残す。</summary>
    public bool KeepInTrayOnClose { get; set; } = true;

    /// <summary>右クリックメニューを表示する。更新時の再登録で参照する。</summary>
    public bool ShowContextMenu { get; set; } = true;

    public bool AutoCheckUpdates { get; set; } = true;

    public bool AutoUpdateThreatDb { get; set; } = true;

    /// <summary>最後に表示したリリースノートのバージョン。</summary>
    public string? LastSeenReleaseNotes { get; set; }

    /// <summary>設定ファイルがまだない（初めて起動した）場合は true。</summary>
    [JsonIgnore]
    public bool IsFirstRun { get; private set; }

    [JsonIgnore]
    public ThemeVariant ThemeVariant => Theme switch
    {
        "Light" => ThemeVariant.Light,
        "Dark" => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };

    /// <summary>アプリ全体で共有する設定。別々に読み込むと、保存時に互いの変更を消してしまう。</summary>
    public static AppSettings Current => _current ??= Load();

    private static AppSettings? _current;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>設定ファイルのパス。保存先のフォルダーを決められない場合は null（保存しない）。</summary>
    public static string? FilePath { get; } = ResolveFilePath();

    private static string? ResolveFilePath()
    {
        // GetFolderPath はフォルダーが存在しないと空文字を返すため、Create を指定する。
        // 空のまま Path.Combine すると相対パスになり、作業フォルダーに書き込んでしまう。
        var baseDir = Environment.GetFolderPath(
            Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create);
        if (string.IsNullOrEmpty(baseDir) || !Path.IsPathRooted(baseDir))
            return null;
        return Path.Combine(baseDir, "AssetScanner", "settings.json");
    }

    public static AppSettings Load()
    {
        try
        {
            if (FilePath is not null && !File.Exists(FilePath))
                return new AppSettings { IsFirstRun = true };
            if (FilePath is not null)
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch
        {
            // 壊れた設定ファイルは無視して既定値で起動する
        }
        return new AppSettings();
    }

    public void Save()
    {
        if (FilePath is null)
            return;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch
        {
            // 保存できなくてもアプリの動作は続ける
        }
    }
}

/// <summary>
/// ウィンドウの位置（物理ピクセル）、サイズ（DIP）、最大化状態。
/// 位置とサイズは最大化する前の通常表示のときの値を保存する。
/// </summary>
public sealed class WindowSettings
{
    public int X { get; set; }
    public int Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool IsMaximized { get; set; }
}
