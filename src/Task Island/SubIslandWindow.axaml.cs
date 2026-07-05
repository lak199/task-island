using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace TaskIsland;

/// <summary>
/// 附属岛窗口（V51 水平小圆圈版）
/// · 接收文件拖拽 → 在任务岛旁边生成 32×32 正圆形应用图标
/// · 图标横向排列成细长胶囊形，尺寸小巧不遮挡桌面
/// · 图标居中、等比、无裁剪拉伸
/// · 出现动画模拟水平展开的"细胞分裂"效果
/// · 双击打开 / 右键菜单 / 悬停放大 / 中键移除
/// · 无文件时自动隐藏
/// </summary>
public partial class SubIslandWindow : Window
{


    // V51：水平小圆圈尺寸与间距
    private const double CircleSize = 32;
    private const double CircleSpacing = 6;
    private const double WindowPadding = 6;

    // 细胞分裂动画总时长（ms）
    private const double DivisionDurationMs = 600;

    // 当前已添加项的动画状态集合
    private readonly Dictionary<DroppedFile, AnimationState> _animationStates = new();

    /// <summary>P1-8 修复：保存事件订阅引用，便于 OnClosed 时取消订阅</summary>
    private Action? _onItemsChanged;
    private EventHandler<Avalonia.Controls.SizeChangedEventArgs>? _onSizeChanged;

    public SubIslandWindow()
    {
        InitializeComponent();

        // 绑定 ItemsControl 数据源
        IconsHost.ItemsSource = SubIslandService.Instance.Items;

        // 订阅变更 → 刷新可见性、尺寸、圆角，并触发新项的细胞分裂动画
        // P1-8：保存 lambda 引用，便于 OnClosed 时 -= 取消订阅
        _onItemsChanged = () =>
            Dispatcher.UIThread.Post(() =>
            {
                UpdateVisibility();
                ApplyRoundedRegion();
                PlayCellDivisionAnimationForNewItems();
            });
        SubIslandService.Instance.ItemsChanged += _onItemsChanged;

        // 玻璃态参数变化时实时刷新
        SettingsService.Instance.SettingsChanged += OnSettingsChanged;

        // 拖拽接收事件
        RootBorder.AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
        RootBorder.AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        RootBorder.AddHandler(DragDrop.DropEvent, OnDrop);

        // 监听窗口大小变化 → 重新应用圆角裁剪
        // P1-8：保存 SizeChanged 引用，便于取消
        _onSizeChanged = (_, _) => ApplyRoundedRegion();
        SizeChanged += _onSizeChanged;

        // 初始刷新
        UpdateVisibility();
        Dispatcher.UIThread.Post(ApplyRoundedRegion, DispatcherPriority.Background);
    }

    /// <summary>单项动画状态：预分配 Transform 避免每帧 new</summary>
    private class AnimationState
    {
        public bool HasAnimated = false;
        public CancellationTokenSource? Cts;
        public ScaleTransform Scale = new(0, 0);
        public TranslateTransform Translate = new(0, 0);
        public TransformGroup Group = new();
    }

    private void OnSettingsChanged()
    {
        // 附属岛保持完全透明背景，不跟随透明度设置变化
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        SettingsService.Instance.SettingsChanged -= OnSettingsChanged;
        // P1-8 修复：取消 lambda 订阅，避免内存泄漏
        if (_onItemsChanged != null)
            SubIslandService.Instance.ItemsChanged -= _onItemsChanged;
        if (_onSizeChanged != null)
            SizeChanged -= _onSizeChanged;
        foreach (var state in _animationStates.Values)
        {
            state.Cts?.Cancel();
        }
        _animationStates.Clear();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

#if WINDOWS
        // 附属岛背景完全透明，仅显示悬浮图标，不应用 DWM Acrylic 灰色背景
        var hwnd = GetWindowHandle();
        if (hwnd != IntPtr.Zero)
            WindowsAcrylicHelper.MakeFullyTransparent(hwnd);
#endif
    }

    private IntPtr GetWindowHandle()
    {
        try
        {
            var handle = this.TryGetPlatformHandle();
            if (handle != null) return handle.Handle;
        }
        catch { }
        return IntPtr.Zero;
    }

