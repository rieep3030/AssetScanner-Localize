using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AssetScanner.Desktop;

/// <summary>更新後の初回に表示する簡単なリリースノート。「設定を開く」で閉じたときは true を返す。</summary>
public partial class ReleaseNotesDialog : Window
{
    public ReleaseNotesDialog() : this("", Array.Empty<string>())
    {
    }

    public ReleaseNotesDialog(string heading, IReadOnlyList<string> notes)
    {
        InitializeComponent();
        Heading.Text = heading;
        Notes.ItemsSource = notes;
    }

    private void OnOpenSettingsClick(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close(false);
}
