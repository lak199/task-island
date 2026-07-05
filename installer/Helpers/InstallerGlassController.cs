using System;
using Avalonia.Media;
using Avalonia.Platform;

namespace TaskIslandInstaller;

/// <summary>
/// 安装器版玻璃态控制器（V52 P0 修复：泛白问题）
/// · 与主应用 AcrylicHelper 行为对齐：透明度 0.3~0.9 联动
///   TintColor=#111111（深色玻璃基底，与主应用一致）
///   TintOpacity=0→0.45（ease-out）
///   MaterialOpacity=0.15→0.85
///   同步更新 GlassBackgroundBrush / GlassDarkerBrush 的 alpha
/// · V52 修复：原硬编码 #F5F5F5 白色导致拉到 0.9 时整窗泛白（因为 ExperimentalAcrylic 0.9=alpha 110 几乎全不透明 + 白色基底 = 纯白）
///   现改为 #111111 深色基底 + 0.9 拉满时仍是深邃的黑色磨砂，绝不泛白
/// · V52 P0 Win10 修复：检测 Windows Build，对 < 1903 (Win10 19H1) 关闭模糊（AcrylicBlur 不可用）
///   否则在 Win10 旧版本上会显示为蓝色矩形（无模糊降级）
/// </summary>
public static class InstallerGlassController
{
    private static ExperimentalAcrylicMaterial? _windowMaterial;
    private static ExperimentalAcrylicMaterial? _sidebarMaterial;

    public static event Action<double>? Changed;

    /// <summary>V52 P0 修复：是否实际启用模糊（Win10 < 1903 自动关闭）</summary>
    public static bool EnableBlur { get; set; } = DetectAcrylicSupport();

    /// <summary>V52 P0 修复：检测当前 Windows 是否支持 AcrylicBlur
    /// · Win10 1809 (build 17763) - 引入 ExperimentalAcrylicBorder 但实际渲染异常
    /// · Win10 19H1 (build 18362 / 1903) - AcrylicBlur 真正可用
    /// · Win10 19H2+ 完全稳定
    /// · Win11 全部版本支持
    /// · 不可用时返回 false，调用方应回退到纯色背景
    /// </summary>
    public static bool DetectAcrylicSupport()
    {
        try
        {
            int build = NativeMethods.GetRealWindowsBuild();
            // Win10 1903+ 才有稳定的 AcrylicBlur，之前的版本会渲染为纯色（蓝色矩形）
            // 注：实际可用版本从 build 18362 (19H1) 开始；保守起见用 1903 阈值
            return build >= 18362;
        }
        catch
        {
            return true; // 检测失败时默认开启，渲染失败有兜底
        }
    }

    /// <summary>绑定到 MainWindow 的两个亚克力材质</summary>
    public static void Bind(ExperimentalAcrylicMaterial window, ExperimentalAcrylicMaterial sidebar)
    {
        _windowMaterial = window;
        _sidebarMaterial = sidebar;
    }

    /// <summary>应用透明度（与主应用 AcrylicHelper.Apply 曲线一致，默认 0.5）</summary>
    public static void Apply(double opacity)
    {
        // P0 修复：MaterialOpacity 上限从 0.85 降到 0.72，防止拉到 0.9 时完全盖死背景
        // · 原 0.85 → alpha 218（极强磨砂，几乎盖死桌面）
        // · 改为 0.72 → alpha 184（强磨砂但仍能透出桌面）
        // · 这样 0.9 拉满仍是深色磨砂，视觉有"质感"而非"纯白"
        const double minTint = 0.0;
        const double maxTint = 0.40;          // 0.45 → 0.40（V52 P0 修复：略降）
        const double minMaterial = 0.12;
        const double maxMaterial = 0.72;      // 0.85 → 0.72（V52 P0 修复：避免泛白）

        var normalized = Math.Clamp((opacity - 0.3) / 0.6, 0, 1);
        var eased = 1 - Math.Pow(1 - normalized, 2);

        var tint = minTint + (maxTint - minTint) * eased;
        var material = minMaterial + (maxMaterial - minMaterial) * eased;

        Console.WriteLine($"[GlassController] Apply(opacity={opacity}, EnableBlur={EnableBlur}): tint={tint:F2}, material={material:F2}");

        if (_windowMaterial != null)
        {
            // V52 P0 修复：TintColor 改为 #111111 深色基底（V52 已改 #111111 但控制器还硬编码 #F5F5F5 → 泛白）
            _windowMaterial.TintColor = Color.FromRgb(0x11, 0x11, 0x11);
            // V52 P0 Win10 修复：Win10 < 1903 不可用 AcrylicBlur 时将 TintOpacity 强制为 1（深色全覆盖，避免蓝色矩形）
            _windowMaterial.TintOpacity = EnableBlur ? tint : 1.0;
            _windowMaterial.MaterialOpacity = EnableBlur ? material : 0;
        }
        if (_sidebarMaterial != null)
        {
            // V52 P0 修复：侧边栏基底同步改为 #111111
            _sidebarMaterial.TintColor = Color.FromRgb(0x14, 0x14, 0x1A);
            // V52 P0 Win10 修复：同上，Win10 < 1903 时强制不透明（避免蓝色矩形）
            _sidebarMaterial.TintOpacity = EnableBlur ? tint * 0.6 : 0.95;
            _sidebarMaterial.MaterialOpacity = EnableBlur ? material * 0.6 : 0;
        }

        // 同步内容层画刷 alpha
        UpdateGlassBackgroundBrushes(opacity);

        Changed?.Invoke(opacity);
    }

    /// <summary>与主应用 AcrylicHelper.UpdateGlassBackgroundBrushes 一致的画刷更新
    /// V52 P0 修复：基底颜色 #F5F5F5 改 #111111；alpha 上限 110→100（避免玻璃内容发白）</summary>
    private static void UpdateGlassBackgroundBrushes(double opacity)
    {
        var normalized = Math.Clamp((opacity - 0.3) / 0.6, 0, 1);
        var eased = 1 - Math.Pow(1 - normalized, 2);

        // V52 P0 修复：alpha 范围 8~100（原 8~110），基底颜色改 #111111
        byte alpha = (byte)Math.Clamp(eased * 92 + 8, 8, 100);
        byte darker = (byte)Math.Clamp(alpha + 18, 12, 118);

        var app = Avalonia.Application.Current;
        if (app is null) return;

        var theme = app.ActualThemeVariant;
        if (app.Resources.TryGetResource("GlassBackgroundBrush", theme, out var obj1) && obj1 is SolidColorBrush glass)
            glass.Color = Color.FromArgb(alpha, 0x11, 0x11, 0x11);
        if (app.Resources.TryGetResource("GlassDarkerBrush", theme, out var obj2) && obj2 is SolidColorBrush darkerBrush)
            darkerBrush.Color = Color.FromArgb(darker, 0x11, 0x11, 0x11);
    }
}

