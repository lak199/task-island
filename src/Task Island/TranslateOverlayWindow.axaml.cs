using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// Aura 翻译面板（V18 紧凑版）
/// · 参考沉浸式翻译 / Chrome 网页翻译：顶部浮动、双语对照、高度自适应
/// · 不再固定 800×500 大白板，内容少时自动收缩
/// · 最小化为顶部胶囊，显示"已翻译 X 处"
/// </summary>
public partial class TranslateOverlayWindow : Window
{
    private bool _isDragging;
    private Point _dragStartPoint;
    private PixelPoint _windowStartPoint;
    private bool _isMinimized;
    private double _expandedHeight = 180;
    private const double HeaderHeight = 40;
    private const double BottomBarHeight = 2;
    private const double MinContentHeight = 60;
    private const double MaxPanelHeight = 520;
    private List<TranslationItem> _items = new();
    private TranslationResult? _lastResult;

    public TranslateOverlayWindow()
    {
        InitializeComponent();

        // 应用任务岛统一的玻璃态材质（跟随透明度滑块实时联动）
        AcrylicHelper.ApplyFromSettings(RootAcrylic.Material);
        AcrylicHelper.Changed += OnAcrylicChanged;

        // 窗口关闭时取消订阅与动画，避免内存泄漏
        Closed += (_, _) =>
        {
            AcrylicHelper.Changed -= OnAcrylicChanged;
            _spinnerCts?.Cancel();
            _shimmerCts?.Cancel();
        };
    }

    /// <summary>玻璃态参数变化时刷新材质</summary>
    private void OnAcrylicChanged()
    {
        AcrylicHelper.ApplyFromSettings(RootAcrylic.Material);
    }

    public TranslateOverlayWindow(List<TranslationItem> items) : this()
    {
        _items = items;
        TranslationList.ItemsSource = items;
        PositionAtTopCenter();
        StartRippleAnimation();
        UpdateCountBadge();
        Dispatcher.UIThread.Post(() => AdjustHeightToContent(false), DispatcherPriority.Background);
    }

