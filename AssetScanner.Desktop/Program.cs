using Avalonia;
using Avalonia.Media;
using System;
using AssetScanner.Desktop.Services;
using Velopack;

namespace AssetScanner.Desktop;

class Program
{
    /// <summary>後から起動したプロセスの要求を受け取る口。Windows 以外と、取得できなかった場合は null。</summary>
    public static ScanRequestChannel? Channel { get; private set; }

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        // Velopack のインストール・更新・アンインストール時のフックを処理する。
        // 最初に呼ぶ必要がある（フック実行時はここでプロセスが終了する）。
        var velopack = VelopackApp.Build();
        if (OperatingSystem.IsWindows())
        {
            velopack
                .OnAfterInstallFastCallback(_ => RegisterShellIntegration())
                .OnAfterUpdateFastCallback(_ => RegisterShellIntegration())
                .OnBeforeUninstallFastCallback(_ => UnregisterShellIntegration());
        }
        velopack.Run();

        if (OperatingSystem.IsWindows())
        {
            // すでに起動していれば、そちらに画面の表示やスキャンを任せて終了する。
            // 渡せなかった場合（相手が管理者権限で動いているなど）は、このプロセスで画面を開く。
            Channel = ScanRequestChannel.TryAcquire();
            if (Channel is null && ScanRequestChannel.TrySend(LaunchRequest.Parse(args)))
                return;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        Channel?.Dispose();
    }

    /// <summary>右クリックメニューと自動起動を登録する。設定でオフにされているものは登録しない。</summary>
    private static void RegisterShellIntegration()
    {
        if (!OperatingSystem.IsWindows()) return;
        ContextMenuRegistration.Set(AppSettings.Current.ShowContextMenu);
        StartupRegistration.Set(AppSettings.Current.StartWithWindows);
    }

    private static void UnregisterShellIntegration()
    {
        if (!OperatingSystem.IsWindows()) return;
        ContextMenuRegistration.Set(false);
        StartupRegistration.Set(false);
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            // Inter に含まれない日本語は、OS に入っているフォントに頼らず同梱の Noto Sans JP で表示する
            .With(new FontManagerOptions
            {
                FontFallbacks = new[]
                {
                    new FontFallback { FontFamily = new FontFamily("avares://AssetScanner.Desktop/Assets/Fonts#Noto Sans JP") },
                },
            })
            .WithInterFont()
            .LogToTrace();
}

