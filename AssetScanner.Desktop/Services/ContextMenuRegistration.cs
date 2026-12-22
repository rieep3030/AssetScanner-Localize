using System;
using System.Linq;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AssetScanner.Desktop.Services;

/// <summary>
/// エクスプローラーの右クリックメニュー（従来のメニュー）に「AssetScanner でスキャン」を登録・削除する。
/// HKCU に登録するため、現在のユーザーだけが対象で管理者権限は不要。
/// </summary>
[SupportedOSPlatform("windows")]
public static class ContextMenuRegistration
{
    private const string KeyName = "AssetScanner";
    private const string Label = "AssetScanner でスキャン";

    /// <summary>メニューを追加する場所。この下の shell\AssetScanner だけを読み書きする。</summary>
    private static readonly string[] Targets =
    {
        @"Software\Classes\SystemFileAssociations\.unitypackage",
        @"Software\Classes\SystemFileAssociations\.zip",
        @"Software\Classes\SystemFileAssociations\.7z",
        @"Software\Classes\SystemFileAssociations\.rar",
        @"Software\Classes\SystemFileAssociations\.cs",
        @"Software\Classes\SystemFileAssociations\.dll",
        @"Software\Classes\Directory",
    };

    public static bool IsRegistered
    {
        get
        {
            try
            {
                return Targets.All(target =>
                {
                    using var key = Registry.CurrentUser.OpenSubKey($@"{target}\shell\{KeyName}\command");
                    return key is not null;
                });
            }
            catch (Exception ex) when (RegistryErrors.IsExpected(ex))
            {
                return false;
            }
        }
    }

    /// <summary>登録または削除する。レジストリを変更できなかった場合は false を返す。</summary>
    public static bool Set(bool enabled)
    {
        try
        {
            if (enabled)
                Register();
            else
                Unregister();
            return true;
        }
        catch (Exception ex) when (RegistryErrors.IsExpected(ex))
        {
            return false;
        }
    }

    private static void Register()
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("実行ファイルのパスを取得できません。");
        foreach (var target in Targets)
        {
            using var key = Registry.CurrentUser.CreateSubKey($@"{target}\shell\{KeyName}");
            key.SetValue("MUIVerb", Label);
            key.SetValue("Icon", $"\"{exe}\",0");
            // 複数選択中は表示しない（選んだ数だけ起動するのを防ぐ）
            key.SetValue("MultiSelectModel", "Single");
            using var command = key.CreateSubKey("command");
            command.SetValue(null, $"\"{exe}\" {LaunchRequest.ScanOption} \"%1\"");
        }
    }

    private static void Unregister()
    {
        foreach (var target in Targets)
        {
            using var shell = Registry.CurrentUser.OpenSubKey($@"{target}\shell", writable: true);
            shell?.DeleteSubKeyTree(KeyName, throwOnMissingSubKey: false);
        }
    }
}

internal static class RegistryErrors
{
    public static bool IsExpected(Exception ex) =>
        ex is UnauthorizedAccessException or System.Security.SecurityException
            or System.IO.IOException or InvalidOperationException;
}
