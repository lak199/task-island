using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// Toast 通知服务
/// 在屏幕右下角显示短暂提示消息
/// 成功：绿色，失败：红色，信息：青色
/// </summary>
public class ToastService
{
    private static ToastService? _instance;
    public static ToastService Instance => _instance ??= new ToastService();

    private Window? _mainWindow;

    public void Initialize(Window mainWindow)
    {
        _mainWindow = mainWindow;
    }

    /// <summary>显示成功提示（绿色）</summary>
    public void ShowSuccess(string message) => Show(message, "#22C55E");

    /// <summary>显示错误提示（红色）</summary>
    public void ShowError(string message) => Show(message, "#FF6B6B");

    /// <summary>显示信息提示（强调色）</summary>
    public void ShowInfo(string message) => Show(message, ToHex(AccentHelper.CurrentAccent));

    private void Show(string message, string color)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            if (_mainWindow == null) return;

            var toast = new Border
            {
                Background = new SolidColorBrush(Color.Parse(color), 0.9),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16, 10),
                MaxWidth = 300,
                BoxShadow = new BoxShadows(new BoxShadow { OffsetX = 0, OffsetY = 4, Blur = 12, Color = Color.FromArgb(0x66, 0x00, 0x00, 0x00) }),
                Child = new TextBlock
                {
                    Text = message,
                    Foreground = Brushes.White,
                    FontSize = 13,
                    TextWrapping = TextWrapping.Wrap
                }
            };

            // 使用 OverlayLayer 显示
            var overlay = OverlayLayer.GetOverlayLayer(_mainWindow);
            if (overlay == null) return;

            // 定位到右下角
            toast.HorizontalAlignment = HorizontalAlignment.Right;
            toast.VerticalAlignment = VerticalAlignment.Bottom;
            toast.Margin = new Thickness(0, 0, 16, 16);
            toast.Opacity = 0;

            overlay.Children.Add(toast);

            // 淡入动画
            await Task.Delay(50);
            toast.Opacity = 1;

            // 等待 2.5 秒
            await Task.Delay(2500);

            // 淡出
            toast.Opacity = 0;
            await Task.Delay(300);

            overlay.Children.Remove(toast);
        });
    }

    private static string ToHex(Color c) =>
        $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
