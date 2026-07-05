using System;

#if WINDOWS
namespace TaskIsland;

/// <summary>
/// 性能档位管理器（P0 修复 Win10 性能）
/// · 区分 Win10/Win11 性能档位
/// · 决定动画时长倍率、阴影质量、过渡精度
/// · 在 OnOpened 时自动初始化，后续代码可读取 <see cref="AnimationScaleFactor"/>
/// </summary>
public static class PerformanceManager
{
    /// <summary>动画时长倍率（默认 1.0）
    /// · Win11 22H2+ FullAcrylic：1.0（保持原有流畅度）
    /// · Win11 21H2 Mica：1.1（稍微放缓）
    /// · Win10 Standard：1.5（明显放缓，给软渲染留时间）
    /// · Win10 Legacy：2.0（最大降级）
    /// </summary>
    public static double AnimationScaleFactor { get; private set; } = 1.0;

    /// <summary>是否启用 BoxShadow（Win10 软渲染下禁用）
    /// · Win11 22H2+：true
    /// · 其他：false（用纯色边框替代，避免软渲染卡顿）
    /// </summary>
    public static bool EnableShadows { get; private set; } = true;

    /// <summary>是否启用悬停弹簧动画（Win10 关闭，减小 60% 重绘）
    /// · Win11 22H2+：true
    /// · 其他：false
    /// </summary>
    public static bool EnableHoverSpring { get; private set; } = true;

    /// <summary>最大并发动画数（Win10 限制为 2，避免 CPU 抢占）
    /// </summary>
    public static int MaxConcurrentAnimations { get; private set; } = 16;

    /// <summary>是否启用高斯模糊阴影（粒子光晕等大阴影）
    /// · Win10 软渲染下高斯模糊极慢，必须禁用
    /// </summary>
    public static bool EnableBlurShadows { get; private set; } = true;

    /// <summary>帧率目标：默认 60 FPS
    /// · Win10 软渲染下限制 30 FPS（与 RefreshRate 匹配），避免无效 60Hz 渲染
    /// </summary>
    public static int TargetFps { get; private set; } = 60;

    /// <summary>当前性能档位（来自 <see cref="WindowsVersion"/>）</summary>
    public static WindowsVersion.PerformanceTier Tier { get; private set; } = WindowsVersion.PerformanceTier.Win11FullAcrylic;

    /// <summary>初始化性能档位（应在 OnOpened 时调用）
    /// </summary>
    public static void Initialize()
    {
        Tier = WindowsVersion.CurrentTier;
        switch (Tier)
        {
            case WindowsVersion.PerformanceTier.Win11FullAcrylic:
                // 默认值，Win11 22H2+ 完整硬件 Acrylic
                AnimationScaleFactor = 1.0;
                EnableShadows = true;
                EnableHoverSpring = true;
                MaxConcurrentAnimations = 16;
                EnableBlurShadows = true;
                TargetFps = 60;
                break;
            case WindowsVersion.PerformanceTier.Win11Mica:
                // Win11 21H2 Mica：稍微降级
                AnimationScaleFactor = 1.1;
                EnableShadows = true;
                EnableHoverSpring = true;
                MaxConcurrentAnimations = 8;
                EnableBlurShadows = true;
                TargetFps = 60;
                break;
            case WindowsVersion.PerformanceTier.Win10Standard:
                // Win10 1903+：明显降级
                AnimationScaleFactor = 1.5;
                EnableShadows = false;       // 软渲染下阴影极慢
                EnableHoverSpring = false;   // 关闭悬停弹簧
                MaxConcurrentAnimations = 4;
                EnableBlurShadows = false;   // 关闭高斯模糊阴影
                TargetFps = 30;
                break;
            case WindowsVersion.PerformanceTier.Legacy:
                // Win10 1809 及以下：最大降级
                AnimationScaleFactor = 2.0;
                EnableShadows = false;
                EnableHoverSpring = false;
                MaxConcurrentAnimations = 2;
                EnableBlurShadows = false;
                TargetFps = 30;
                break;
        }
        Console.WriteLine($"[PerformanceManager] 档位={Tier}, 动画倍率={AnimationScaleFactor:F1}, 阴影={EnableShadows}, 弹簧={EnableHoverSpring}, 目标FPS={TargetFps}");
    }

    /// <summary>缩放动画时长（应用 PerformanceManager.AnimationScaleFactor）
    /// </summary>
    public static TimeSpan ScaleDuration(TimeSpan original)
    {
        return TimeSpan.FromMilliseconds(original.TotalMilliseconds * AnimationScaleFactor);
    }
}
#endif