    /// <summary>
    /// V42 新增：显示"原文 + 译文"双语对照窗口（剪贴板翻译场景使用）
    /// </summary>
    public static void Show(string source, string target)
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                var items = new List<TranslationItem>
                {
                    new TranslationItem
                    {
                        English = source,
                        Chinese = target,
                        IsTranslated = !string.IsNullOrWhiteSpace(target) && !target.StartsWith("["),
                    }
                };
                var window = new TranslateOverlayWindow(items);
                window.Show();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TranslateOverlay] Show 失败：{ex.Message}");
            }
        });
    }

    /// <summary>
    /// 根据翻译结果显示面板或空状态
    /// · 成功：显示双语对照列表
    /// · 空/失败：显示紧凑提示卡片
    /// </summary>
    public void ShowResult(TranslationResult result)
    {
        _lastResult = result;
        HideLoading();

        if (result.Status == TranslationStatus.Success && result.Items.Count > 0)
        {
            _items = result.Items;
            TranslationList.ItemsSource = _items;
            ContentScroller.IsVisible = true;
            EmptyPanel.IsVisible = false;
            MinimizeBtn.IsVisible = true;
            UpdateCountBadge();
            Dispatcher.UIThread.Post(() => AdjustHeightToContent(false), DispatcherPriority.Background);
            return;
        }

        // 空结果或错误：显示紧凑提示
        ContentScroller.IsVisible = false;
        EmptyPanel.IsVisible = true;
        MinimizeBtn.IsVisible = true;
        CountBadge.IsVisible = false;

        EmptyTitle.Text = result.Status switch
        {
            TranslationStatus.NoText => "未识别到可翻译文本",
            TranslationStatus.NetworkError => "网络连接失败",
            TranslationStatus.ApiError => "翻译服务暂时不可用",
            TranslationStatus.Cancelled => "翻译已取消",
            _ => "翻译结果为空"
        };

        EmptySubtitle.Text = result.Status switch
        {
            TranslationStatus.NoText => "请确保当前窗口包含英文内容，或尝试调整识别区域。",
            TranslationStatus.NetworkError => "请检查网络连接、代理或防火墙设置后重试。",
            TranslationStatus.ApiError => result.ErrorMessage ?? "翻译接口返回异常，请稍后重试。",
            TranslationStatus.Cancelled => "已取消本次翻译。",
            _ => result.ErrorMessage ?? "未能获取翻译结果。"
        };

        RetryBtn.IsVisible = result.Status != TranslationStatus.Success;
        Dispatcher.UIThread.Post(() => AdjustHeightToContent(false), DispatcherPriority.Background);
    }

    /// <summary>
    /// 显示翻译加载态
    /// · 高度保持紧凑，只展示顶部标题 + 中央加载区
    /// </summary>
    public void ShowLoading(int estimatedCount)
    {
        PositionAtTopCenter();

        ContentScroller.IsVisible = false;
        EmptyPanel.IsVisible = false;
        LoadingPanel.IsVisible = true;
        MinimizeBtn.IsVisible = false;
        CountBadge.IsVisible = false;

        LoadingText.Text = estimatedCount > 0 ? $"正在翻译 {estimatedCount} 条内容..." : "正在翻译...";

        // 加载态固定一个紧凑高度，避免大白板
        _expandedHeight = 180;
        Height = _expandedHeight;

        StartSpinnerAnimation();
        StartShimmerAnimation();
    }

    private void HideLoading()
    {
        LoadingPanel.IsVisible = false;
        _spinnerCts?.Cancel();
        _shimmerCts?.Cancel();
    }

    private CancellationTokenSource? _spinnerCts;

    /// <summary>
    /// 启动加载旋转动画
    /// · 仅通过 RotateTransform 修改角度，避免触发布局重算
    /// </summary>
    private void StartSpinnerAnimation()
    {
        _spinnerCts?.Cancel();
        _spinnerCts = new CancellationTokenSource();

        var rotateTransform = new RotateTransform(0);
        LoadingSpinner.RenderTransform = rotateTransform;
        LoadingSpinner.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);

        _ = AnimationHelper.AnimateAsync(1500, new LinearEasing(), t =>
        {
            if (_spinnerCts.IsCancellationRequested) return;
            rotateTransform.Angle = t * 360;
        }, _spinnerCts.Token);
    }

    private CancellationTokenSource? _shimmerCts;

    /// <summary>
    /// 启动 Shimmer 位移动画
    /// </summary>
    private void StartShimmerAnimation()
    {
        _shimmerCts?.Cancel();
        _shimmerCts = new CancellationTokenSource();

        var bars = new[] { ShimmerBar1, ShimmerBar2, ShimmerBar3 };
        var transforms = new TranslateTransform[3];
        for (int i = 0; i < bars.Length; i++)
        {
            transforms[i] = new TranslateTransform(-180, 0);
            bars[i].RenderTransform = transforms[i];
        }

        _ = AnimationHelper.AnimateAsync(1200, new CubicEaseOut(), t =>
        {
            if (_shimmerCts.IsCancellationRequested) return;
            for (int i = 0; i < bars.Length; i++)
            {
                var offset = ((t * 360 + i * 40) % 360) / 360.0;
                transforms[i].X = -180 + offset * 360;
            }
        }, _shimmerCts.Token);
    }

    /// <summary>定位到屏幕顶部中央，宽度为屏幕 85%</summary>
    private void PositionAtTopCenter()
    {
        var screen = Screens.Primary;
        if (screen == null) return;

        double width = screen.Bounds.Width * 0.85;
        Width = Math.Min(width, 900);

        int x = screen.Bounds.X + (int)((screen.Bounds.Width - Width) / 2);
        int y = screen.Bounds.Y + 40;
        Position = new PixelPoint(x, y);
    }

    /// <summary>
    /// 根据内容自适应高度
    /// · 先让 ItemsControl 完成布局，再测量 ScrollViewer 的 Extent
    /// · 最小 120，最大 520
    /// </summary>
    private void AdjustHeightToContent(bool animate)
    {
        if (_isMinimized) return;

        UpdateLayout();
        ContentScroller.UpdateLayout();

        double contentHeight = 0;
        if (ContentScroller.IsVisible && _items.Count > 0)
        {
            contentHeight = ContentScroller.Extent.Height;
        }
        else if (EmptyPanel.IsVisible)
        {
            EmptyPanel.UpdateLayout();
            contentHeight = EmptyPanel.Bounds.Height;
        }

        double targetHeight = HeaderHeight + contentHeight + BottomBarHeight;
        targetHeight = Math.Max(MinHeight, Math.Min(targetHeight, MaxPanelHeight));

        _expandedHeight = targetHeight;

        if (animate && Math.Abs(Height - targetHeight) > 1)
        {
            _ = AnimateHeightAsync(targetHeight);
        }
        else
        {
            Height = targetHeight;
        }
    }

    private async Task AnimateHeightAsync(double targetHeight)
    {
        double startHeight = Height;
        await AnimationHelper.AnimateAsync(250, new CubicEaseOut(), t =>
        {
            Height = startHeight + (targetHeight - startHeight) * t;
        });
    }

    /// <summary>更新标题栏"已翻译 X 处"角标</summary>
    private void UpdateCountBadge()
    {
        if (_items.Count > 0)
        {
            CountBadge.Text = $"· 已翻译 {_items.Count} 处";
            CountBadge.IsVisible = true;
        }
        else
        {
            CountBadge.IsVisible = false;
        }
    }

    // ── 拖拽移动 ───────────────────────────────────

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsLeftButtonPressed)
        {
            _isDragging = true;
            _dragStartPoint = point.Position;
            _windowStartPoint = Position;
            Cursor = new Cursor(StandardCursorType.Arrow);
        }
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDragging) return;

        var point = e.GetCurrentPoint(this);
        var deltaX = point.Position.X - _dragStartPoint.X;
        var deltaY = point.Position.Y - _dragStartPoint.Y;

        Position = new PixelPoint(
            _windowStartPoint.X + (int)deltaX,
            _windowStartPoint.Y + (int)deltaY
        );
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _isDragging = false;
        Cursor = new Cursor(StandardCursorType.Arrow);
    }

    private void OnHeaderPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsLeftButtonPressed && !_isDragging)
        {
            _isDragging = true;
            _dragStartPoint = point.Position;
            _windowStartPoint = Position;
            Cursor = new Cursor(StandardCursorType.Arrow);
        }
    }

    // ── 最小化 / 关闭 ──────────────────────────────

    private void OnMinimize(object? sender, RoutedEventArgs e)
    {
        _isMinimized = !_isMinimized;

        if (_isMinimized)
        {
            _expandedHeight = Height;

            // 隐藏内容，仅保留标题栏
            ContentScroller.IsVisible = false;
            EmptyPanel.IsVisible = false;
            LoadingPanel.IsVisible = false;

            // 收缩为胶囊高度
            _ = AnimateHeightAsync(HeaderHeight);
            MinimizeBtn.Content = "☰";
        }
        else
        {
            ContentScroller.IsVisible = _items.Count > 0;
            EmptyPanel.IsVisible = !_items.Any() && _lastResult != null;
            _ = AnimateHeightAsync(_expandedHeight);
            MinimizeBtn.Content = "─";
        }
    }

    private void OnClose(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    /// <summary>重试按钮：重新触发整页翻译</summary>
    private void OnRetry(object? sender, RoutedEventArgs e)
    {
        _ = EnglishUiDetector.Instance.AutoTranslateAsync();
    }

    // ── 底部波纹进度条 ─────────────────────────────

    private async void StartRippleAnimation()
    {
        var border = RippleBorder;
        if (border == null) return;

        var screen = Screens.Primary;
        if (screen == null) return;

        double width = Width;
        double totalDistance = width + 400;
        double duration = totalDistance / 60;

        var accentColor = AccentHelper.CurrentAccent;
        var midColor = AnimationHelper.LerpColor(accentColor, Colors.White, 0.35);

        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new GradientStop(accentColor, 0),
                new GradientStop(midColor, 0.5),
                new GradientStop(accentColor, 1)
            }
        };

        border.Background = brush;

        while (IsVisible)
        {
            border.RenderTransform = new TranslateTransform(-200, 0);

            await AnimationHelper.AnimateAsync(duration * 1000, AnimationHelper.PopEasing, t =>
            {
                if (border.RenderTransform is TranslateTransform tt)
                {
                    tt.X = -200 + totalDistance * t;
                }
            });

            await Task.Delay(200);
        }
    }
}
