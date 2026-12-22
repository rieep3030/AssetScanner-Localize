using System;
using System.Threading.Tasks;
using Velopack;
using Velopack.Sources;

namespace AssetScanner.Desktop.Services;

/// <summary>
/// GitHub Releases の最新リリースを確認し、更新をダウンロードして適用する（Velopack）。
/// Setup.exe でインストールされていない場合（開発中の実行や exe 単体）は何もしない。
/// </summary>
public sealed class UpdateService
{
    private const string RepositoryUrl = "https://github.com/rieep3030/AssetScanner-Localize";

    private readonly UpdateManager? _manager;
    private UpdateInfo? _pending;

    public UpdateService()
    {
        try
        {
            // 第3引数 prerelease = false：プレリリースは更新の対象にしない
            _manager = new UpdateManager(new GithubSource(RepositoryUrl, null, false));
        }
        catch
        {
            _manager = null;
        }
    }

    public bool IsInstalled => _manager?.IsInstalled == true;

    /// <summary>インストール済みならそのバージョン、そうでなければ null。</summary>
    public string? CurrentVersion => IsInstalled ? _manager!.CurrentVersion?.ToString() : null;

    /// <summary>直前の CheckAsync が、オフラインなどで確認できなかった場合は true。</summary>
    public bool LastCheckFailed { get; private set; }

    /// <summary>新しいバージョンがあればその番号を返す。ない場合や確認できない場合は null。</summary>
    public async Task<string?> CheckAsync()
    {
        if (!IsInstalled)
            return null;

        try
        {
            _pending = await _manager!.CheckForUpdatesAsync();
            LastCheckFailed = false;
            return _pending?.TargetFullRelease.Version.ToString();
        }
        catch
        {
            // オフラインなどで確認できないときは黙って続行する
            _pending = null;
            LastCheckFailed = true;
            return null;
        }
    }

    /// <summary>
    /// 確認済みの更新をダウンロードし、このアプリの終了後に更新を適用して再起動するよう Velopack に依頼する。
    /// true を返したら、呼び出し側でウィンドウを閉じてアプリを通常どおり終了させること（60 秒以内）。
    /// ApplyUpdatesAndRestart はプロセスを即座に終了させ、ウィンドウの Closing（位置の保存）が動かないため使わない。
    /// </summary>
    public async Task<bool> DownloadAndPrepareRestartAsync(Action<int> progress)
    {
        if (_manager is null || _pending is null)
            return false;

        await _manager.DownloadUpdatesAsync(_pending, progress);
        _manager.WaitExitThenApplyUpdates(_pending, silent: false, restart: true);
        return true;
    }
}
