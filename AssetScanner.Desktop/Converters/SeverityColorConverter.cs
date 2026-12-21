using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Data.Converters;

namespace AssetScanner.Desktop.Converters;

/// <summary>
/// 重要度の文字列とテーマから文字色を返す。
/// values[0] = 重要度（"CRITICAL" など）、values[1] = ActualThemeVariant。
/// テーマを入力に含めることで、OS の設定が変わったときにも色が更新される。
/// </summary>
public sealed class SeverityColorConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        var str = (values.Count > 0 ? values[0]?.ToString() : null)?.ToUpperInvariant() ?? "";
        var key = str switch
        {
            "CRITICAL" => "Severity.Critical",
            "HIGH" => "Severity.High",
            "MEDIUM" => "Severity.Medium",
            "LOW" => "Severity.Low",
            _ => "Severity.Other",
        };
        return ThemeBrush.Get(key, values.Count > 1 ? values[1] : null);
    }
}
