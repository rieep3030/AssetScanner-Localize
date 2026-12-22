using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using AssetScanner.Desktop.Services;

namespace AssetScanner.Desktop;

/// <summary>設定画面。変更した内容はすぐに反映して保存する。</summary>
public partial class SettingsView : UserControl
{
    private const string StartupText = "ウィンドウは開かず、システムトレイに格納します。";

    private bool _loading;

    /// <summary>「戻る」が押されたとき。</summary>
    public event Action? BackRequested;

    /// <summary>「今すぐ確認」が押されたとき。</summary>
    public event Action? UpdateCheckRequested;

    public SettingsView()
    {
        InitializeComponent();

        // トレイ・自動起動・右クリックメニューは Windows だけの機能
        ResidentSection.IsVisible = OperatingSystem.IsWindows();
        ExplorerSection.IsVisible = OperatingSystem.IsWindows();

        ThemeBox.SelectionChanged += (_, _) => OnThemeChanged();
        StartupToggle.IsCheckedChanged += (_, _) => OnStartupChanged();
        ContextMenuToggle.IsCheckedChanged += (_, _) => OnContextMenuChanged();
        KeepInTrayToggle.IsCheckedChanged += (_, _) => Save(s => s.KeepInTrayOnClose = KeepInTrayToggle.IsChecked == true);
        AutoCheckUpdatesToggle.IsCheckedChanged += (_, _) => Save(s => s.AutoCheckUpdates = AutoCheckUpdatesToggle.IsChecked == true);
    }

    /// <summary>現在の設定を画面に反映する。画面を開くたびに呼ぶ。</summary>
    public void Load()
    {
        _loading = true;
        try
        {
            var settings = AppSettings.Current;
            ThemeBox.SelectedItem = ThemeBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => (string?)i.Tag == settings.Theme) ?? ThemeBox.Items[0];
            KeepInTrayToggle.IsChecked = settings.KeepInTrayOnClose;
            AutoCheckUpdatesToggle.IsChecked = settings.AutoCheckUpdates;

            if (OperatingSystem.IsWindows())
            {
                // この2つは保存した設定ではなく、レジストリの実際の状態を表示する
                ContextMenuToggle.IsChecked = ContextMenuRegistration.IsRegistered;
                StartupToggle.IsChecked = StartupRegistration.IsEnabled;

                var blocked = StartupRegistration.IsBlockedByWindows;
                StartupToggle.IsEnabled = !blocked;
                StartupDescription.Text = blocked
                    ? "Windows の設定の「スタートアップ」でオフになっています。使う場合は Windows の設定でオンにしてください。"
                    : StartupText;
            }
        }
        finally
        {
            _loading = false;
        }
    }

    private void Save(Action<AppSettings> change)
    {
        if (_loading) return;
        change(AppSettings.Current);
        AppSettings.Current.Save();
    }

    private void OnThemeChanged()
    {
        if (_loading || ThemeBox.SelectedItem is not ComboBoxItem { Tag: string theme }) return;
        Save(s => s.Theme = theme);
        if (Application.Current is { } app)
            app.RequestedThemeVariant = AppSettings.Current.ThemeVariant;
    }

    private void OnStartupChanged()
    {
        if (_loading || !OperatingSystem.IsWindows()) return;
        var enabled = StartupToggle.IsChecked == true;
        if (StartupRegistration.Set(enabled))
            Save(s => s.StartWithWindows = enabled);
        else
            Load(); // 変更できなかったので、表示を実際の状態に戻す
    }

    private void OnContextMenuChanged()
    {
        if (_loading || !OperatingSystem.IsWindows()) return;
        var enabled = ContextMenuToggle.IsChecked == true;
        if (ContextMenuRegistration.Set(enabled))
            Save(s => s.ShowContextMenu = enabled);
        else
            Load();
    }

    /// <summary>インストール先にあるライセンスの一覧を、既定のアプリ（メモ帳など）で開く。</summary>
    private void OnLicensesClick(object? sender, RoutedEventArgs e)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt");
        try
        {
            using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception)
        {
            LicensesDescription.Text = $"開けませんでした。次のファイルを確認してください。{path}";
        }
    }

    private void OnBackClick(object? sender, RoutedEventArgs e) => BackRequested?.Invoke();

    private void OnCheckNowClick(object? sender, RoutedEventArgs e) => UpdateCheckRequested?.Invoke();
}