    /// <summary>使用 Win32 SetWindowRgn API 把窗口裁剪为圆角矩形，彻底消除黑色边框</summary>
    private void ApplyRoundedRegion()
    {
        try
        {
            var handle = TryGetPlatformHandle();
            if (handle is null) return;
            var hwnd = handle.Handle;
            if (hwnd == IntPtr.Zero) return;

            // P1-10 修复：高 DPI 下使用 RenderScaling 缩放，避免圆角错位
            var renderScaling = RenderScaling > 0 ? RenderScaling : 1.0;
            int w = Math.Max(1, (int)(Width * renderScaling));
            int h = Math.Max(1, (int)(Height * renderScaling));
            int r = IslandCornerRadius; // 18，与细长胶囊形窗口圆角一致

            // 创建圆角矩形 region
            var hrgn = Win32.CreateRoundRectRgn(0, 0, w + 1, h + 1, r * 2, r * 2);
            if (hrgn != IntPtr.Zero)
            {
                Win32.SetWindowRgn(hwnd, hrgn, true);
            }
        }
        catch { }
    }

    /// <summary>V51：圆角半径匹配新的细长胶囊形窗口</summary>
    private const int IslandCornerRadius = 18;

    /// <summary>更新附属岛位置（带动画过渡）</summary>
    public void UpdatePosition(int x, int y)
    {
        AnimatePosition(x, y);
    }

    /// <summary>V34 新增：立即设置附属岛位置（无动画）</summary>
    public void SetPositionImmediate(int x, int y)
    {
        Position = new PixelPoint(x, y);
    }

    // P1-11 修复：用于取消并发动画的 CancellationTokenSource
    private CancellationTokenSource? _positionAnimCts;

    /// <summary>平滑移动附属岛位置</summary>
    private async void AnimatePosition(int targetX, int targetY)
    {
        // P1-11 修复：取消上一次未完成的动画，避免多个动画互相覆盖导致视觉抖动
        _positionAnimCts?.Cancel();
        _positionAnimCts = new CancellationTokenSource();
        var ct = _positionAnimCts.Token;

        var fromX = Position.X;
        var fromY = Position.Y;

        if (fromX == targetX && fromY == targetY) return;

        try
        {
            await AnimationHelper.AnimateAsync(AnimationHelper.SlideDurationMs, AnimationHelper.SlideEasing, t =>
            {
                if (ct.IsCancellationRequested) return;
                Position = new PixelPoint(
                    (int)AnimationHelper.Lerp(fromX, targetX, t),
                    (int)AnimationHelper.Lerp(fromY, targetY, t));
            }, ct);
        }
        catch (OperationCanceledException) { }
    }

    // ── 可见性与尺寸 ───────────────────────────────

    /// <summary>
    /// V51：根据项数决定显示/隐藏与窗口尺寸
    /// · 水平排列：高 44（固定），宽 = 项数×32 + (项数-1)×6 + 12
    /// </summary>
    private void UpdateVisibility()
    {
        var count = SubIslandService.Instance.Items.Count;
        if (count == 0)
        {
            Hide();
            return;
        }

        // V51.3：宽度 = 图标总宽 + 间距 + 左右内边距 + 每个图标 3px 渲染余量
        // · 严格遵循规格：count×32 + (count-1)×6 + 12 + count×3
        // · 彻底消除 DWM 裁剪/圆角切割导致的显示不全
        double w = count * CircleSize
                   + Math.Max(0, count - 1) * CircleSpacing
                   + WindowPadding * 2
                   + count * 3;
        Width = w;
        Height = CircleSize + WindowPadding * 2; // 44

        if (!IsVisible)
        {
            Show();
        }

        Dispatcher.UIThread.Post(ApplyRoundedRegion, DispatcherPriority.Background);
    }

