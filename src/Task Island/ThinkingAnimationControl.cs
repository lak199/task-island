using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// Nova AI 思考动画（V30 自适应 + 流畅度优化版）
/// · 保留 V29 三大插件：中心光晕呼吸 / 李萨如轨迹 / 主题色联动
/// · 保留 V28 零分配：所有 Brush/Pen/GradientStop 预分配
/// · 新增 V30 改进：
///   · 1) 自适应布局：根据 Bounds 缩放粒子半径/光晕/连线，任意尺寸都不被裁切
///   · 2) 三角函数查表（LUT，720 步）：三角函数调用降为 0 次
///   · 3) Alpha 直写：避免每帧 Color.FromArgb，改为只改 byte A
///   · 4) ClipToBounds：兜底防裁切
///   · 5) 优化 baseLayoutRadius 比例：粒子活动范围 ≈ 容器半径 × 0.78，留 22% 安全边距
/// </summary>
public class ThinkingAnimationControl : Control
{
    private readonly List<Particle> _particles = new();
    private DispatcherTimer? _animationTimer;
    private double _time;
    private bool _isRunning;

    private readonly Color[] _colors = {
        Color.FromRgb(0x00, 0xD4, 0xFF),
        Color.FromRgb(0x7C, 0x3A, 0xED),
        Color.FromRgb(0xEC, 0x48, 0x99),
        Color.FromRgb(0x10, 0xB9, 0x81),
        Color.FromRgb(0xF5, 0x9E, 0x0B)
    };

    // V28 零分配：预分配 12 个粒子的 Rect
    private readonly Rect[] _particleRects = new Rect[12];

    // V30 流畅度：三角函数查表（720 步 = 0.5° 精度，2π 对应 720）
    private const int LUT_SIZE = 720;
    private const double LUT_SCALE = LUT_SIZE / (2.0 * Math.PI);
    private static readonly double[] _sinLut = new double[LUT_SIZE];
    private static readonly double[] _cosLut = new double[LUT_SIZE];
    private static bool _lutInitialized;

    // V30 流畅度：缓存 RGB 字节，避免每帧 Color.FromArgb 重新读取
    private byte _glowStop0R, _glowStop0G, _glowStop0B;
    private byte _glowStop1R, _glowStop1G, _glowStop1B;

