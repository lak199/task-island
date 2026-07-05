using System;
using System.Globalization;
using System.IO;
using Avalonia.Data.Converters;

namespace TaskIsland;

/// <summary>
/// 将文件路径转换为首字母/扩展名标识，用于无图标时的回退显示。
/// </summary>
public class IconFallbackConverter : IValueConverter
{
    public static readonly IconFallbackConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string path)
            return IconHelper.GetInitial(path);
        return "?";
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
