using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>真实音频驱动的频谱律动可视化控件
/// · 订阅 MediaService 的 FFT 频谱数据（系统音频输出 WASAPI Loopback 采集 + FFT 分析）
/// · 12 频段 FFT 数据聚合为 5 个可视化柱（低频→高频，对数频率分布）
/// · 没有音频时柱子完全静止，有音频时随节奏跳动
/// · 声音越大柱子越高（振幅与音量成正比）
/// · ADSR 不对称平滑（快速上升 0.55 + 缓慢回落 0.10）让律动自然不闪烁
/// · 5 色频段渐变：低频暖红 → 中频黄 → 高频青</summary>
public class HeartbeatVisualizer : Control
{
    // 5 根音波柱的当前振幅（0~1），用于渲染
    private readonly double[] _current = new double[5];
    // 5 根柱的目标振幅（由真实 FFT 数据决定）
    private readonly double[] _target = new double[5];

    // 上次收到 FFT 数据的时间（用于检测音频是否中断）
    private DateTime _lastFftTime = DateTime.MinValue;

    // 60fps 渲染定时器（始终运行，做 ADSR 平滑过渡 + 静音归零）
    private readonly DispatcherTimer _timer;

    // 是否已订阅 MediaService 事件
    private bool _subscribed;

    // 频段颜色（静态缓存，避免每帧 GC）
    private static readonly IBrush[] BandBrushes =
    {
        new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B), 0.95), // 低频 暖红
        new SolidColorBrush(Color.FromRgb(0xFF, 0xA9, 0x4D), 0.95), // 中低频 橙
        new SolidColorBrush(Color.FromRgb(0xFF, 0xD9, 0x3D), 0.95), // 中频 黄
        new SolidColorBrush(Color.FromRgb(0x4E, 0xCD, 0xC4), 0.95), // 中高频 青绿
        new SolidColorBrush(Color.FromRgb(0x00, 0xD4, 0xFF), 0.95), // 高频 青蓝
    };

    /// <summary>是否正在播放音乐（由 MainWindow 在媒体状态变化时设置）
    /// 设为 false 时柱子会平滑归零并完全静止</summary>
    public bool IsPlaying { get; set; }

    public HeartbeatVisualizer()
    {
        // 60fps 让律动顺滑（真实音频律动要 30fps 以上才不卡顿）
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1.0 / 60), DispatcherPriority.Render, OnTick);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // 控件挂载到可视化树时订阅 MediaService 的真实 FFT 频谱数据
        if (!_subscribed)
        {
            MediaService.Instance.FrequencyDataChanged += OnFrequencyData;
            _subscribed = true;
        }
        if (!_timer.IsEnabled) _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        // 控件离开可视化树时取消订阅，避免内存泄漏
        if (_subscribed)
        {
            MediaService.Instance.FrequencyDataChanged -= OnFrequencyData;
            _subscribed = false;
        }
        _timer.Stop();
        // 离开可视化树时清零，避免下次附加时残留
        for (int i = 0; i < _current.Length; i++)
        {
            _current[i] = 0;
            _target[i] = 0;
        }
    }

    /// <summary>收到 MediaService 的 12 频段 FFT 数据，聚合为 5 个柱的目标值
    /// 12 频段按对数频率分布（80Hz~Nyquist），聚合方案：
    /// · bands[0..2]  → 低频柱（80-250Hz，鼓点/贝斯，取峰值突出节奏感）
    /// · bands[3..5]  → 中低频柱（250-1kHz，人声基频）
    /// · bands[6..8]  → 中频柱（1-4kHz，人声/和声）
    /// · bands[9..10] → 中高频柱（4-10kHz，镲片/高音）
    /// · bands[11]    → 高频柱（10kHz+，空气感）
    /// 数据由 MediaService 在 UI 线程推送（见 MediaService.ComputeFft 末尾 Dispatcher.UIThread.Post）</summary>
    private void OnFrequencyData(float[] bands)
    {
        _lastFftTime = DateTime.UtcNow;
        if (bands == null || bands.Length < 12) return;

        // 低频：取峰值（鼓点瞬态突出），稍加增益让节奏感更强
        _target[0] = Math.Max(bands[0], Math.Max(bands[1], bands[2])) * 1.05;
        // 中低频：均值
        _target[1] = (bands[3] + bands[4] + bands[5]) / 3.0;
        // 中频：均值，稍降系数（人耳对中频最敏感，避免过突）
        _target[2] = (bands[6] + bands[7] + bands[8]) / 3.0 * 0.95;
        // 中高频：均值
        _target[3] = (bands[9] + bands[10]) / 2.0 * 0.9;
        // 高频：单值（空气感）
        _target[4] = bands[11] * 0.85;
    }

    /// <summary>60fps 渲染回调：ADSR 平滑 + 静音归零</summary>
    private void OnTick(object? sender, EventArgs e)
    {
        // 如果超过 300ms 没收到 FFT 数据，或外部标记非播放状态 → 视为静音
        // 静音时所有 target 归零，柱子会平滑回落到 0 并完全静止
        bool audioSilent = (DateTime.UtcNow - _lastFftTime).TotalMilliseconds > 300 || !IsPlaying;
        if (audioSilent)
        {
            for (int i = 0; i < _target.Length; i++)
                _target[i] = 0;
        }

        // ADSR 不对称衰减：上升快（0.55）、下降慢（0.10）
        // 模拟真实音包络：鼓点瞬间弹起、缓慢回落
        for (int i = 0; i < _current.Length; i++)
        {
            double diff = _target[i] - _current[i];
            double rate = diff > 0 ? 0.55 : 0.10;
            _current[i] += diff * rate;

            // 静音时直接归零（避免 0.10 系数导致长时间残留抖动）
            if (audioSilent && _current[i] < 0.005)
                _current[i] = 0;
            else
                _current[i] = Math.Clamp(_current[i], 0, 1.05);
        }

        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        var midY = h / 2.0;
        var barCount = _current.Length;
        var gap = w / (barCount * 2.0);
        var barWidth = gap * 0.7;
        var maxAmp = h * 0.45;

        // 5 根柱对称于中线，频率从左到右（低→高），颜色暖→冷
        for (int i = 0; i < barCount; i++)
        {
            var x = gap + i * (gap * 2.0) - barWidth / 2.0;
            var amp = maxAmp * _current[i];
            var top = midY - amp;
            var bottom = midY + amp;
            var rect = new Rect(x, top, barWidth, bottom - top);
            var radius = (float)(barWidth / 2.0);
            context.FillRectangle(BandBrushes[i], rect, radius);
        }
    }
}
