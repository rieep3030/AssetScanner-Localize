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
        // 成功するとアプリが再起動するため、ここには戻らない。失敗時はメッセージが表示される
        await _viewModel.ApplyUpdateAsync();
    }
}
