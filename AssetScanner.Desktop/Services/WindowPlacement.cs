using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;

namespace AssetScanner.Desktop.Services;

/// <summary>
/// ウィンドウの位置・サイズ・最大化状態を保存し、次回起動時に復元する。
/// </summary>
public static class WindowPlacement
{
    public static void Attach(Window window)
    {
        var settings = AppSettings.Current;
        Restore(window, settings.Window);

        // 通常表示のときの位置とサイズを覚えておく（最大化中の値は保存しない）
        var normal = new WindowSettings
        {
            X = window.Position.X,
            Y = window.Position.Y,
            Width = window.Width,
            Height = window.Height,
        };
        if (settings.Window is { } saved && window.WindowStartupLocation == WindowStartupLocation.Manual)
        {
            normal.X = saved.X;
            normal.Y = saved.Y;
        }

        window.PositionChanged += (_, e) =>
        {
            if (window.WindowState == WindowState.Normal)
            {
                normal.X = e.Point.X;
                normal.Y = e.Point.Y;
            }
        };
        window.Resized += (_, _) =>
        {
            if (window.WindowState == WindowState.Normal)
            {
                normal.Width = window.Width;
                normal.Height = window.Height;
            }
        };
        window.Closing += (_, _) =>
        {
            normal.IsMaximized = window.WindowState == WindowState.Maximized;
            settings.Window = normal;
            settings.Save();
        };
    }

    private static void Restore(Window window, WindowSettings? saved)
    {
        if (saved is null || saved.Width <= 0 || saved.Height <= 0)
            return;

        window.Width = Math.Max(saved.Width, window.MinWidth);
        window.Height = Math.Max(saved.Height, window.MinHeight);

        if (IsOnAnyScreen(window, saved))
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = new PixelPoint(saved.X, saved.Y);
        }
        else
        {
            // モニターを外したなどで画面外になる場合は中央に表示する
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (saved.IsMaximized)
            window.WindowState = WindowState.Maximized;
    }

    /// <summary>
    /// タイトルバー付近（左上から 100×40 ピクセル）がどこかの画面の作業領域に入っていれば表示可能とみなす。
    /// </summary>
    private static bool IsOnAnyScreen(Window window, WindowSettings saved)
    {
        var screens = window.Screens?.All;
        if (screens is null || screens.Count == 0)
            return false;

        var titleBar = new PixelRect(saved.X, saved.Y, 100, 40);
        return screens.Any(s => s.WorkingArea.Intersects(titleBar));
    }
}
