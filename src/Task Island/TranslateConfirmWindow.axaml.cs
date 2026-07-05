using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// 英文界面检测确认弹窗
/// · 屏幕右下角定位
/// · 磨砂玻璃材质，与任务岛主视觉一致
/// · 15 秒无操作自动关闭
/// </summary>
public partial class TranslateConfirmWindow : Window
{
    private IntPtr _targetHwnd;
    private Action<IntPtr>? _onTranslate;
    private Action<IntPtr>? _onIgnore;
    private DispatcherTimer? _autoCloseTimer;

    /// <summary>自动关闭时长（秒）</summary>
    private const int AutoCloseSeconds = 15;

    public TranslateConfirmWindow()
    {
        InitializeComponent();
    }

    /// <summary>显示确认弹窗</summary>
    /// <param name="hwnd">检测到的窗口句柄</param>
    /// <param name="title">窗口标题</param>
    /// <param name="sample">文本样本（仅用于日志/调试）</param>
    /// <param name="onTranslate">点击翻译时的回调</param>
    /// <param name="onIgnore">点击忽略时的回调</param>
    public static void Show(
        IntPtr hwnd,
        string title,
        string sample,
        Action<IntPtr>? onTranslate,
        Action<IntPtr>? onIgnore)
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                // V41 修复：readonly 字段（如 _targetHwnd）不能在对象初始化器里赋值，
                // 且整个初始化器会抛 FieldInitException 后卡死 UI 线程。
                // 改为先 new，再逐个赋值。
                var window = new TranslateConfirmWindow
                {
                    Topmost = true,
                    ShowActivated = false,
                    ShowInTaskbar = false
                };
                window._targetHwnd = hwnd;
                window._onTranslate = onTranslate;
                window._onIgnore = onIgnore;

                // 显示窗口标题样本
                window.WindowTitleText.Text = string.IsNullOrWhiteSpace(title)
                    ? "是否翻译当前界面？"
                    : $"{title}";

                Console.WriteLine($"[TranslateConfirm] 显示确认弹窗：{title}，样本长度={sample?.Length ?? 0}");

                window.Show();
                window.PositionToBottomRight();

                // 淡入
                window.RootBorder.Opacity = 1;

                // 自动关闭
                window._autoCloseTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(AutoCloseSeconds)
                };
                window._autoCloseTimer.Tick += (_, _) =>
                {
                    window._autoCloseTimer?.Stop();
                    try { window.Close(); } catch { }
                };
                window._autoCloseTimer.Start();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TranslateConfirm] 显示弹窗失败：{ex.Message}");
            }
        });
    }

    /// <summary>将窗口定位到屏幕右下角</summary>
    private void PositionToBottomRight()
    {
        try
        {
            var screens = Screens;
            var screen = screens?.Primary ?? (screens?.All.Count > 0 ? screens.All[0] : null);
            if (screen == null) return;

            var workArea = screen.WorkingArea;

            // 等待窗口完成布局后使用实际尺寸
            double w = Width > 0 ? Width : 320;
            double h = Height > 0 ? Height : 120;

            int x = workArea.X + workArea.Width - (int)w - 20;
            int y = workArea.Y + workArea.Height - (int)h - 20;

            // 兜底：避免多显示器/DPI 导致位置异常
            if (x < workArea.X) x = workArea.X + 20;
            if (y < workArea.Y) y = workArea.Y + 20;

            Position = new PixelPoint(x, y);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[TranslateConfirm] 定位失败：{ex.Message}");
        }
    }

    /// <summary>点击"翻译"</summary>
    private void OnTranslate(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _autoCloseTimer?.Stop();
        _onTranslate?.Invoke(_targetHwnd);
        Close();
    }

    /// <summary>点击"忽略"</summary>
    private void OnIgnore(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _autoCloseTimer?.Stop();
        _onIgnore?.Invoke(_targetHwnd);
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _autoCloseTimer?.Stop();
        _autoCloseTimer = null;
    }
}
