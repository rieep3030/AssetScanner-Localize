using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AssetScanner.Config;
using AssetScanner.Desktop.Services;
using AssetScanner.Ingestion;
using AssetScanner.Models;
using AssetScanner.Pipeline;
using AssetScanner.Reporting;
using AssetScanner.ThreatIntel;

namespace AssetScanner.Desktop.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private string _statusText = "フォルダー、.unitypackage、.zip、.7z、.rar、.cs、.dll をドロップするか、下のボタンで選択してください。";
    private bool _isScanning;
    private bool _isUpdatingDb;
    private bool _isDetailViewVisible;
    private ScanReport? _report;
    private string? _errorMessage;
    private string _dbStatus = "脅威データベース未読み込み";

    private readonly ThreatDatabase _threatDb;
    private readonly UpdateService _updater = new();
    private string? _updateVersion;
    private string? _updateMessage;
    private string? _updateDetail;
    private bool _isApplyingUpdate;
    private bool _isCheckingForUpdates;
    private string _updateCheckStatus = "「今すぐ確認」で新しいバージョンを確認できます。";
    private DateTime _lastUpdateCheckUtc = DateTime.MinValue;

    /// <summary>自動更新の間隔。</summary>
    private static readonly TimeSpan AutoInterval = TimeSpan.FromDays(1);

    /// <summary>脅威データベースの一部を取得できなかったときに、再試行するまでの間隔。</summary>
    private static readonly TimeSpan ThreatDbRetryInterval = TimeSpan.FromHours(3);

    private DateTime _lastThreatDbAttemptUtc = DateTime.MinValue;

    private static readonly string ThreatDbDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
        "VrcStorageScanner", "ThreatDB");

    public MainViewModel()
    {
        _threatDb = new ThreatDatabase(ThreatDbDirectory);
        ScanPipeline.ThreatDatabase = _threatDb;

        // Try to load existing cached database in background
        _ = Task.Run(() =>
        {
            try
            {
                _threatDb.Load();
                var stats = _threatDb.GetStats();
                DbStatus = $"ハッシュ {stats.MalwareHashes:N0} 件、ドメイン {stats.MaliciousDomains:N0} 件、IP {stats.MaliciousIps:N0} 件";
            }
            catch
            {
                DbStatus = "未読み込みです。更新ボタンでダウンロードできます。";
            }
        });
    }

    public string StatusText
    {
        get => _statusText;
        set => SetField(ref _statusText, value);
    }

    public string DbStatus
    {
        get => _dbStatus;
        set => SetField(ref _dbStatus, value);
    }

    public bool IsScanning
    {
        get => _isScanning;
        set => SetField(ref _isScanning, value);
    }

    public bool IsUpdatingDb
    {
        get => _isUpdatingDb;
        set => SetField(ref _isUpdatingDb, value);
    }

    public bool IsDetailViewVisible
    {
        get => _isDetailViewVisible;
        set => SetField(ref _isDetailViewVisible, value);
    }

    public bool HasReport => _report is not null;
    public bool HasError => !string.IsNullOrEmpty(_errorMessage);

    public ScanReport? Report
    {
        get => _report;
        private set
        {
            _report = value;
            OnPropertyChanged(nameof(Report));
            OnPropertyChanged(nameof(HasReport));
        }
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set
        {
            _errorMessage = value;
            OnPropertyChanged(nameof(ErrorMessage));
            OnPropertyChanged(nameof(HasError));
        }
    }

    /// <summary>画面に表示するバージョン。インストール版は Velopack の値、それ以外はビルド時の値。</summary>
    public string AppVersion
    {
        get
        {
            var version = _updater.CurrentVersion
                ?? typeof(MainViewModel).Assembly
                    .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                    .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
                    .FirstOrDefault()?.InformationalVersion.Split('+')[0]
                ?? "不明";
            return $"バージョン {version}";
        }
    }

    public bool IsUpdateAvailable => _updateVersion is not null;

    public string? UpdateDetail
    {
        get => _updateDetail;
        private set => SetField(ref _updateDetail, value);
    }

    public string? UpdateMessage
    {
        get => _updateMessage;
        private set => SetField(ref _updateMessage, value);
    }

    public bool IsApplyingUpdate
    {
        get => _isApplyingUpdate;
        private set => SetField(ref _isApplyingUpdate, value);
    }

    public bool IsCheckingForUpdates
    {
        get => _isCheckingForUpdates;
        private set => SetField(ref _isCheckingForUpdates, value);
    }

    /// <summary>設定画面のバージョン欄に表示する、更新の確認結果。</summary>
    public string UpdateCheckStatus
    {
        get => _updateCheckStatus;
        private set => SetField(ref _updateCheckStatus, value);
    }

    /// <summary>前回の確認から 1 日以上たっていれば true（起動後の初回も true）。</summary>
    public bool IsUpdateCheckDue => DateTime.UtcNow - _lastUpdateCheckUtc >= AutoInterval;

    /// <summary>起動時、1 日 1 回、「今すぐ確認」のときに呼ぶ。新しいバージョンがあれば true を返す。</summary>
    public async Task<bool> CheckForUpdatesAsync()
    {
        if (IsCheckingForUpdates || IsApplyingUpdate)
            return false;
        if (!_updater.IsInstalled)
        {
            UpdateCheckStatus = "Setup でインストールした場合に確認できます。";
            return false;
        }

        IsCheckingForUpdates = true;
        UpdateCheckStatus = "確認中…";
        string? version;
        try
        {
            version = await _updater.CheckAsync();
        }
        finally
        {
            IsCheckingForUpdates = false;
        }

        if (_updater.LastCheckFailed)
        {
            UpdateCheckStatus = "確認できませんでした。インターネット接続を確認してください。";
            return false;
        }

        _lastUpdateCheckUtc = DateTime.UtcNow;
        UpdateCheckStatus = version is null ? "最新のバージョンです。" : $"新しいバージョン {version} があります。";
        if (version is null)
            return false;

        _updateVersion = version;
        UpdateMessage = $"新しいバージョン {version} があります。";
        UpdateDetail = $"現在のバージョンは {_updater.CurrentVersion} です。更新するとアプリが再起動します。";
        OnPropertyChanged(nameof(IsUpdateAvailable));
        return true;
    }

    /// <summary>
    /// 「更新して再起動」ボタン。更新をダウンロードし、終了後に適用する準備ができたら true を返す。
    /// true のときは呼び出し側がウィンドウを閉じてアプリを終了させる（終了後に更新が適用され、再起動する）。
    /// </summary>
    public async Task<bool> ApplyUpdateAsync()
    {
        if (_updateVersion is null || IsApplyingUpdate)
            return false;

        IsApplyingUpdate = true;
        try
        {
            var ready = await _updater.DownloadAndPrepareRestartAsync(percent =>
                Dispatcher.UIThread.Post(() => UpdateMessage = $"バージョン {_updateVersion} をダウンロード中… {percent}%"));
            if (ready)
                UpdateMessage = "更新を適用するため、アプリを再起動します。";
            else
                IsApplyingUpdate = false;
            return ready;
        }
        catch (Exception ex)
        {
            UpdateMessage = $"更新に失敗しました。{ex.Message}";
            IsApplyingUpdate = false;
            return false;
        }
    }

    public ObservableCollection<FindingGroup> GroupedFindings { get; } = new();
    public ObservableCollection<FileTypeGroup> FileGroups { get; } = new();

    public void ToggleDetailView()
    {
        IsDetailViewVisible = !IsDetailViewVisible;
    }

    public void ShowDetailView()
    {
        IsDetailViewVisible = true;
    }

    public void HideDetailView()
    {
        IsDetailViewVisible = false;
    }

    /// <summary>
    /// 脅威データベースのファイルに、1 日以上更新していないものや存在しないものがあれば更新する。
    /// 失敗したファイルは日時が変わらないため、ThreatDbRetryInterval を空けて再試行される。
    /// </summary>
    public async Task UpdateThreatDbIfDueAsync()
    {
        if (IsUpdatingDb || IsScanning || DateTime.UtcNow - _lastThreatDbAttemptUtc < ThreatDbRetryInterval)
            return;

        try
        {
            if (DateTime.UtcNow - _threatDb.GetOldestUpdateUtc() < AutoInterval)
                return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        _lastThreatDbAttemptUtc = DateTime.UtcNow;
        await UpdateThreatDbAsync();
    }

    public async Task UpdateThreatDbAsync()
    {
        IsUpdatingDb = true;
        DbStatus = "脅威情報をダウンロード中…";

        try
        {
            await _threatDb.UpdateAsync();
            var stats = _threatDb.GetStats();
            DbStatus = $"ハッシュ {stats.MalwareHashes:N0} 件、ドメイン {stats.MaliciousDomains:N0} 件、IP {stats.MaliciousIps:N0} 件";
        }
        catch (Exception ex)
        {
            DbStatus = $"脅威データベースの更新に失敗しました。{ex.Message}";
        }
        finally
        {
            IsUpdatingDb = false;
        }
    }

    public async Task PickAndScanFileAsync(TopLevel topLevel)
    {
        var options = new FilePickerOpenOptions
        {
            Title = "スキャンするパッケージまたはファイルを選択",
            AllowMultiple = false,
            FileTypeFilter = new List<FilePickerFileType>
            {
                new("Unity パッケージ、圧縮ファイル、C#、DLL") { Patterns = new[] { "*.unitypackage", "*.zip", "*.7z", "*.rar", "*.cs", "*.dll" } },
                new("すべてのファイル") { Patterns = new[] { "*" } },
            }
        };

        var result = await topLevel.StorageProvider.OpenFilePickerAsync(options);
        var file = result.FirstOrDefault();
        if (file is null) return;

        var path = file.TryGetLocalPath();
        if (string.IsNullOrEmpty(path)) return;

        await ScanAsync(path);
    }

    public async Task<string?> GenerateWhitelistHashesAsync(TopLevel topLevel)
    {
        StatusText = "許可リスト用のハッシュを計算する対象を選択してください。";
        try
        {
            var options = new FilePickerOpenOptions
            {
                Title = "安全性を確認済みのパッケージを選択",
                AllowMultiple = false,
                FileTypeFilter = new List<FilePickerFileType>
                {
                    new("Unity パッケージ") { Patterns = new[] { "*.unitypackage" } },
                    new("すべてのファイル") { Patterns = new[] { "*" } },
                }
            };

            var result = await topLevel.StorageProvider.OpenFilePickerAsync(options);
            var file = result.FirstOrDefault();
            if (file is null)
            {
                StatusText = "ハッシュの計算をキャンセルしました。";
                return null;
            }

            var path = file.TryGetLocalPath();
            if (string.IsNullOrEmpty(path))
            {
                StatusText = "ハッシュの計算をキャンセルしました。";
                return null;
            }

            var packageName = Path.GetFileNameWithoutExtension(path);
            StatusText = $"{packageName} の許可リスト用ハッシュを計算中…";

            string generatedCode;
            if (Directory.Exists(path))
            {
                generatedCode = await Task.Run(() =>
                {
                    var drafts = WhitelistHashGenerator.GenerateFromFolder(path, packageName);
                    return WhitelistHashGenerator.FormatAsCode(drafts, packageName);
                });
            }
            else
            {
                // Treat as .unitypackage or archive
                generatedCode = await Task.Run(() =>
                {
                    var tree = UnityPackageExtractor.Extract(path);
                    var drafts = WhitelistHashGenerator.GenerateFromTree(tree, packageName);
                    return WhitelistHashGenerator.FormatAsCode(drafts, packageName);
                });
            }

            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            var outFile = Path.Combine(desktop, $"Whitelist_{packageName}_{DateTime.Now:yyyyMMdd_HHmmss}.cs");
            await File.WriteAllTextAsync(outFile, generatedCode);

            StatusText = $"許可リストを {outFile} に保存しました。";
            return outFile;
        }
        catch (Exception ex)
        {
            StatusText = "ハッシュの計算に失敗しました。";
            ErrorMessage = ex.Message;
            return null;
        }
    }

    public async Task ScanAsync(string path)
    {
        IsScanning = true;
        IsDetailViewVisible = false;
        StatusText = $"{Path.GetFileName(path)} をスキャン中…";
        ErrorMessage = null;
        Report = null;
        GroupedFindings.Clear();
        FileGroups.Clear();

        try
        {
            var report = await Task.Run(() => ScanPipeline.RunScan(path));
            Report = report;

            if (!string.IsNullOrEmpty(report.Error))
            {
                StatusText = "スキャンに失敗しました。";
                ErrorMessage = report.Error;
            }
            else
            {
                var groups = report.Findings
                    .GroupBy(f => f.Severity)
                    .OrderByDescending(g => SeverityOrder(g.Key));

                foreach (var g in groups)
                {
                    GroupedFindings.Add(new FindingGroup(g.Key, g.ToList()));
                }

                // Build per-file detail list grouped by asset type
                var findingsByLocation = report.Findings
                    .GroupBy(f => f.Location)
                    .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

                var typeGroups = report.Assets
                    .Select(a =>
                    {
                        var findings = findingsByLocation.TryGetValue(a.Path, out var f) ? f : new List<ReportFinding>();
                        return new ScannedFileDetail(a, findings);
                    })
                    .GroupBy(d => d.Type)
                    .OrderBy(g => g.Key);

                foreach (var tg in typeGroups)
                {
                    FileGroups.Add(new FileTypeGroup(tg.Key, tg.ToList()));
                }

                StatusText = $"スキャン完了　リスク：{Converters.JapaneseLabelConverter.Label(report.RiskLevelLabel)}　{report.Score} 点　検出 {report.TotalFindings} 件";
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            StatusText = "スキャンに失敗しました。";
        }
        finally
        {
            IsScanning = false;
        }
    }

    private static int SeverityOrder(string severity) => severity switch
    {
        "CRITICAL" => 4,
        "HIGH" => 3,
        "MEDIUM" => 2,
        "LOW" => 1,
        _ => 0,
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}

public sealed class FindingGroup
{
    public string Severity { get; }
    public List<ReportFinding> Items { get; }

    public FindingGroup(string severity, List<ReportFinding> items)
    {
        Severity = severity;
        Items = items;
    }
}

public sealed class FileTypeGroup
{
    public string Type { get; }
    public int FileCount { get; }
    public int TotalFindings { get; }
    public List<ScannedFileDetail> Files { get; }

    public FileTypeGroup(string type, List<ScannedFileDetail> files)
    {
        Type = type;
        Files = files;
        FileCount = files.Count;
        TotalFindings = files.Sum(f => f.FindingCount);
    }
}

public sealed class ScannedFileDetail
{
    public string Path { get; }
    public string Type { get; }
    public string Size { get; }
    public string StatusText { get; }
    public string StatusColor { get; }
    public int FindingCount { get; }
    public List<ReportFinding> Findings { get; }

    public ScannedFileDetail(ReportAsset asset, List<ReportFinding> findings)
    {
        Path = asset.Path;
        Type = asset.Type;
        Size = FormatBytes(asset.SizeBytes);
        FindingCount = findings.Count;
        Findings = findings;

        if (FindingCount == 0)
        {
            StatusText = "検出なし";
            StatusColor = "#15803d"; // green
        }
        else
        {
            var worst = findings.OrderByDescending(f => SeverityValue(f.Severity)).First();
            StatusText = $"検出 {FindingCount} 件";
            StatusColor = worst.Severity switch
            {
                "CRITICAL" => "#c62828",
                "HIGH" => "#c2410c",
                "MEDIUM" => "#a16207",
                "LOW" => "#2563eb",
                _ => "#5f6876",
            };
        }
    }

    private static int SeverityValue(string severity) => severity switch
    {
        "CRITICAL" => 4,
        "HIGH" => 3,
        "MEDIUM" => 2,
        "LOW" => 1,
        _ => 0,
    };

    private static string FormatBytes(int bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024 * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F1} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }
}
