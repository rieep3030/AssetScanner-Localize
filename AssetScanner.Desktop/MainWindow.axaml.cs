using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Principal;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AssetScanner.Desktop.Services;
using AssetScanner.Desktop.ViewModels;

namespace AssetScanner.Desktop;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel = new();
    private readonly Queue<string> _scanQueue = new();
    private DispatcherTimer? _backgroundTimer;
    private PixelPoint? _hiddenPosition;
    private bool _isDraining;
    private bool _isShowingNotices;
    private bool _isUpdateNoticePending;
    private bool _isBackgroundWorkRunning;
    private bool _isExiting;

    public MainWindow()
    {
        InitializeComponent();
        WindowPlacement.Attach(this);
        DataContext = _viewModel;

        // 画面を開いたとき、リリースノートと新しいバージョンをダイアログで知らせる
        Opened += async (_, _) => await ShowNoticesAsync();
        Closing += OnWindowClosing;
        Closed += OnWindowClosed;

        Settings.BackRequested += HideSettings;
        Settings.UpdateCheckRequested += async () =>
        {
            if (!await _viewModel.CheckForUpdatesAsync()) return;
            _isUpdateNoticePending = true;
            await ShowNoticesAsync();
        };

        // Enable drag-and-drop on the window (attached property in Avalonia 12)
        DragDrop.SetAllowDrop(this, true);

        // Tunnel + Bubble so we catch events regardless of which child the mouse is over
        AddHandler(DragDrop.DragOverEvent, OnDragOver, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
        AddHandler(DragDrop.DropEvent, OnDrop, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);

        // Warn the user if running elevated — drag-and-drop from Explorer won't work
        if (IsElevated())
        {
            _viewModel.StatusText = "管理者権限で実行中のため、エクスプローラーからドロップできません。「ファイルを選択」を使ってください。";
        }
    }

    // ---- 表示・終了 ----

    /// <summary>トレイから、または後から起動したプロセスの要求で画面を前面に出す。</summary>
    public void ShowFromTray()
    {
        if (_isExiting) return;

        if (!IsVisible)
        {
            if (_hiddenPosition is not null)
                WindowStartupLocation = WindowStartupLocation.Manual;
            Show();
            if (_hiddenPosition is { } position && WindowState == WindowState.Normal)
                Position = position;
        }
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    public void ShowSettingsFromTray()
    {
        ShowFromTray();
        ShowSettings();
    }

    /// <summary>トレイに残さずアプリを終了する。</summary>
    public void ExitApplication()
    {
        if (_isExiting) return;
        _isExiting = true;
        StopReceivingRequests();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
        else
            Close();
    }

    /// <summary>終了処理中に起動されたときは、要求を受け取らず新しいプロセスに任せる。</summary>
    private static void StopReceivingRequests() => Program.Channel?.Dispose();

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        // Windows の終了やアプリの終了処理で閉じるときは、そのまま閉じる
        if (e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
            _isExiting = true;
        if (_isExiting || !OperatingSystem.IsWindows() || !AppSettings.Current.KeepInTrayOnClose)
        {
            StopReceivingRequests();
            return;
        }

        e.Cancel = true;
        if (WindowState == WindowState.Normal)
            _hiddenPosition = Position;
        Hide();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _backgroundTimer?.Stop();
        // Windows では自動で終了しない設定（OnExplicitShutdown）なので、ここで終了する
        if (OperatingSystem.IsWindows())
            ExitApplication();
    }

    // ---- 右クリックメニューからのスキャン ----

    /// <summary>後から起動したプロセスの要求を処理する。</summary>
    public void HandleRequest(LaunchRequest request)
    {
        if (request.StartInTray || _isExiting) return;
        ShowFromTray();
        if (request.ScanPath is not null)
            EnqueueScan(request.ScanPath);
    }

    /// <summary>スキャンを予約する。スキャン中なら、終わってから順番に実行する。</summary>
    public async void EnqueueScan(string path)
    {
        _scanQueue.Enqueue(path);
        HideSettings();
        if (_isDraining) return;

        _isDraining = true;
        try
        {
            while (_scanQueue.Count > 0)
            {
                while (_viewModel.IsScanning)
                    await Task.Delay(100);
                await _viewModel.ScanAsync(_scanQueue.Dequeue());
            }
        }
        finally
        {
            _isDraining = false;
        }
    }

    // ---- お知らせと自動更新 ----

    /// <summary>更新の確認と脅威データベースの更新を、起動直後とその後 30 分ごとに判定する（実行は 1 日 1 回）。</summary>
    public void StartBackgroundTasks()
    {
        _backgroundTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _backgroundTimer.Tick += async (_, _) =>
        {
            _backgroundTimer.Interval = TimeSpan.FromMinutes(30);
            await RunBackgroundTasksAsync();
        };
        _backgroundTimer.Start();
    }

    private async Task RunBackgroundTasksAsync()
    {
        if (_isBackgroundWorkRunning || _isExiting) return;
        _isBackgroundWorkRunning = true;
        try
        {
            while (_isDraining || _viewModel.IsScanning)
                await Task.Delay(500);

            if (AppSettings.Current.AutoUpdateThreatDb)
                await _viewModel.UpdateThreatDbIfDueAsync();

            await CheckForUpdatesIfDueAsync();
            // トレイに格納中は知らせず、次に画面を開いたときに表示する
            if (_isUpdateNoticePending && IsVisible)
                await ShowNoticesAsync();
        }
        finally
        {
            _isBackgroundWorkRunning = false;
        }
    }

    private async Task CheckForUpdatesIfDueAsync()
    {
        if (AppSettings.Current.AutoCheckUpdates && _viewModel.IsUpdateCheckDue
            && await _viewModel.CheckForUpdatesAsync())
            _isUpdateNoticePending = true;
    }

    private async Task ShowNoticesAsync()
    {
        if (_isShowingNotices) return;
        _isShowingNotices = true;
        try
        {
            // 右クリックからのスキャン中は、結果が出てから知らせる
            while (_isDraining || _viewModel.IsScanning)
                await Task.Delay(200);

            var settings = AppSettings.Current;
            if (IsVisible && ReleaseNotes.ShouldShow(settings))
            {
                var notes = ReleaseNotes.Items(settings.LastSeenReleaseNotes);
                settings.LastSeenReleaseNotes = ReleaseNotes.Version;
                settings.Save();
                var dialog = new ReleaseNotesDialog(ReleaseNotes.Title(settings.IsFirstRun), notes);
                if (await dialog.ShowDialog<bool?>(this) == true)
                    ShowSettings();
            }

            await CheckForUpdatesIfDueAsync();
            if (_isUpdateNoticePending && IsVisible && !_isExiting)
            {
                _isUpdateNoticePending = false;
                await new UpdateDialog(_viewModel).ShowDialog(this);
            }
        }
        finally
        {
            _isShowingNotices = false;
        }
    }

    // ---- 設定画面 ----

    private void ShowSettings()
    {
        Settings.Load();
        SetSettingsVisible(true);
    }

    private void HideSettings() => SetSettingsVisible(false);

    private void SetSettingsVisible(bool visible)
    {
        Settings.IsVisible = visible;
        HeaderPanel.IsVisible = !visible;
        SettingsButton.IsVisible = !visible;
        MainContent.IsVisible = !visible;
    }

    private void OnSettingsClick(object? sender, RoutedEventArgs e) => ShowSettings();

    private void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        _ = _viewModel.PickAndScanFileAsync(this);
    }

    private void OnUpdateDbClick(object? sender, RoutedEventArgs e)
    {
        _ = _viewModel.UpdateThreatDbAsync();
    }

    private void OnComputeHashesClick(object? sender, RoutedEventArgs e)
    {
        _ = _viewModel.GenerateWhitelistHashesAsync(this);
    }

    private void OnScoreCardClick(object? sender, RoutedEventArgs e)
    {
        _viewModel.ShowDetailView();
    }

    private void OnBackToSummaryClick(object? sender, RoutedEventArgs e)
    {
        _viewModel.HideDetailView();
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.Formats.Contains(DataFormat.File))
        {
            e.DragEffects = DragDropEffects.Copy;
            HighlightDropBorder();
        }
        else
        {
            e.DragEffects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void OnDragLeave(object? sender, RoutedEventArgs e)
    {
        RestoreDropBorder();
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        RestoreDropBorder();

        if (!e.DataTransfer.Formats.Contains(DataFormat.File))
        {
            e.Handled = true;
            return;
        }

        var files = e.DataTransfer.TryGetFiles()?.ToList();
        if (files is null || files.Count == 0)
        {
            e.Handled = true;
            return;
        }

        var file = files[0];
        var path = file.TryGetLocalPath();
        if (string.IsNullOrEmpty(path))
        {
            e.Handled = true;
            return;
        }

        HideSettings();
        await _viewModel.ScanAsync(path);
        e.Handled = true;
    }

    private void HighlightDropBorder()
    {
        // 枠線の色は MainWindow.axaml のスタイル（dragover クラス）でテーマに合わせて決める
        DropZoneBorder?.Classes.Set("dragover", true);
    }

    private void RestoreDropBorder()
    {
        DropZoneBorder?.Classes.Set("dragover", false);
    }

    private static bool IsElevated()
    {
        if (!OperatingSystem.IsWindows()) return false;

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}
