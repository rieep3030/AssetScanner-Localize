using System;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AssetScanner.Desktop.Services;

/// <summary>コンピューターの起動時（サインイン時）に、トレイに格納した状態で自動起動する設定。</summary>
[SupportedOSPlatform("windows")]
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "AssetScanner";

    /// <summary>登録されていて、Windows 側でもオフにされていなければ true。</summary>
    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is string && !IsBlockedByWindows;
            }
            catch (Exception ex) when (RegistryErrors.IsExpected(ex))
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Windows の「スタートアップ アプリ」やタスク マネージャーでオフにされていれば true。
    /// 値の先頭バイトが奇数のときが無効。ユーザーが Windows 側で決めた内容なので、アプリからは書き換えない。
    /// </summary>
    public static bool IsBlockedByWindows
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(ApprovedKey);
                return key?.GetValue(ValueName) is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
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
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                var exe = Environment.ProcessPath ?? throw new InvalidOperationException("実行ファイルのパスを取得できません。");
                key.SetValue(ValueName, $"\"{exe}\" {LaunchRequest.TrayOption}");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch (Exception ex) when (RegistryErrors.IsExpected(ex))
        {
            return false;
        }
    }
}
