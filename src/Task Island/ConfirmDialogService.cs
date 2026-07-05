using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// 确认对话框服务（V16 右下角通知中心样式）
/// · 用于高敏感操作（删除、批量移动、C 盘清理等）前的用户确认
/// · 仅用 C# 代码动态构建窗口（不修改任何 .axaml 文件）
/// · 保持与现有玻璃态界面一致的视觉风格
/// · 所有确认弹窗统一显示在屏幕右下角，支持垂直堆叠
/// </summary>
public static class ConfirmDialogService
{
    /// <summary>
    /// 弹出确认对话框，等待用户点击"确认"或"取消"
    /// </summary>
    /// <param name="title">对话框标题</param>
    /// <param name="message">提示信息</param>
    /// <param name="confirmText">确认按钮文字（默认"确认"）</param>
    /// <param name="cancelText">取消按钮文字（默认"取消"）</param>
    /// <returns>true=用户点击确认，false=用户点击取消或关闭窗口</returns>
    public static Task<bool> ShowAsync(string title, string message,
        string confirmText = "确认", string cancelText = "取消")
    {
        // 在 UI 线程上构建并显示对话框
        return Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var tcs = new TaskCompletionSource<bool>();

            // 外层 Border：圆角 16 + 裁切（与小组件圆角一致）
            var outerBorder = new Border
            {
                CornerRadius = new CornerRadius(16),
                ClipToBounds = true,
                Background = Brushes.Transparent
            };

            // Panel 承载亚克力背景 + 内容
            var panel = new Panel();

            // 玻璃态亚克力背景层（与 NotificationService 一致的材质参数）
            var acrylic = new ExperimentalAcrylicBorder
            {
                IsHitTestVisible = false,
            };
            acrylic.Material = new ExperimentalAcrylicMaterial
            {
                BackgroundSource = AcrylicBackgroundSource.Digger,
                TintColor = Color.FromRgb(0x00, 0x00, 0x00),
                TintOpacity = 0.0,
                MaterialOpacity = 0.70
            };
            // 应用用户设置的玻璃态参数，并订阅实时刷新
            AcrylicHelper.ApplyFromSettings(acrylic.Material);
            AcrylicHelper.Changed += () => Dispatcher.UIThread.Post(() =>
                AcrylicHelper.ApplyFromSettings(acrylic.Material));
            panel.Children.Add(acrylic);

            // 顶部标题
            var titleBlock = new TextBlock
            {
                Text = title,
                FontSize = 15,
                FontWeight = FontWeight.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Left
            };

            // 提示信息
            var messageBlock = new TextBlock
            {
                Text = message,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Left
            };

            // 取消按钮（iOS 风格：透明背景 + 圆角 + 悬停高亮）
            var cancelBtn = new Button
            {
                Content = cancelText,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(16, 8),
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0)
            };

            // 确认按钮（危险色高亮）
            var confirmBtn = new Button
            {
                Content = confirmText,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(16, 8),
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0x6B, 0x6B)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0)
            };

            // 按钮行：使用 Grid 两列等分宽度，让两个按钮平分可用空间
            Grid.SetColumn(cancelBtn, 0);
            Grid.SetColumn(confirmBtn, 1);
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,*"),
                Children =
                {
                    cancelBtn,
                    confirmBtn
                }
            };

            // 内容布局
            var content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 12,
                Children =
                {
                    titleBlock,
                    messageBlock,
                    grid
                }
            };
            panel.Children.Add(content);

            outerBorder.Child = panel;

            // 预分配 RenderTransform，用于右下角滑入动画
            var translateTransform = new TranslateTransform(60, 0);
            outerBorder.RenderTransform = translateTransform;
            outerBorder.Opacity = 0;

            // 创建透明顶级窗口
            var window = new Window
            {
                Title = title,
                Width = 360,
                Height = 180,
                CanResize = false,
                ShowInTaskbar = false,
                Topmost = true,
                // V16：改为手动定位，由 NotificationPositionHelper 定位到右下角
                WindowStartupLocation = WindowStartupLocation.Manual,
                Background = Brushes.Transparent,
                TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
                SystemDecorations = SystemDecorations.None,
                Content = outerBorder
            };

            // 按钮事件
            confirmBtn.Click += (_, _) =>
            {
                tcs.TrySetResult(true);
                _ = AnimateCloseAsync(window, outerBorder, translateTransform, () => window.Close());
            };
            cancelBtn.Click += (_, _) =>
            {
                tcs.TrySetResult(false);
                _ = AnimateCloseAsync(window, outerBorder, translateTransform, () => window.Close());
            };
            // 关闭窗口（按 ESC 或点外部）视为取消
            window.Closed += (_, _) => tcs.TrySetResult(false);
            window.KeyDown += (_, e) =>
            {
                if (e.Key == Avalonia.Input.Key.Escape)
                {
                    tcs.TrySetResult(false);
                    _ = AnimateCloseAsync(window, outerBorder, translateTransform, () => window.Close());
                }
                else if (e.Key == Avalonia.Input.Key.Enter)
                {
                    tcs.TrySetResult(true);
                    _ = AnimateCloseAsync(window, outerBorder, translateTransform, () => window.Close());
                }
            };

            window.Show();

            // 定位到右下角并参与堆叠
            window.PositionBottomRight();

            // 入场动画：从右侧滑入 + 淡入
            var entranceCts = new CancellationTokenSource();
            _ = AnimateEntranceAsync(outerBorder, translateTransform, entranceCts.Token);

            // 把窗口激活，确保接收键盘输入
            window.Activate();

            return await tcs.Task;
        });
    }

    /// <summary>
    /// 确认弹窗入场动画：从右侧滑入并淡入
    /// · 时长 250ms，CubicEaseOut 缓动
    /// </summary>
    private static async Task AnimateEntranceAsync(Border border, TranslateTransform transform, CancellationToken ct)
    {
        try
        {
            await AnimationHelper.AnimateAsync(250, new CubicEaseOut(), t =>
            {
                if (ct.IsCancellationRequested) return;
                var eased = new CubicEaseOut().Ease(t);
                transform.X = 60 * (1 - eased);
                border.Opacity = eased;
            }, ct);
        }
        catch (OperationCanceledException)
        {
            transform.X = 0;
            border.Opacity = 1;
        }
    }

    /// <summary>
    /// 确认弹窗关闭动画：淡出并向右滑出
    /// · 时长 200ms，完成后执行关闭回调
    /// </summary>
    private static async Task AnimateCloseAsync(Window window, Border border, TranslateTransform transform, Action closeAction)
    {
        try
        {
            var cts = new CancellationTokenSource();
            await AnimationHelper.AnimateAsync(200, new CubicEaseOut(), t =>
            {
                var eased = new CubicEaseOut().Ease(t);
                transform.X = 40 * eased;
                border.Opacity = 1 - eased;
            }, cts.Token);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ConfirmDialogService] 关闭动画异常：{ex.Message}");
        }
        finally
        {
            closeAction();
        }
    }
}
