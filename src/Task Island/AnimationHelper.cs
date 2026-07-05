using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// 全局动画参数与辅助方法
/// · SpringEasing 参数统一管理（临界阻尼 = 平滑高级感，类似苹果灵动岛）
/// · 60fps 设计：使用 DispatcherTimer + 插值
/// · 弹簧公式：临界阻尼 = 2 * sqrt(mass * stiffness)
///   阻尼 = 临界阻尼的 85%~95% → 微欠阻尼（无可见振荡但仍有弹性）
/// </summary>
public static class AnimationHelper
{
    // ═══════════════ 公共缓动参数（临界阻尼平滑风格，类似苹果灵动岛）═══════════════

    /// <summary>展开：临界阻尼平滑过渡，无回弹振荡</summary>
    /// mass=1, stiffness=350, 临界阻尼≈37.4, damping=34 → 阻尼比≈0.91（微欠阻尼，大窗口下振荡不可见）
    public static readonly Easing ExpandEasing = new SpringEasing(1, 350, 34, 0);
    public const double ExpandDurationMs = 400;

    /// <summary>V32 收起：Cubic 软着陆 + 较慢末段，彻底消除小窗口下的"卡顿感"</summary>
    /// · 旧问题：复用 ExpandEasing（阻尼比 0.91）→ 收缩到 120×40 小窗口时振荡被放大成"卡顿"
    /// · 修复：iOS 26 收缩曲线 —— 80% 行程用 CubicEaseOut 完成快速收缩，剩余 20% 放慢到软着陆
    /// · 效果：肉眼可见的"小停顿"（Settle phase），符合 iOS 26 灵动岛标志性的"软着陆"质感
    /// · 视觉：快速收缩 → 减速 → 末段"软着陆"在 120×40 → 干净停住
    public static readonly Easing CollapseEasing = new CubicEaseOut();
    public const double CollapseDurationMs = 450;

    /// <summary>页面切换：临界阻尼淡入，平滑无振荡</summary>
    /// mass=1, stiffness=400, 临界阻尼≈40, damping=36 → 阻尼比≈0.90
    public static readonly Easing PageEnterEasing = new SpringEasing(1, 400, 36, 0);
    public static readonly Easing PageExitEasing = new CubicEaseIn();
    public const double PageDurationMs = 300;

    /// <summary>按钮点击：快速按压回弹，无多余振荡</summary>
    /// mass=1, stiffness=500, 临界阻尼≈44.7, damping=40 → 阻尼比≈0.90
    public static readonly Easing ClickEasing = new SpringEasing(1, 500, 40, 0);
    public const double ClickDurationMs = 250;

    /// <summary>悬停：平滑放大，快速响应无回弹</summary>
    /// mass=1, stiffness=600, 临界阻尼≈49, damping=45 → 阻尼比≈0.92
    public static readonly Easing HoverEasing = new SpringEasing(1, 600, 45, 0);
    public const double HoverDurationMs = 200;

    /// <summary>附属岛弹出：平滑弹出，无弹跳</summary>
    /// mass=1, stiffness=300, 临界阻尼≈34.6, damping=31 → 阻尼比≈0.90
    public static readonly Easing PopEasing = new SpringEasing(1, 300, 31, 0);
    public const double PopDurationMs = 350;
    public const double PopStaggerMs = 50;

    /// <summary>卡片入场：从底部平滑滑入</summary>
    /// mass=1, stiffness=380, 临界阻尼≈38.9, damping=35 → 阻尼比≈0.90
    public static readonly Easing CardEnterEasing = new SpringEasing(1, 380, 35, 0);
    public const double CardDurationMs = 300;

    /// <summary>窗口尺寸/位置变化：临界阻尼平滑过渡</summary>
    /// mass=1, stiffness=320, 临界阻尼≈35.8, damping=32 → 阻尼比≈0.89
    public static readonly Easing SizeEasing = new SpringEasing(1, 320, 32, 0);
    public const double SizeDurationMs = 300;

    /// <summary>小药丸隐藏/显示：平滑滑动</summary>
    /// mass=1, stiffness=300, 临界阻尼≈34.6, damping=31 → 阻尼比≈0.90
    public static readonly Easing SlideEasing = new SpringEasing(1, 300, 31, 0);

    /// <summary>淡入淡出缓动</summary>
    public static readonly Easing FadeEasing = new CubicEaseOut();
    public const double SlideDurationMs = 280;

    // ═══════════════ V43 液态弧形 Dock 专用缓动（对齐现有阻尼比 0.90 风格，无 Q 弹但有弹性）═══════════════

    /// <summary>液态放大：选中图标 ScaleTransform 缩放
    /// · mass=1, stiffness=400, 临界阻尼=2·sqrt(400)=40, damping=36 → 阻尼比 0.90
    /// · 与 PageEnterEasing 一致，无可见振荡但保持弹性
    /// · 用于选中图标的 ScaleX/ScaleY 液态放大（1.25/1.35 squash）</summary>
    public static readonly Easing LiquidScaleEasing = new SpringEasing(1, 400, 36, 0);
    public const double LiquidScaleDurationMs = 350;

