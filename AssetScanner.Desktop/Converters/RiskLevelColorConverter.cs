using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Data.Converters;

namespace AssetScanner.Desktop.Converters;

/// <summary>
/// リスク区分の文字列とテーマから文字色を返す。
/// values[0] = リスク区分（"CLEAN" など）、values[1] = ActualThemeVariant。
/// </summary>
public sealed class RiskLevelColorConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        var str = (values.Count > 0 ? values[0]?.ToString() : null)?.ToUpperInvariant() ?? "";
        var key = str switch
        {
            "CLEAN" => "Risk.Clean",
            "LOW" => "Risk.Low",
            "MEDIUM" => "Risk.Medium",
            "HIGH" => "Risk.High",
            "CRITICAL" => "Risk.Critical",
            _ => "Risk.Other",
        };
        return ThemeBrush.Get(key, values.Count > 1 ? values[1] : null);
    }
}
