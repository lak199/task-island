using System;
using Avalonia;
using Avalonia.Media;

namespace TaskIsland;

/// <summary>
/// 全局玻璃态透明度参数应用器（V51 深色玻璃磨砂版）
/// · 优化高斯模糊质量：调整模糊半径和不透明度范围
/// · 消除色带：保持适当的模糊强度，避免过度模糊产生色带
/// · 深色玻璃效果：TintColor=#111111，极低 TintOpacity，优化的 MaterialOpacity
/// · 模糊半径建议：4-12px，通过 MaterialOpacity 0.60-0.80 实现
/// · 不透明度建议：60%-80%，平衡视觉质量与性能
/// </summary>
public static class AcrylicHelper
{
    /// <summary>玻璃态参数变化事件（所有亚克力订阅即可实时刷新）</summary>
    public static event Action? Changed;

    /// <summary>V30 优化：动画期间临时锁住事件广播
    /// · 避免展开/收起动画过程中频繁触发 Changed 事件导致重复计算
    /// · 动画结束后调用 RestoreAfterAnimation 恢复
    /// </summary>
    private static int _animationLockCount = 0;
    public static IDisposable LockDuringAnimation()
    {
        System.Threading.Interlocked.Increment(ref _animationLockCount);
        return new AnimationLockReleaser();
    }
    private class AnimationLockReleaser : IDisposable
    {
        private bool _disposed = false;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            System.Threading.Interlocked.Decrement(ref _animationLockCount);
        }
    }
    public static bool IsLocked => _animationLockCount > 0;

    /// <summary>
    /// 应用玻璃态参数到指定亚克力材质（V51：深色玻璃磨砂风格）
    /// · 使用 #111111 黑色作为染色基底，呈现深色玻璃质感
    /// · 透明度滑块 0.3~0.9 联动 TintOpacity 0~0.45、MaterialOpacity 0.15~0.85
    /// · 0.30 几乎完全透明；0.60 通透磨砂；0.90 强磨砂质感（仍为黑色系不发白）
    /// · P0 修复：Win10 上提高 MaterialOpacity 上限到 0.95（默认 0.85），让 TintOpacity=0 时仍有强底色
    /// </summary>
    public static void Apply(ExperimentalAcrylicMaterial? material, double opacity)
    {
        if (material != null)
        {
            // V51：深色玻璃磨砂基底（纯黑，不发白）
            material.TintColor = Color.FromRgb(0x11, 0x11, 0x11);

            // 玻璃态参数曲线（匹配设置滑块 0.3~0.9）：
            // · 0.30 几乎完全透明（TintOpacity=0，MaterialOpacity=0.15）
            // · 0.60 通透磨砂（TintOpacity≈0.17，MaterialOpacity≈0.50）
            // · 0.90 强磨砂质感（TintOpacity=0.45，MaterialOpacity=0.85）
            const double minTint = 0.0;
            const double maxTint = 0.45;
            const double minMaterial = 0.15;

            // P0 修复：Win10 上 DWM Acrylic 效果偏弱，必须把 MaterialOpacity 上限提高
            //  · Win11 22H2+ (FullAcrylic)：0.85（默认值，Win11 DWM 已经很强）
            //  · Win10/Legacy：0.95（提高底色，让磨砂"看得见"）
#if WINDOWS
            double maxMaterial = WindowsVersion.CurrentTier == WindowsVersion.PerformanceTier.Win11FullAcrylic
                ? 0.85 : 0.95;
#else
            const double maxMaterial = 0.85;
#endif

            var normalizedOpacity = Math.Clamp((opacity - 0.3) / 0.6, 0, 1);
            var eased = 1 - Math.Pow(1 - normalizedOpacity, 2);

            material.TintOpacity = minTint + (maxTint - minTint) * eased;
            material.MaterialOpacity = minMaterial + (maxMaterial - minMaterial) * eased;
        }

        // 同步更新内容层玻璃背景画刷（让任务岛内部背景也随滑块实时变化）
        UpdateGlassBackgroundBrushes(opacity);
    }

    /// <summary>根据透明度更新 GlassBackgroundBrush / GlassDarkerBrush 的 alpha 与颜色</summary>
    public static void UpdateGlassBackgroundBrushes(double opacity)
    {
        var normalizedOpacity = Math.Clamp((opacity - 0.3) / 0.6, 0, 1);
        var eased = 1 - Math.Pow(1 - normalizedOpacity, 2);

        // V51：深色玻璃磨砂基底（#111111），透明度越高越浓黑，绝不像之前发白
        // 0.30 几乎全透（alpha 10），0.60 通透磨砂（alpha 50），0.90 强磨砂（alpha 120）
        // P0 修复：Win10 上 alpha 范围下限提高到 25（原 10 太透，看不见底色）
#if WINDOWS
        int alphaMin = WindowsVersion.CurrentTier == WindowsVersion.PerformanceTier.Win11FullAcrylic ? 10 : 25;
        int alphaMax = WindowsVersion.CurrentTier == WindowsVersion.PerformanceTier.Win11FullAcrylic ? 120 : 150;
        byte alpha = (byte)Math.Clamp(eased * (alphaMax - alphaMin) + alphaMin, alphaMin, alphaMax);
        // P2-9 修复：darker 范围下限 30（Win10 也用 30 保持一致）
        byte darker = (byte)Math.Clamp(alpha + 20, 30, alphaMax + 20);
#else
        byte alpha = (byte)Math.Clamp(eased * 110 + 10, 10, 120);
        byte darker = (byte)Math.Clamp(alpha + 20, 30, 140);
#endif

        var app = Application.Current;
        if (app is null) return;

        var theme = app.ActualThemeVariant;
        if (app.Resources.TryGetResource("GlassBackgroundBrush", theme, out var obj1) && obj1 is SolidColorBrush glass)
            glass.Color = Color.FromArgb(alpha, 0x11, 0x11, 0x11);
        if (app.Resources.TryGetResource("GlassDarkerBrush", theme, out var obj2) && obj2 is SolidColorBrush darkerBrush)
            darkerBrush.Color = Color.FromArgb(darker, 0x11, 0x11, 0x11);
    }

    /// <summary>从设置直接应用到材质</summary>
    public static void ApplyFromSettings(ExperimentalAcrylicMaterial? material)
    {
        Apply(material, SettingsService.Instance.Settings.AcrylicOpacity);
    }

    /// <summary>广播玻璃态参数变化，让所有窗口刷新</summary>
    public static void RaiseChanged()
    {
        // V30 优化：动画期间不广播事件，避免重复计算模糊
        if (IsLocked) return;
        Changed?.Invoke();
    }
}
