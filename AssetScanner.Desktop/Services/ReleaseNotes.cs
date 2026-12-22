using System;
using System.Collections.Generic;

namespace AssetScanner.Desktop.Services;

/// <summary>
/// 更新後（または新規インストール後）、最初に画面を開いたときに一度だけ表示するお知らせ。
/// リリースのたびに Version と内容を更新する。Version を変えなければ表示されない。
/// </summary>
public static class ReleaseNotes
{
    public const string Version = "1.2.1";

    public static bool ShouldShow(AppSettings settings) => settings.LastSeenReleaseNotes != Version;

    public static string Title(bool isFirstRun) => isFirstRun
        ? $"AssetScanner {Version} へようこそ"
        : $"バージョン {Version} に更新しました";

    /// <param name="lastSeen">前回表示したお知らせのバージョン。表示したことがなければ null。</param>
    public static IReadOnlyList<string> Items(string? lastSeen)
    {
        var items = new List<string>
        {
            "日本語フォントを同梱しました。どの環境でも日本語が正しく表示されます。",
        };
        // 1.2.0 のお知らせを表示済みなら、1.2.0 の内容は繰り返さない
        if (lastSeen == "1.2.0")
            return items;

        // 実際に登録されているときだけ案内する（Portable 版などでは登録されない）
        if (OperatingSystem.IsWindows() && ContextMenuRegistration.IsRegistered)
            items.Add("エクスプローラーの右クリックメニューからスキャンできます。Windows 11 では「その他のオプションを表示」の中にあります。");
        items.Add("設定画面で、テーマや更新の確認方法などを変更できます。");
        if (OperatingSystem.IsWindows() && StartupRegistration.IsEnabled)
            items.Add("コンピューターの起動時に自動で起動し、システムトレイに常駐します。不要な場合は設定でオフにできます。");
        return items;
    }
}
