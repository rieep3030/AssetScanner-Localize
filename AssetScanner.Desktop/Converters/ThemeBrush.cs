using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace AssetScanner.Desktop.Converters;

/// <summary>
/// Themes/ThemeColors.axaml から、指定したテーマ（ライト／ダーク）のブラシを取り出す。
/// </summary>
internal static class ThemeBrush
{
    public static IBrush Get(string key, object? themeVariant)
    {
        var app = Application.Current;
        var variant = themeVariant as ThemeVariant ?? app?.ActualThemeVariant ?? ThemeVariant.Dark;
        if (app is not null && app.TryGetResource(key, variant, out var value) && value is IBrush brush)
            return brush;
        return Brushes.Gray;
    }
}
