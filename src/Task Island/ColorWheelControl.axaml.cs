using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
///     圆环形色轮（ColorWheelControl）- V51 深色玻璃色轮美化版
///     · 14 个功能沿完整圆环均匀分布（360°/N），选中项旋转到 12 点位置放大 1.3×
///     · 非选中项降低透明度 0.55，选中项青色发光
///     · 玻璃轨道环 + 内发光 + 中心徽标，提升整体高级感
///     · 鼠标拖拽整体旋转，松手吸附到最近图标
///     · 液态弹性动画，支持随时打断反向
///     · 分栏模式 API：PageSelected/SelectByKey/Activate/Deactivate
/// </summary>
public partial class ColorWheelControl : UserControl
{
    // ═══ 圆环几何常量 ═══

    /// <summary>圆环半径（图标中心到圆心距离）。适配 200×440 容器中 184px 圆形玻璃</summary>
    private const double ArcRadius = 72.0;

    /// <summary>图标节点尺寸（Border 边长）。缩小到 24px 让 14 个图标在圆环上更协调</summary>
    private const double IconSize = 24.0;

    /// <summary>选中项放大倍率（顶部凸出，3D 高度感）。V50：缩小到 1.3 适配紧凑圆形</summary>
    private const double SelectedScale = 1.3;

    /// <summary>非选中项统一缩放（圆环均匀分布）。V50：0.82 让 14 个图标在圆环上更协调</summary>
    private const double NormalScale = 0.82;

    /// <summary>相邻图标角度步长（度）。圆环：360/N 均匀分布</summary>
    private double AngleStep => 360.0 / Math.Max(1, _vm.Items.Count);

    /// <summary>拖拽识别阈值（像素），超过则判定为拖拽而非点击</summary>
    private const double DragThreshold = 5.0;

    /// <summary>位置/缩放动画时长（毫秒），与液态弹性一致</summary>
    private const double AnimDurationMs = AnimationHelper.LiquidScaleDurationMs;  // 350ms

    // ═══ 字段 ═══

    private readonly ColorWheelViewModel _vm = new();

    /// <summary>动态创建的节点 Border 列表</summary>
    private readonly List<Border> _iconNodes = new();

    /// <summary>每个节点的平移变换（弧上定位，带 Transition）</summary>
    private readonly List<TranslateTransform> _iconTranslates = new();

    /// <summary>每个节点的缩放变换（凸出/衰减，带 Transition）</summary>
    private readonly List<ScaleTransform> _iconScales = new();

    /// <summary>每个节点的图标 Path（切换选中描边色）</summary>
    private readonly List<Path> _iconPaths = new();

    /// <summary>中心光晕缩放变换（呼吸动画）</summary>
    private ScaleTransform? _haloScale;

    /// <summary>动画定时器（30fps，光晕呼吸 + 选中项微呼吸）</summary>
    private DispatcherTimer? _animTimer;

    /// <summary>动画累计时间</summary>
    private double _animTime;

    // ═══ 拖拽状态 ═══
    private bool _pointerDown;
    private bool _isDragging;
    private Point _dragStartPoint;
    /// <summary>拖拽累计角度偏移（度）。正值=向右拖，选中项向左偏，右项转上弧顶</summary>
    private double _dragAngleOffset;
    /// <summary>按下时命中的图标 pageKey（用于区分点击/拖拽）</summary>
    private string? _pressedKey;

    // ═══ 公开事件/属性（分栏模式 MainWindow 依赖）═══

    public event Action<string>? PageSelected;
    public event Action? ApexChanged;
    public int SelectedIndex => _vm.SelectedIndex;

    // ═══ 构造函数 ═══

    public ColorWheelControl()
    {
        InitializeComponent();

        // 获取中心光晕的 ScaleTransform（V45 教训：RenderTransform 内 x:Name 不自动生成字段）
        _haloScale = CenterHalo.RenderTransform as ScaleTransform;

        BuildIcons();
        UpdateVisualState();

        _vm.SelectionChanged += OnSelectionChanged;

        _vm.Items.CollectionChanged += (_, _) =>
        {
            BuildIcons();
            UpdateVisualState();
        };

        SizeChanged += (_, _) =>
        {
            PositionHaloLayer();
            RepositionNodes();
        };
    }

