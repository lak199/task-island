using System;
using System.Globalization;
using Avalonia.Data.Converters;

namespace TaskIsland;

/// <summary>
/// 主题模式转换器：true → "深色"，false → "浅色"
/// </summary>
public class ThemeModeConverter : IValueConverter
{
    public static readonly ThemeModeConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is bool isDark)
            return isDark ? "深色模式" : "浅色模式";
        return "";
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
