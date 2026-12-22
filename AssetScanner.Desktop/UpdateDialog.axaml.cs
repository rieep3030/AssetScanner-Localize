using Avalonia.Controls;
using Avalonia.Interactivity;
using AssetScanner.Desktop.ViewModels;

namespace AssetScanner.Desktop;

/// <summary>
/// 新しいバージョンがあるときに表示するダイアログ。
/// 「更新して再起動」でダウンロード後にアプリを再起動して更新を適用する。
/// </summary>
public partial class UpdateDialog : Window
{
    private readonly MainViewModel? _viewModel;

    public UpdateDialog()
    {
        InitializeComponent();
    }

    public UpdateDialog(MainViewModel viewModel) : this()
    {
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private void OnLaterClick(object? sender, RoutedEventArgs e) => Close();

    private async void OnUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is null) return;
        // 失敗時はダイアログにメッセージが表示されたままになる
        if (!await _viewModel.ApplyUpdateAsync()) return;

        // ダイアログ → メインウィンドウの順に通常どおり閉じる。
        // トレイに残さず終了させるため、メインウィンドウは ExitApplication で閉じる。
        // メインウィンドウの Closing でウィンドウ位置が保存され、アプリの終了後に Velopack が更新を適用して再起動する。
        var owner = Owner as Window;
        Close();
        if (owner is MainWindow main)
            main.ExitApplication();
        else
            owner?.Close();
    }
}
