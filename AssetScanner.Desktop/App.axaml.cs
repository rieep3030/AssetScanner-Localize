using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using AssetScanner.Desktop.Services;

namespace AssetScanner.Desktop;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            RequestedThemeVariant = AppSettings.Current.ThemeVariant;

            var request = LaunchRequest.Parse(desktop.Args);
            var window = new MainWindow();

            if (OperatingSystem.IsWindows())
            {
                // ウィンドウを閉じてもトレイに残れるよう、終了は MainWindow が明示的に行う
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                TrayService.Attach(this, window.ShowFromTray, window.ShowSettingsFromTray, window.ExitApplication);
                Program.Channel?.Start(r => Dispatcher.UIThread.Post(() => window.HandleRequest(r)));
            }

            // MainWindow に設定すると自動で表示されるため、トレイに格納して起動するときは設定しない
            if (!(OperatingSystem.IsWindows() && request.StartInTray))
                desktop.MainWindow = window;

            window.StartBackgroundTasks();
            if (request.ScanPath is not null)
                window.EnqueueScan(request.ScanPath);
        }

        base.OnFrameworkInitializationCompleted();
    }
}