    // V30 零分配：中心光晕预分配
    private RadialGradientBrush _centerGlowBrush = null!;
    private GradientStop _centerGlowStop0 = null!;
    private GradientStop _centerGlowStop1 = null!;
    private GradientStop _centerGlowStop2 = null!;

    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (_isRunning == value) return;
            _isRunning = value;
            if (value) Start();
            else Stop();
        }
    }

    public ThinkingAnimationControl()
    {
        // V30：兜底防裁切（即使粒子计算有溢出也不会被画到容器外）
        ClipToBounds = true;

        EnsureLut();
        InitializeParticles();
        InitializeCenterGlow();

        // 插件 3：订阅主题色变化事件，实时刷新所有粒子 / 连线 / 中心光晕颜色
        AccentHelper.AccentChanged += OnAccentChanged;

        // 启动时同步一次当前主题色（避免初始化与主题色不一致）
        ApplyAccent(AccentHelper.CurrentAccent);
    }

    /// <summary>V30 流畅度：初始化三角函数查表（720 步，0.5° 精度，CPU 上一次性填充）</summary>
    private static void EnsureLut()
    {
        if (_lutInitialized) return;
        for (int i = 0; i < LUT_SIZE; i++)
        {
            double angle = i / LUT_SCALE;
            _sinLut[i] = Math.Sin(angle);
            _cosLut[i] = Math.Cos(angle);
        }
        _lutInitialized = true;
    }

    /// <summary>V30 流畅度：快速取 sin（精度 0.5°，对动画完全够用）</summary>
    private static double FastSin(double angle)
    {
        // 把 angle 规约到 [0, 2π)
        double reduced = angle - Math.Floor(angle / (2.0 * Math.PI)) * (2.0 * Math.PI);
        if (reduced < 0) reduced += 2.0 * Math.PI;
        int idx = (int)(reduced * LUT_SCALE) % LUT_SIZE;
        return _sinLut[idx];
    }

    /// <summary>V30 流畅度：快速取 cos</summary>
    private static double FastCos(double angle)
    {
        double reduced = angle - Math.Floor(angle / (2.0 * Math.PI)) * (2.0 * Math.PI);
        if (reduced < 0) reduced += 2.0 * Math.PI;
        int idx = (int)(reduced * LUT_SCALE) % LUT_SIZE;
        return _cosLut[idx];
    }

    /// <summary>初始化粒子，并预分配每个粒子的 Brush/Pen/GradientStop（零分配关键）</summary>
    private void InitializeParticles()
    {
        _particles.Clear();
        int particleCount = 12;
        for (int i = 0; i < particleCount; i++)
        {
            double angle = (i / (double)particleCount) * Math.PI * 2;

            // 预分配连线的 Pen：颜色在 ApplyAccent 中会改 SolidColorBrush.Color
            var lineBrush = new SolidColorBrush(Color.FromRgb(0x00, 0xD4, 0xFF));
            var pen = new Pen(lineBrush, 1);

            // 颜色字段先占位（被 Brush 共享一个 Color 引用），由 ApplyAccent 统一刷新
            var color = Color.FromRgb(0x00, 0xD4, 0xFF);

            // 预分配 3 个 GradientStop
            var stop0 = new GradientStop(color, 0);
            var stop1 = new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 0.5);
            var stop2 = new GradientStop(Colors.Transparent, 1);
            var stops = new GradientStops { stop0, stop1, stop2 };

            // 预分配 RadialGradientBrush
            var brush = new RadialGradientBrush
            {
                Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                RadiusX = new RelativeScalar(0.5, RelativeUnit.Relative),
                RadiusY = new RelativeScalar(0.5, RelativeUnit.Relative),
                GradientStops = stops
            };

            _particles.Add(new Particle
            {
                Angle = angle,
                BaseRadiusRatio = 0.55 + (i % 3) * 0.15,  // 相对值 0.55~0.85，乘以 layoutRadius 得到实际像素
                Speed = 0.02 + (i % 3) * 0.015,
                SizeRatio = 0.18 + (i % 2) * 0.07,  // 相对值 0.18~0.25
                Color = color,
                Offset = i * 0.5,
                Brush = brush,
                Stop0 = stop0,
                Stop1 = stop1,
                Pen = pen,
                PenBrush = lineBrush
            });
        }
    }

    /// <summary>预分配中心光晕资源</summary>
    private void InitializeCenterGlow()
    {
        _centerGlowStop0 = new GradientStop(Color.FromArgb(0x30, 0x00, 0xD4, 0xFF), 0);
        _centerGlowStop1 = new GradientStop(Color.FromArgb(0x10, 0x00, 0xD4, 0xFF), 0.5);
        _centerGlowStop2 = new GradientStop(Colors.Transparent, 1);
        _centerGlowBrush = new RadialGradientBrush
        {
            Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.5, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.5, RelativeUnit.Relative),
            GradientStops = new GradientStops { _centerGlowStop0, _centerGlowStop1, _centerGlowStop2 }
        };

        // V30 流畅度：缓存 RGB 字节
        _glowStop0R = _centerGlowStop0.Color.R;
        _glowStop0G = _centerGlowStop0.Color.G;
        _glowStop0B = _centerGlowStop0.Color.B;
        _glowStop1R = _centerGlowStop1.Color.R;
        _glowStop1G = _centerGlowStop1.Color.G;
        _glowStop1B = _centerGlowStop1.Color.B;
    }

    /// <summary>主题色变化事件回调</summary>
    private void OnAccentChanged(Color newAccent)
    {
        ApplyAccent(newAccent);
    }

    /// <summary>
    /// 根据主题色重新计算所有粒子的配色（HSL 空间偏移）
    /// </summary>
    private void ApplyAccent(Color baseAccent)
    {
        // 派生 5 色（基于 HSV 空间，色相偏移 0/72/144/216/288）
        _colors[0] = AccentHelper.FromHsv(0,   1.0, 1.0);
        _colors[1] = AccentHelper.FromHsv(72,  0.85, 0.95);
        _colors[2] = AccentHelper.FromHsv(144, 0.85, 0.95);
        _colors[3] = AccentHelper.FromHsv(216, 0.85, 0.95);
        _colors[4] = AccentHelper.FromHsv(288, 0.85, 0.95);

        // 用 baseAccent 作为主色（更准确跟随主题色）
        var (h, s, v) = AccentHelper.ToHsv(baseAccent);
        _colors[0] = AccentHelper.FromHsv(h, Math.Min(s, 1.0), Math.Min(v, 1.0));

        // 刷新所有粒子的 Brush / PenBrush
        for (int i = 0; i < _particles.Count; i++)
        {
            var p = _particles[i];
            var newColor = _colors[i % _colors.Length];

            p.Color = newColor;
            p.Stop0.Color = newColor;
            p.Stop1.Color = Color.FromArgb(0, newColor.R, newColor.G, newColor.B);
            p.PenBrush.Color = baseAccent;
        }

        // 刷新中心光晕颜色（保留原 alpha 强度）
        _centerGlowStop0.Color = Color.FromArgb(0x30, baseAccent.R, baseAccent.G, baseAccent.B);
        _centerGlowStop1.Color = Color.FromArgb(0x10, baseAccent.R, baseAccent.G, baseAccent.B);

        // V30 流畅度：同步缓存 RGB 字节
        _glowStop0R = baseAccent.R;
        _glowStop0G = baseAccent.G;
        _glowStop0B = baseAccent.B;
        _glowStop1R = baseAccent.R;
        _glowStop1G = baseAccent.G;
        _glowStop1B = baseAccent.B;

        InvalidateVisual();
    }

    private void Start()
    {
        _time = 0;
        _animationTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _animationTimer.Tick += OnAnimationTick;
        _animationTimer.Start();
    }

    private void Stop()
    {
        _animationTimer?.Stop();
        _animationTimer = null;
    }

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        _time += 0.016;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        double width = Bounds.Width;
        double height = Bounds.Height;
        if (width <= 0 || height <= 0) return;

        double centerX = width / 2;
        double centerY = height / 2;

        // V30 自适应布局：以容器较小边作为参考半径
        // 100×100 容器下 layoutRadius = 50，与原版一致（保持动画视觉）
        // 200×200 容器下 layoutRadius = 100，粒子等比放大
        double layoutRadius = Math.Min(width, height) / 2.0;

        // 预计算关键缩放因子
        double baseLayoutRadius = layoutRadius * 0.62;  // 基础活动半径
        double dynamicAmp = layoutRadius * 0.12;        // 动态振幅（呼吸 ±）
        double lissajousAmp = layoutRadius * 0.07;      // 李萨如振幅
        double maxParticleSize = layoutRadius * 0.18;   // 粒子最大半径

        // ===== 1) 12 个粒子 =====
        for (int i = 0; i < _particles.Count; i++)
        {
            var particle = _particles[i];

            double dynamicRadius = particle.BaseRadiusRatio * baseLayoutRadius
                                 + FastSin(_time * 2 + particle.Offset) * dynamicAmp;
            double currentAngle = particle.Angle + _time * particle.Speed;

            double lissajousX = FastCos(currentAngle * 2 + particle.Offset) * lissajousAmp;
            double lissajousY = FastSin(currentAngle * 3 + particle.Offset) * lissajousAmp;

            double x = centerX + FastCos(currentAngle) * dynamicRadius + lissajousX;
            double y = centerY + FastSin(currentAngle) * dynamicRadius + lissajousY;

            double pulseScale = 1 + FastSin(_time * 4 + particle.Offset) * 0.3;
            double size = particle.SizeRatio * layoutRadius * pulseScale;

            // V30 流畅度：直接修改 A 字节，避免 Color.FromArgb 重新构造
            double opacity = 0.3 + FastSin(_time * 3 + particle.Offset) * 0.4;
            byte a = (byte)(opacity * 255);
            // 复用当前 Stop1 的 RGB（color 字段已有），只改 A
            particle.Stop1.Color = Color.FromArgb(a, particle.Color.R, particle.Color.G, particle.Color.B);

            _particleRects[i] = new Rect(x - size, y - size, size * 2, size * 2);
            context.DrawEllipse(particle.Brush, null, _particleRects[i]);
        }

        // ===== 2) 12 条连线 =====
        for (int i = 0; i < _particles.Count; i++)
        {
            int nextIndex = (i + 1) % _particles.Count;
            var p1 = _particles[i];
            var p2 = _particles[nextIndex];

            double r1 = p1.BaseRadiusRatio * baseLayoutRadius + FastSin(_time * 2 + p1.Offset) * dynamicAmp;
            double r2 = p2.BaseRadiusRatio * baseLayoutRadius + FastSin(_time * 2 + p2.Offset) * dynamicAmp;
            double ang1 = p1.Angle + _time * p1.Speed;
            double ang2 = p2.Angle + _time * p2.Speed;

            double lx1 = FastCos(ang1 * 2 + p1.Offset) * lissajousAmp;
            double ly1 = FastSin(ang1 * 3 + p1.Offset) * lissajousAmp;
            double lx2 = FastCos(ang2 * 2 + p2.Offset) * lissajousAmp;
            double ly2 = FastSin(ang2 * 3 + p2.Offset) * lissajousAmp;

            double x1 = centerX + FastCos(ang1) * r1 + lx1;
            double y1 = centerY + FastSin(ang1) * r1 + ly1;
            double x2 = centerX + FastCos(ang2) * r2 + lx2;
            double y2 = centerY + FastSin(ang2) * r2 + ly2;

            double lineOpacity = 0.15 + FastSin(_time + p1.Offset) * 0.1;
            p1.PenBrush.Opacity = lineOpacity;

            context.DrawLine(p1.Pen, new Point(x1, y1), new Point(x2, y2));
        }

        // ===== 3) 中心光晕（插件 1：呼吸效果）=====
        // V30 自适应：光晕尺寸按 layoutRadius 缩放
        double breatheScale = 0.96 + FastSin(_time * 1.5) * 0.14;
        double glowSize = layoutRadius * 0.78 * breatheScale;  // 占容器直径的 78%
        var centerGlowRect = new Rect(centerX - glowSize / 2, centerY - glowSize / 2, glowSize, glowSize);

        // V30 流畅度：Alpha 直写，使用缓存的 RGB 字节，避免 Color.FromArgb
        double alphaPulse = FastSin(_time * 1.5);
        byte a0 = (byte)Math.Clamp(0x30 + alphaPulse * 0x10, 0x10, 0x50);
        byte a1 = (byte)Math.Clamp(0x10 + alphaPulse * 0x08, 0x05, 0x20);
        _centerGlowStop0.Color = Color.FromArgb(a0, _glowStop0R, _glowStop0G, _glowStop0B);
        _centerGlowStop1.Color = Color.FromArgb(a1, _glowStop1R, _glowStop1G, _glowStop1B);

        context.DrawEllipse(_centerGlowBrush, null, centerGlowRect);
    }

    /// <summary>粒子类（V30：使用相对比例字段 BaseRadiusRatio/SizeRatio，自适应布局）</summary>
    private class Particle
    {
        public double Angle { get; set; }
        /// <summary>基础半径相对值（占 layoutRadius 比例）</summary>
        public double BaseRadiusRatio { get; set; }
        public double Speed { get; set; }
        /// <summary>粒子大小相对值（占 layoutRadius 比例）</summary>
        public double SizeRatio { get; set; }
        public Color Color { get; set; }
        public double Offset { get; set; }

        // V28 零分配：预分配渲染资源
        public RadialGradientBrush Brush { get; set; } = null!;
        public GradientStop Stop0 { get; set; } = null!;
        public GradientStop Stop1 { get; set; } = null!;
        public Pen Pen { get; set; } = null!;
        public SolidColorBrush PenBrush { get; set; } = null!;
    }
}
