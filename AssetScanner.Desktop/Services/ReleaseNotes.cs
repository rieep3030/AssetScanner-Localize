using System;
using System.Collections.Generic;

namespace AssetScanner.Desktop.Services;

/// <summary>
/// 更新後（または新規インストール後）、最初に画面を開いたときに一度だけ表示するお知らせ。
/// リリースのたびに Version と内容を更新する。Version を変えなければ表示されない。
/// </summary>
public static class ReleaseNotes
{
    public const string Version = "1.3.0";

    public static bool ShouldShow(AppSettings settings) => settings.LastSeenReleaseNotes != Version;

    public static string Title(bool isFirstRun) => isFirstRun
        ? $"AssetScanner {Version} へようこそ"
        : $"バージョン {Version} に更新しました";

    /// <param name="lastSeen">前回表示したお知らせのバージョン。表示したことがなければ null。</param>
    public static IReadOnlyList<string> Items(string? lastSeen)
    {
        var items = new List<string>
        {
            "圧縮ファイルの中にある圧縮ファイルも調べるようになりました。.7z と .rar にも対応しています。",
            ".NET の DLL の中身も調べるようになりました。",
            "危険なファイルの見逃しと、版番号を IP アドレスと間違えるなどの誤検出を修正しました。",
            "調べられなかったファイルがある場合は、警告を表示します。",
            "スキャン中に別のファイルを入れると、結果が混ざることがある問題を修正しました。",
            "脅威データベースとの照合を廃止しました。配布元の変更により、データを取得できなくなったためです。",
        };
        // 表示済みのバージョンの内容は繰り返さない
        if (lastSeen == "1.2.1")
            return items;

        items.Add("日本語フォントを同梱しました。どの環境でも日本語が正しく表示されます。");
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
