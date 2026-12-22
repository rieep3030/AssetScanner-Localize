using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace AssetScanner.Desktop.Services;

/// <summary>システムトレイのアイコンとメニュー（開く・設定・終了）。</summary>
public static class TrayService
{
    public static void Attach(Application app, Action open, Action openSettings, Action exit)
    {
        var menu = new NativeMenu();
        menu.Items.Add(Item("開く", open));
        menu.Items.Add(Item("設定", openSettings));
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(Item("終了", exit));

        using var stream = AssetLoader.Open(new Uri("avares://AssetScanner.Desktop/Assets/app.ico"));
        var icon = new TrayIcon
        {
            Icon = new WindowIcon(stream),
            ToolTipText = "AssetScanner",
            Menu = menu,
        };
        icon.Clicked += (_, _) => open();
        TrayIcon.SetIcons(app, new TrayIcons { icon });
    }

    private static NativeMenuItem Item(string header, Action action)
    {
        var item = new NativeMenuItem(header);
        item.Click += (_, _) => action();
        return item;
    }
}