    // ── 拖拽接收 ───────────────────────────────────

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        RootBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0x00, 0xD4, 0xFF));
        DropOverlay.IsVisible = true;
        e.DragEffects = DragDropEffects.Copy;
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        RootBorder.BorderBrush = Brushes.Transparent;
        DropOverlay.IsVisible = false;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        RootBorder.BorderBrush = Brushes.Transparent;
        DropOverlay.IsVisible = false;

        var files = e.Data.GetFileNames();
        if (files == null) return;

        foreach (var path in files)
        {
            SubIslandService.Instance.AddDropped(path);
        }
        UpdateVisibility();
    }

    // ── 图标交互 ───────────────────────────────────

    /// <summary>图标鼠标按下：右键菜单 / 左键单击固定项启动 / 中键移除</summary>
    private void OnIconPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Grid grid) return;
        if (grid.DataContext is not DroppedFile item) return;

        var point = e.GetCurrentPoint(this);

        // 中键 → 快速移除
        if (point.Properties.IsMiddleButtonPressed)
        {
            SubIslandService.Instance.Remove(item);
            e.Handled = true;
            return;
        }

        // 右键 → 上下文菜单
        if (point.Properties.IsRightButtonPressed)
        {
            ShowContextMenu(item);
            e.Handled = true;
            return;
        }

        // P0 修复：移除左键单击打开逻辑，统一使用双击打开
        // 原代码左键单击固定项即 OpenFile，双击又 OpenFile，导致同一文件被打开两次
        // 现在所有文件（固定/非固定）都通过 OnIconDoubleTapped 双击打开
    }

    /// <summary>双击打开</summary>
    private void OnIconDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Grid grid) return;
        if (grid.DataContext is not DroppedFile item) return;
        OpenFile(item);
    }

    /// <summary>P2-8 修复：缓存 ContextMenu 实例，避免每次右键都创建新的 + 累积 lambda 订阅</summary>
    private ContextMenu? _cachedContextMenu;
    private MenuItem? _cachedPinItem;

    /// <summary>右键上下文菜单</summary>
    private void ShowContextMenu(DroppedFile item)
    {
        // P2-8：复用 ContextMenu 实例，通过 Tag 传递当前 item
        if (_cachedContextMenu == null)
        {
            _cachedContextMenu = new ContextMenu();

            var openItem = new MenuItem { Header = "打开" };
            openItem.Click += OnContextMenuOpen;
            _cachedContextMenu.Items.Add(openItem);

            var pinItem = new MenuItem { Header = "固定" };
            pinItem.Click += OnContextMenuPin;
            _cachedContextMenu.Items.Add(pinItem);
            _cachedPinItem = pinItem;

            var locateItem = new MenuItem { Header = "打开文件所在位置" };
            locateItem.Click += OnContextMenuLocate;
            _cachedContextMenu.Items.Add(locateItem);

            _cachedContextMenu.Items.Add(new Separator());

            var removeItem = new MenuItem { Header = "从附属岛移除" };
            removeItem.Click += OnContextMenuRemove;
            _cachedContextMenu.Items.Add(removeItem);
        }

        // 更新 Pin/Unpin 文本
        if (_cachedPinItem != null)
            _cachedPinItem.Header = item.IsPinned ? "取消固定" : "固定到附属岛";

        // 通过 DataContext 传递当前 item
        _cachedContextMenu.DataContext = item;
        _cachedContextMenu.Open(this);
    }

    private void OnContextMenuOpen(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_cachedContextMenu?.DataContext is DroppedFile item)
            OpenFile(item);
    }

    private void OnContextMenuPin(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_cachedContextMenu?.DataContext is DroppedFile item)
        {
            if (item.IsPinned)
            {
                item.IsPinned = false;
                SubIslandService.Instance.Move(item, SubIslandService.Instance.Items.Count - 1);
            }
            else
            {
                SubIslandService.Instance.Pin(item);
            }
        }
    }

    private void OnContextMenuLocate(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_cachedContextMenu?.DataContext is DroppedFile item)
            OpenFileLocation(item);
    }

    private void OnContextMenuRemove(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_cachedContextMenu?.DataContext is DroppedFile item)
            SubIslandService.Instance.Remove(item);
    }

    // ── 文件操作 ───────────────────────────────────

    /// <summary>用系统默认程序打开文件</summary>
    private void OpenFile(DroppedFile item)
    {
        try
        {
            if (!File.Exists(item.FilePath)) return;
            Process.Start(new ProcessStartInfo
            {
                FileName = item.FilePath,
                UseShellExecute = true,
            });
        }
        catch { }
    }

    /// <summary>在资源管理器中定位文件</summary>
    private void OpenFileLocation(DroppedFile item)
    {
        try
        {
            if (!File.Exists(item.FilePath)) return;
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{item.FilePath}\"",
                UseShellExecute = true,
            });
        }
        catch { }
    }

    // ── 细胞分裂 / 肥皂泡分开出现动画 ───────────────

    /// <summary>
    /// 为新添加的项播放细胞分裂出现动画
    /// · 萌发（0~200ms）：从主岛边缘 scale 0 → 0.6
    /// · 分离（200~600ms）：沿右下方向滑出，scale 0.6 → 1.0
    /// · 稳定（600~800ms）：肥皂泡式 wobble 后静止
    /// </summary>
    private void PlayCellDivisionAnimationForNewItems()
    {
        Dispatcher.UIThread.Post(async () =>
        {
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

            var items = SubIslandService.Instance.Items.ToList();

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];

                if (_animationStates.TryGetValue(item, out var state) && state.HasAnimated)
                    continue;

                var container = IconsHost.ItemContainerGenerator.ContainerFromIndex(i) as Control;
                if (container == null) continue;

                if (state == null)
                {
                    state = new AnimationState();
                    state.Group.Children.Add(state.Translate);
                    state.Group.Children.Add(state.Scale);
                    container.RenderTransform = state.Group;
                    container.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
                    _animationStates[item] = state;
                }

                state.Cts?.Cancel();
                state.Cts = new CancellationTokenSource();
                var ct = state.Cts.Token;

                state.Scale.ScaleX = 0;
                state.Scale.ScaleY = 0;
                state.Translate.X = 0;
                state.Translate.Y = 0;

                _ = AnimateCellDivisionAsync(state, i * 60, ct);
            }

            var removed = _animationStates.Keys.Where(k => !items.Contains(k)).ToList();
            foreach (var r in removed)
            {
                _animationStates[r].Cts?.Cancel();
                _animationStates.Remove(r);
            }
        }, DispatcherPriority.Background);
    }

    /// <summary>单个圆圈的细胞分裂动画</summary>
    private async Task AnimateCellDivisionAsync(AnimationState state, double delayMs, CancellationToken ct)
    {
        try
        {
            if (delayMs > 0)
                await Task.Delay(TimeSpan.FromMilliseconds(delayMs), ct);

            await AnimationHelper.AnimateAsync(DivisionDurationMs, new CubicEaseOut(), t =>
            {
                if (ct.IsCancellationRequested) return;

                double elapsedMs = t * DivisionDurationMs;

                if (elapsedMs <= 200)
                {
                    double p = elapsedMs / 200.0;
                    double s = p * 0.6;
                    state.Scale.ScaleX = s;
                    state.Scale.ScaleY = s;
                    return;
                }

                if (elapsedMs <= 600)
                {
                    double p = (elapsedMs - 200) / 400.0;
                    double eased = new CubicEaseOut().Ease(p);
                    double s = 0.6 + 0.4 * eased;
                    state.Scale.ScaleX = s;
                    state.Scale.ScaleY = s;
                    return;
                }

                double wobbleT = (elapsedMs - 600) / 200.0;
                double wobble = Math.Sin(wobbleT * Math.PI * 2) * 0.04 * (1 - wobbleT);
                state.Scale.ScaleX = 1 + wobble;
                state.Scale.ScaleY = 1 - wobble;
            }, ct);

            state.Scale.ScaleX = 1;
            state.Scale.ScaleY = 1;
            state.HasAnimated = true;
        }
        catch (OperationCanceledException)
        {
            state.Scale.ScaleX = 1;
            state.Scale.ScaleY = 1;
            state.HasAnimated = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SubIsland] 细胞分裂动画异常：{ex.Message}");
            state.Scale.ScaleX = 1;
            state.Scale.ScaleY = 1;
            state.HasAnimated = true;
        }
    }
}

/// <summary>Win32 API 封装，用于把窗口裁剪为不规则形状</summary>
internal static class Win32
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    public static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nLeftTop,
        int nRightRect, int nRightBottom, int nWidthEllipse, int nHeightEllipse);
}
