using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// M8 通知服务（V8 右下角通知中心样式）
/// · 通知窗口使用 Avalonia 官方 ExperimentalAcrylicBorder (Windows 11 亚克力毛玻璃)
/// · 所有通知统一显示在屏幕右下角并垂直堆叠
/// </summary>
public static class NotificationService
{
    /// <summary>显示亚克力通知窗口</summary>
    public static void Show(string title, string message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            // 外层 Border：圆角12 + ClipToBounds 裁切
            var outerBorder = new Border
            {
                CornerRadius = new CornerRadius(12),
                ClipToBounds = true,
                Background = Brushes.Transparent
            };

            // Panel 承载亚克力背景 + 内容
            var panel = new Panel();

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
            AcrylicHelper.ApplyFromSettings(acrylic.Material);
            AcrylicHelper.Changed += () => Dispatcher.UIThread.Post(() =>
                AcrylicHelper.ApplyFromSettings(acrylic.Material));
            panel.Children.Add(acrylic);

            // 内容布局
            var content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 6,
                Children =
                {
                    new TextBlock
                    {
                        Text = title,
                        FontSize = 13,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = Brushes.White
                    },
                    new TextBlock
                    {
                        Text = message,
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
                        TextWrapping = TextWrapping.Wrap
                    }
                }
            };
            panel.Children.Add(content);

            outerBorder.Child = panel;

            // 预分配 RenderTransform，用于右下角滑入动画
            var translateTransform = new TranslateTransform(50, 0);
            outerBorder.RenderTransform = translateTransform;
            outerBorder.Opacity = 0;

            var window = new Window
            {
                Title = title,
                Width = 280,
                Height = 80,
                CanResize = false,
                ShowInTaskbar = false,
                Topmost = true,
                // V8：改为手动定位，由 NotificationPositionHelper 定位到右下角
                WindowStartupLocation = WindowStartupLocation.Manual,
                Background = Brushes.Transparent,
                TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
                // Avalonia 11.1 使用 SystemDecorations（12.0 为 WindowDecorations）
                SystemDecorations = SystemDecorations.None,
                Content = outerBorder
            };

            window.Show();

            // 定位到右下角并参与堆叠
            window.PositionBottomRight();

            // 入场动画：从右侧滑入 + 淡入
            var entranceCts = new CancellationTokenSource();
            _ = AnimateEntranceAsync(outerBorder, translateTransform, entranceCts.Token);

            // 3 秒后自动关闭，带淡出动画
            DispatcherTimer.RunOnce(() =>
            {
                _ = AnimateExitAsync(window, outerBorder, translateTransform);
            }, TimeSpan.FromSeconds(3));
        });
    }

    /// <summary>
    /// 通知入场动画：从右侧滑入并淡入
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
                transform.X = 50 * (1 - eased);
                border.Opacity = eased;
            }, ct);
        }
        catch (OperationCanceledException)
        {
            // 取消时直接设为最终状态
            transform.X = 0;
            border.Opacity = 1;
        }
    }

    /// <summary>
    /// 通知退场动画：淡出并向右滑出
    /// · 时长 200ms，完成后关闭窗口
    /// </summary>
    private static async Task AnimateExitAsync(Window window, Border border, TranslateTransform transform)
    {
        try
        {
            var cts = new CancellationTokenSource();
            await AnimationHelper.AnimateAsync(200, new CubicEaseOut(), t =>
            {
                var eased = new CubicEaseOut().Ease(t);
                transform.X = 30 * eased;
                border.Opacity = 1 - eased;
            }, cts.Token);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[NotificationService] 退场动画异常：{ex.Message}");
        }
        finally
        {
            window.Close();
        }
    }
}
