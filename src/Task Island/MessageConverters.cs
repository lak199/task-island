using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;

namespace TaskIsland;

/// <summary>
/// 布尔值转今天日期文字颜色：true → 黑色（在青色圆圈上），false → 默认浅灰
/// </summary>
public class BoolToTodayForegroundConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is bool b && b)
            return new SolidColorBrush(Colors.Black);
        return new SolidColorBrush(Color.Parse("#CCCCCC"));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// 根据消息角色返回水平对齐方式：user → Right，assistant → Left
/// </summary>
public class MessageAlignConverter : IValueConverter
{
    public static readonly MessageAlignConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var role = value as string;
        return role == "user" ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// 根据消息角色返回气泡背景色：user → 蓝色，assistant → 灰色
/// </summary>
public class MessageBubbleConverter : IValueConverter
{
    public static readonly MessageBubbleConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var role = value as string;
        return role == "user" ? new SolidColorBrush(Color.Parse("#FF2196F3")) : new SolidColorBrush(Color.Parse("#FF424242"));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
