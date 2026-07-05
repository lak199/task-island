using System;
using Avalonia;
using Avalonia.Media;

namespace TaskIsland;

/// <summary>
/// 全局强调色应用器
/// · 保留同一组 Brush 实例，只修改 Color 属性，确保 DynamicResource 绑定点实时刷新
/// · 启动时从设置加载并应用
/// </summary>
public static class AccentHelper
{
    private static SolidColorBrush? _accentBrush;
    private static SolidColorBrush? _accentAlpha20;
    private static SolidColorBrush? _accentAlpha28;
    private static SolidColorBrush? _accentAlpha40;
    private static SolidColorBrush? _accentAlpha66;

    /// <summary>当前强调色（缓存）</summary>
    public static Color CurrentAccent { get; private set; } = Color.FromRgb(0x00, 0xD4, 0xFF);

    /// <summary>V27：主题色变化事件，FlowLightBorder 等自绘控件订阅此事件刷新渐变</summary>
    public static event Action<Color>? AccentChanged;

    /// <summary>初始化：从设置加载</summary>
    public static void Initialize()
    {
        try
        {
            var hex = SettingsService.Instance.Settings.AccentColor;
            var color = Color.Parse(hex);
            EnsureBrushes();
            ApplyAccent(color);
        }
        catch
        {
            EnsureBrushes();
            ApplyAccent(Color.FromRgb(0x00, 0xD4, 0xFF));
        }
    }

    /// <summary>确保 Brush 实例已创建并注册到全局资源</summary>
    private static void EnsureBrushes()
    {
        if (_accentBrush != null) return;
        if (Application.Current is not { } app) return;

        _accentBrush   = new SolidColorBrush(Color.FromRgb(0x00, 0xD4, 0xFF));
        _accentAlpha20 = new SolidColorBrush(Color.FromArgb(0x20, 0x00, 0xD4, 0xFF));
        _accentAlpha28 = new SolidColorBrush(Color.FromArgb(0x28, 0x00, 0xD4, 0xFF));
        _accentAlpha40 = new SolidColorBrush(Color.FromArgb(0x40, 0x00, 0xD4, 0xFF));
        _accentAlpha66 = new SolidColorBrush(Color.FromArgb(0x66, 0x00, 0xD4, 0xFF));

        var res = app.Resources;
        res["AccentColor"] = _accentBrush.Color;
        res["AccentBrush"] = _accentBrush;
        res["AccentBrushAlpha20"] = _accentAlpha20;
        res["AccentBrushAlpha28"] = _accentAlpha28;
        res["AccentBrushAlpha40"] = _accentAlpha40;
        res["AccentBrushAlpha66"] = _accentAlpha66;
        res["SelectedBrush"] = _accentBrush;
        res["PressedBrush"] = _accentAlpha20;
    }

    /// <summary>应用强调色：只修改已有 Brush 的 Color 属性，触发所有绑定刷新</summary>
    public static void ApplyAccent(Color color)
    {
        Console.WriteLine($"[Accent] ApplyAccent called with color: {color}");
        CurrentAccent = color;
        EnsureBrushes();

        _accentBrush!.Color = color;
        _accentAlpha20!.Color = Color.FromArgb(0x20, color.R, color.G, color.B);
        _accentAlpha28!.Color = Color.FromArgb(0x28, color.R, color.G, color.B);
        _accentAlpha40!.Color = Color.FromArgb(0x40, color.R, color.G, color.B);
        _accentAlpha66!.Color = Color.FromArgb(0x66, color.R, color.G, color.B);

        if (Application.Current is { } app)
        {
            app.Resources["AccentColor"] = color;
            Console.WriteLine($"[Accent] Resources updated successfully");
        }
    }

    /// <summary>刷新所有窗口的强调色</summary>
    public static void RefreshAll()
    {
        ApplyAccent(CurrentAccent);
    }

    // ═══════════════ 颜色计算工具（HSV 空间）══════════════

    /// <summary>
    /// HSV → RGB 转换
    /// </summary>
    /// <param name="h">色相 0~360（超出自动取模）</param>
    /// <param name="s">饱和度 0~1</param>
    /// <param name="v">明度 0~1</param>
    public static Color FromHsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        s = Math.Clamp(s, 0.0, 1.0);
        v = Math.Clamp(v, 0.0, 1.0);
        int i = (int)(h / 60) % 6;
        double f = h / 60.0 - Math.Floor(h / 60.0);
        double p = v * (1 - s);
        double q = v * (1 - f * s);
        double t = v * (1 - (1 - f) * s);
        double r, g, b;
        switch (i)
        {
            case 0: r = v; g = t; b = p; break;
            case 1: r = q; g = v; b = p; break;
            case 2: r = p; g = v; b = t; break;
            case 3: r = p; g = q; b = v; break;
            case 4: r = t; g = p; b = v; break;
            default: r = v; g = p; b = q; break;
        }
        return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
    }

    /// <summary>RGB → HSV 转换（h:0~360, s/v:0~1）</summary>
    public static (double h, double s, double v) ToHsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double d = max - min;
        double h = 0;
        if (d > 0.0001)
        {
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
        }
        double s = max < 0.0001 ? 0 : d / max;
        return (h, s, max);
    }

    /// <summary>返回主色的 180° 互补色（饱和度和明度适当降低，避免过亮）</summary>
    public static Color GetComplementaryColor(Color baseColor)
    {
        var (h, s, v) = ToHsv(baseColor);
        return FromHsv(h + 180, Math.Min(s, 0.7), Math.Min(v, 0.85));
    }

    /// <summary>返回主色的 120°/240° 三元色（饱和度和明度适当降低）</summary>
    public static (Color triadic1, Color triadic2) GetTriadicColors(Color baseColor)
    {
        var (h, s, v) = ToHsv(baseColor);
        var s2 = Math.Min(s, 0.7);
        var v2 = Math.Min(v, 0.85);
        return (FromHsv(h + 120, s2, v2), FromHsv(h + 240, s2, v2));
    }
}