    // ═══ 构建弧形节点 ═══

    /// <summary>动态创建 13 个图标节点（Border + TranslateTransform + ScaleTransform）</summary>
    private void BuildIcons()
    {
        IconsCanvas.Children.Clear();
        _iconNodes.Clear();
        _iconTranslates.Clear();
        _iconScales.Clear();
        _iconPaths.Clear();

        for (int i = 0; i < _vm.Items.Count; i++)
        {
            var item = _vm.Items[i];

            // 平移变换：弧上定位（带液态弹性 Transition，选中切换时平滑旋转）
            var translate = new TranslateTransform(0, 0)
            {
                Transitions = CreateTranslateTransitions()
            };
            _iconTranslates.Add(translate);

            // 缩放变换：凸出/衰减（带 Transition）
            var scale = new ScaleTransform(1.0, 1.0)
            {
                Transitions = CreateScaleTransitions()
            };
            _iconScales.Add(scale);

            // 图标 Path（Lucide 描边风格）。V50：缩小到 20px 适配紧凑圆形玻璃
            var iconPath = new Path
            {
                Width = 20,
                Height = 20,
                Stretch = Stretch.Uniform,
                Stroke = Brushes.White,
                StrokeThickness = 1.8,
                StrokeLineCap = PenLineCap.Round,
                StrokeJoin = PenLineJoin.Round,
                Fill = Brushes.Transparent,
                Data = Geometry.Parse(item.IconPath),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            _iconPaths.Add(iconPath);

            // 内层 Grid：承载图标，缩放围绕中心
            var innerGrid = new Grid
            {
                Width = IconSize,
                Height = IconSize,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = scale,
                RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            };
            innerGrid.Children.Add(iconPath);

            // 节点 Border：透明背景，承载内层 Grid，平移定位
            var node = new Border
            {
                Classes = { "arc-node" },
                Width = IconSize,
                Height = IconSize,
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Child = innerGrid,
                RenderTransform = translate,
                RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
            };
            node.SetValue(Canvas.LeftProperty, 0.0);
            node.SetValue(Canvas.TopProperty, 0.0);

            ToolTip.SetTip(node, item.Title);

            // 按下时记录命中图标（冒泡到 UserControl 处理拖拽/点击）
            var pageKey = item.PageKey;
            node.PointerPressed += (_, _) => _pressedKey = pageKey;

            _iconNodes.Add(node);
            IconsCanvas.Children.Add(node);
        }

        PositionHaloLayer();
        RepositionNodes();
    }

    /// <summary>创建平移变换的 Transition（液态弹性）</summary>
    private static Transitions CreateTranslateTransitions() => new()
    {
        new DoubleTransition
        {
            Property = TranslateTransform.XProperty,
            Duration = TimeSpan.FromMilliseconds(AnimDurationMs),
            Easing = AnimationHelper.LiquidScaleEasing
        },
        new DoubleTransition
        {
            Property = TranslateTransform.YProperty,
            Duration = TimeSpan.FromMilliseconds(AnimDurationMs),
            Easing = AnimationHelper.LiquidScaleEasing
        }
    };

    /// <summary>创建缩放变换的 Transition（液态弹性）</summary>
    private static Transitions CreateScaleTransitions() => new()
    {
        new DoubleTransition
        {
            Property = ScaleTransform.ScaleXProperty,
            Duration = TimeSpan.FromMilliseconds(AnimDurationMs),
            Easing = AnimationHelper.LiquidScaleEasing
        },
        new DoubleTransition
        {
            Property = ScaleTransform.ScaleYProperty,
            Duration = TimeSpan.FromMilliseconds(AnimDurationMs),
            Easing = AnimationHelper.LiquidScaleEasing
        }
    };

    // ═══ 几何计算 ═══

    /// <summary>圆心横坐标（控件水平中心）</summary>
    private double CenterX => Bounds.Width > 0 ? Bounds.Width / 2 : 100;

    /// <summary>圆心纵坐标（控件垂直中心，圆环居中）</summary>
    private double ApexY => Bounds.Height > 0 ? Bounds.Height / 2 : 220;

    /// <summary>
    /// 根据选中索引 + 拖拽偏移，计算所有节点的圆环位置和缩放
    /// · 选中项旋转到环顶（actualAngle=0，12 点位置），放大 1.4
    /// · 非选中项 actualAngle = (i-sel)*step - dragOffset，均匀缩放 0.88
    /// </summary>
    private void RepositionNodes()
    {
        int n = _iconNodes.Count;
        if (n == 0) return;

        int sel = _vm.SelectedIndex;
        double cx = CenterX;
        double cy = ApexY;
        double half = IconSize / 2;

        for (int i = 0; i < n; i++)
        {
            // 实际角度：选中项 = -dragOffset（拖拽时偏移），无拖拽 = 0（环顶）
            double actualAngle = (i - sel) * AngleStep - _dragAngleOffset;
            double rad = actualAngle * Math.PI / 180.0;

            // 圆环坐标：环顶在上方（y 减小），顺时针环绕
            double x = cx + ArcRadius * Math.Sin(rad) - half;
            double y = cy - ArcRadius * Math.Cos(rad) - half;

            _iconTranslates[i].X = x;
            _iconTranslates[i].Y = y;

            // 圆环均匀缩放：选中 1.4，非选中 0.88
            bool isSel = (i == sel);
            double scale = isSel ? SelectedScale : NormalScale;

            _iconScales[i].ScaleX = scale;
            _iconScales[i].ScaleY = scale;
        }

        ApexChanged?.Invoke();
    }

    /// <summary>定位光晕和选中底座到环顶（选中项所在位置，固定层不随拖拽旋转）</summary>
    private void PositionHaloLayer()
    {
        double cx = CenterX;
        double cy = ApexY;
        double topY = cy - ArcRadius;  // 环顶 = 圆心 Y - 半径（选中项 12 点位置）
        // V50：光晕 56×56（缩到 28 半径），中心对齐环顶
        Canvas.SetLeft(CenterHalo, cx - 28);
        Canvas.SetTop(CenterHalo, topY - 28);
        // V50：选中底座 38×38（缩到 19 半径），中心对齐环顶
        Canvas.SetLeft(SelectedBase, cx - 19);
        Canvas.SetTop(SelectedBase, topY - 19);
    }

    // ═══ 选中状态更新 ═══

    private void OnSelectionChanged(ColorWheelItem? item)
    {
        // 选中变化 → 旋转使新选中项到弧顶（Transition 自动平滑）
        RepositionNodes();
        UpdateVisualState();
    }

    /// <summary>更新视觉状态：选中项高亮 + 非选中淡化 + 底座显示 + 标题更新</summary>
    private void UpdateVisualState()
    {
        var sel = _vm.SelectedIndex;

        for (int i = 0; i < _iconNodes.Count; i++)
        {
            bool isSel = (i == sel);
            // 节点透明度：选中 1.0，非选中 0.55（玻璃质感层级）
            _iconNodes[i].Opacity = isSel ? 1.0 : 0.55;
        }

        for (int i = 0; i < _iconPaths.Count; i++)
        {
            bool isSel = (i == sel);
            // 选中态图标用青色发光，非选中白色
            _iconPaths[i].Stroke = isSel
                ? this.FindResource("AccentBrush") as IBrush ?? new SolidColorBrush(Color.Parse("#00D4FF"))
                : Brushes.White;
            // 选中态加粗描边，增强视觉重量
            _iconPaths[i].StrokeThickness = isSel ? 2.0 : 1.8;
        }

        // 选中底座淡入
        if (SelectedBase != null)
            SelectedBase.Opacity = 1.0;

        // 更新底部标题
        if (sel >= 0 && sel < _vm.Items.Count && SelectedTitleText != null)
            SelectedTitleText.Text = _vm.Items[sel].Title;
    }

    // ═══/// <summary>公开方法（MainWindow 调用）</summary>

    /// <summary>V52.4：通过页面键设置选中项（MainWindow 内部同步用，不触发 PageSelected 事件）</summary>
    public void SelectByKey(string pageKey) => _vm.SetSelectedByKey(pageKey);

    /// <summary>V52.4：设置选中索引（外部拖动/滚轮用，会触发 PageSelected）</summary>
    public void SetSelected(int index)
    {
        // P2-7 修复：点击当前已选中项时也触发 PageSelected 刷新
        // 旧逻辑：index == _vm.SelectedIndex 时直接 return，导致重复点击同一图标不刷新
        if (index != _vm.SelectedIndex)
            _vm.SetSelected(index);
        var item = _vm.SelectedItem;
        if (item != null) PageSelected?.Invoke(item.PageKey);
    }

    /// <summary>获取环顶（选中项位置）在目标坐标系中的坐标（光带连接点）</summary>
    public Point GetApexIn(Visual target)
    {
        return this.TranslatePoint(new Point(CenterX, ApexY - ArcRadius), target) ?? new Point(100, 140);
    }

    // ═══ 动画启停 ═══

    public void Activate()
    {
        if (_animTimer != null) return;
        _animTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)  // 30fps 省 CPU
        };
        _animTimer.Tick += OnAnimTick;
        _animTimer.Start();
    }

    public void Deactivate()
    {
        _animTimer?.Stop();
        _animTimer = null;
    }

    /// <summary>动画 tick：中心光晕呼吸 + 中心徽标呼吸 + 选中项微呼吸</summary>
    private void OnAnimTick(object? sender, EventArgs e)
    {
        _animTime += 0.033;

        // 选中项背后青色光晕呼吸（scale 0.92~1.08）
        if (_haloScale != null)
        {
            double breathe = 1.0 + Math.Sin(_animTime * 1.5) * 0.08;
            _haloScale.ScaleX = breathe;
            _haloScale.ScaleY = breathe;
        }

        // 中心徽标柔和呼吸（Opacity 0.4~0.8）
        if (CenterDot != null)
        {
            double dotOpacity = 0.6 + Math.Sin(_animTime * 1.2) * 0.2;
            CenterDot.Opacity = dotOpacity;
        }

        // 选中项轻微呼吸（在 SelectedScale 基础上 ±0.02）
        // P1-12 修复：使用 lerp 平滑过渡非选中到选中缩放，消除瞬间跳跃
        var sel = _vm.SelectedIndex;
        for (int i = 0; i < _iconScales.Count; i++)
        {
            double target = (i == sel) ? SelectedScale + Math.Sin(_animTime * 2.0) * 0.02 : NormalScale;
            // 平滑插值（每帧接近目标 10%）
            double current = _iconScales[i].ScaleX;
            double next = current + (target - current) * 0.1;
            _iconScales[i].ScaleX = next;
            _iconScales[i].ScaleY = next;
        }
    }

    // ═══ 拖拽交互 ═══

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        _pointerDown = true;
        _isDragging = false;
        // P2-5 修复：每次按下时重置 _pressedKey，避免上次的值影响本次处理
        _pressedKey = null;
        _dragStartPoint = e.GetPosition(this);
        _dragAngleOffset = 0;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_pointerDown) return;

        var pos = e.GetPosition(this);
        double dx = pos.X - _dragStartPoint.X;

        // 超过阈值才进入拖拽（避免点击误判）
        if (!_isDragging && Math.Abs(dx) > DragThreshold)
        {
            _isDragging = true;
            DisableTransitions();  // 拖拽时实时跟随，无动画延迟
        }

        if (_isDragging)
        {
            // 水平位移 → 角度偏移：dx / R 弧度 → 度
            _dragAngleOffset = dx / ArcRadius * (180.0 / Math.PI);
            RepositionNodes();
        }

        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_pointerDown) return;

        _pointerDown = false;
        e.Pointer.Capture(null);

        // P2-5 修复：如果没有命中任何图标（即在空白处松开），立即重置 _pressedKey，
        // 避免点击空白时仍按上次按下的图标处理
        if (!_isDragging && string.IsNullOrEmpty(_pressedKey))
        {
            // 已经在 if (_isDragging) 中会处理；这里确保空白点击不误选
        }

        if (_isDragging)
        {
            // 拖拽结束：吸附到最近图标
            _isDragging = false;
            int n = _vm.Items.Count;
            // 移动图标数：dragOffset > 0（向右拖）→ 选中右边项（索引增加）
            int moved = (int)Math.Round(_dragAngleOffset / AngleStep);
            int newSel = ((_vm.SelectedIndex + moved) % n + n) % n;

            _dragAngleOffset = 0;
            EnableTransitions();  // 启用 Transition，吸附动画

            if (newSel != _vm.SelectedIndex)
                SetSelected(newSel);  // V52.4：触发 PageSelected 事件
            else
                RepositionNodes();  // 未切换也重置位置（带动画回弹）
        }
        else
        {
            // 点击：选中按下的图标
            if (!string.IsNullOrEmpty(_pressedKey))
            {
                // V52.4：点击时通过索引切换，确保触发 PageSelected
                for (int i = 0; i < _vm.Items.Count; i++)
                {
                    if (_vm.Items[i].PageKey == _pressedKey)
                    {
                        SetSelected(i);
                        break;
                    }
                }
            }
            _pressedKey = null;
        }

        e.Handled = true;
    }

    /// <summary>禁用所有节点的 Transition（拖拽时实时跟随）</summary>
    private void DisableTransitions()
    {
        foreach (var t in _iconTranslates) t.Transitions = null;
        foreach (var s in _iconScales) s.Transitions = null;
    }

    /// <summary>启用所有节点的 Transition（松手后吸附动画）</summary>
    private void EnableTransitions()
    {
        foreach (var t in _iconTranslates) t.Transitions = CreateTranslateTransitions();
        foreach (var s in _iconScales) s.Transitions = CreateScaleTransitions();
    }

    // ═══ 滚轮交互 ═══

    private DateTime _lastWheelRotate = DateTime.MinValue;

    /// <summary>
    /// V52.4：供 MainWindow 直接调用的滚轮处理入口。
    /// · 在色轮态下，无论鼠标位于窗口哪个区域，滚轮都统一控制色轮旋转
    /// · 内置 150ms 防抖，避免高分辨率滚轮一次滚动触发多次切换
    /// · 通过索引跳转（SetSelected），确保触发 PageSelected 事件
    /// </summary>
    public void ProcessWheelDelta(double deltaY)
    {
        if ((DateTime.UtcNow - _lastWheelRotate).TotalMilliseconds < 150) return;
        _lastWheelRotate = DateTime.UtcNow;

        int newIndex = _vm.SelectedIndex;
        if (deltaY > 0)
            newIndex = _vm.SelectedIndex - 1;
        else if (deltaY < 0)
            newIndex = _vm.SelectedIndex + 1;

        var count = _vm.Items.Count;
        if (count > 0)
            newIndex = ((newIndex % count) + count) % count;

        SetSelected(newIndex);
    }

    /// <summary>控件自身收到滚轮事件时（鼠标悬停在色轮区域内）同样处理</summary>
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        ProcessWheelDelta(e.Delta.Y);
        e.Handled = true;
    }

    // ═══ 键盘快捷键 ═══

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        int idx = e.Key switch
        {
            Key.D1 => 0, Key.D2 => 1, Key.D3 => 2, Key.D4 => 3,
            Key.D5 => 4, Key.D6 => 5, Key.D7 => 6, Key.D8 => 7,
            Key.D9 => 8, Key.D0 => 9,
            Key.Left => _vm.SelectedIndex - 1,
            Key.Right => _vm.SelectedIndex + 1,
            Key.Up => _vm.SelectedIndex - 1,
            Key.Down => _vm.SelectedIndex + 1,
            _ => -1
        };

        if (idx >= 0 && idx < _vm.Items.Count)
        {
            _vm.SetSelected(idx);
            e.Handled = true;
        }
    }
}