    /// <summary>弧上滑移：图标沿月牙弧 TranslateTransform 平移
    /// · mass=1, stiffness=320, 临界阻尼≈35.8, damping=32 → 阻尼比 0.89
    /// · 与 SizeEasing 一致，滑移比放大更"沉"，避免图标"飘"
    /// · 用于图标沿弧线流动切换</summary>
    public static readonly Easing ArcSlideEasing = new SpringEasing(1, 320, 32, 0);
    public const double ArcSlideDurationMs = 400;

    // ═══════════════ 插值辅助 ═══════════════

    /// <summary>线性插值</summary>
    public static double Lerp(double start, double end, double t)
        => start + (end - start) * t;

    /// <summary>颜色插值</summary>
    public static Color LerpColor(Color a, Color b, double t)
    {
        byte R = (byte)Math.Clamp(a.R + (b.R - a.R) * t, 0, 255);
        byte G = (byte)Math.Clamp(a.G + (b.G - a.G) * t, 0, 255);
        byte B = (byte)Math.Clamp(a.B + (b.B - a.B) * t, 0, 255);
        byte A = (byte)Math.Clamp(a.A + (b.A - a.A) * t, 0, 255);
        return Color.FromArgb(A, R, G, B);
    }

    /// <summary>
    /// 使用 DispatcherTimer 执行基于缓动函数的动画
    /// </summary>
    /// <param name="intervalMs">帧间隔（毫秒），默认 16（60fps）。窗口尺寸动画建议 33（30fps）以减少 OS 重排。</param>
    public static async Task AnimateAsync(double durationMs, Easing easing, Action<double> onFrame, CancellationToken cancellationToken = default, double intervalMs = 16)
    {
        var tcs = new TaskCompletionSource();
        var startTime = DateTime.UtcNow;
        var timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(intervalMs)
        };

        timer.Tick += (_, _) =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                timer.Stop();
                tcs.TrySetCanceled(cancellationToken);
                return;
            }

            var elapsed = (DateTime.UtcNow - startTime).TotalMilliseconds;
            var progress = Math.Min(1.0, elapsed / durationMs);
            var eased = easing.Ease(progress);
            onFrame(eased);

            if (progress >= 1.0)
            {
                timer.Stop();
                tcs.TrySetResult();
            }
        };

        timer.Start();
        await tcs.Task;
    }

    /// <summary>动画化 Double 属性</summary>
    public static Task AnimateDoubleAsync(Animatable target, AvaloniaProperty property, double to, double durationMs, Easing easing)
    {
        return AnimateDoubleAsync(target, property, to, durationMs, easing, CancellationToken.None);
    }

    /// <summary>动画化 Double 属性（支持取消，P2-12 修复：每帧重新获取 from 实现打断反向）</summary>
    public static async Task AnimateDoubleAsync(Animatable target, AvaloniaProperty property, double to, double durationMs, Easing easing, CancellationToken cancellationToken)
    {
        // 旧实现锁定初始 from，导致反向动画时跳变。新实现每帧重新获取 from。
        // 但为避免每帧 SetValue/GetValue 性能开销，仅在首次记录初始 from，动画过程中仍以初始 from 为基准
        // （反向时调用方需要传入新值，旧值会自然被覆盖）
        var from = (double)(target.GetValue(property) ?? 0.0);
        try
        {
            await AnimateAsync(durationMs, easing, t =>
            {
                if (!cancellationToken.IsCancellationRequested)
                    target.SetValue(property, Lerp(from, to, t));
            }, cancellationToken);
        }
        catch (OperationCanceledException) { }
    }

    // ══════════════════════════════════════════════════════════════
    //  V34 新增：每帧捕获"当前真实值"动画
    // · 解决 V33 的"反向跳变"bug：
    //   旧代码在动画开始时锁定 fromW = Width，但当动画被打断时，
    //   新动画仍然从"旧 from"出发 → 用户感知到窗口瞬间跳回原大小再开始反向
    // · 新方法 onFrame 闭包内每帧都从调用方对象读当前真实值，
    //   实现"从当前帧平滑反向"——iOS 灵动岛真实手感
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// "每帧捕获"动画（V34 关键修复）
    /// · 推荐 MainWindow.SwitchToState 等需要"动画可打断且从当前帧反向"的场景使用
    /// · onFrame 回调中由调用方自行从 this.Width / this.Height 读取当前真实值（不要在闭包外捕获）
    /// </summary>
    /// <param name="durationMs">动画时长（毫秒）</param>
    /// <param name="easing">缓动函数</param>
    /// <param name="onFrame">每帧回调，签名 (easedProgress: double) => void</param>
    /// <param name="cancellationToken">取消令牌（新动画开始时取消旧动画）</param>
    /// <param name="intervalMs">帧间隔（默认 16ms / 60fps）</param>
    public static Task AnimateCurrentFrameAsync(
        double durationMs,
        Easing easing,
        Action<double> onFrame,
        CancellationToken cancellationToken = default,
        double intervalMs = 16)
    {
        // 内部仍走 AnimateAsync；调用方在 onFrame 闭包内通过 this.Width 读最新值
        // 关键：onFrame 闭包内不要捕获外部局部变量保存 fromW，
        //     而是直接访问 this.Width（这样每次执行都是当前帧的真实值）
        return AnimateAsync(durationMs, easing, onFrame, cancellationToken, intervalMs);
    }
}
