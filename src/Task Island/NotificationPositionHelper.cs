using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// 通知窗口定位与堆叠管理器
/// · 将所有右下角通知统一堆叠，避免多条通知重叠
/// · 支持普通通知与确认弹窗的右下角定位
/// </summary>
public static class NotificationPositionHelper
{
    // 当前存活的通知窗口列表（按加入顺序）
    private static readonly List<Window> _activeNotifications = new();

    // 与屏幕右下角的间距
    private const int MarginRight = 20;
    private const int MarginBottom = 20;

    // 通知之间的垂直间距
    private const int StackGap = 12;

    /// <summary>
    /// 将窗口定位到主屏幕右下角，并参与堆叠
    /// · 调用前窗口应已完成 Show()，否则 Bounds 可能为 0
    /// </summary>
    public static void PositionBottomRight(this Window window)
    {
        if (window == null) return;

        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                var screen = window.Screens?.Primary;
                if (screen == null) return;

                // 使用 WorkingArea 排除任务栏等区域
                var workArea = screen.WorkingArea;

                // 清理已关闭/不可见窗口，避免堆叠偏移累积
            _activeNotifications.RemoveAll(w => w == null || !w.IsVisible);

                // 计算目标窗口自身尺寸（未布局完成时回退设计尺寸）
                double w = window.Bounds.Width > 0 ? window.Bounds.Width : window.Width;
                double h = window.Bounds.Height > 0 ? window.Bounds.Height : window.Height;

                // 基础右下角坐标
                int baseX = workArea.X + workArea.Width - (int)w - MarginRight;
                int baseY = workArea.Y + workArea.Height - (int)h - MarginBottom;

                // 根据已有通知向上偏移
                int offsetY = 0;
                foreach (var n in _activeNotifications)
                {
                    double nh = n.Bounds.Height > 0 ? n.Bounds.Height : n.Height;
                    offsetY += (int)nh + StackGap;
                }

                // 加入当前窗口到堆叠列表
                if (!_activeNotifications.Contains(window))
                {
                    _activeNotifications.Add(window);
                    window.Closed += OnNotificationClosed;
                }

                window.Position = new PixelPoint(baseX, baseY - offsetY);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[NotificationPositionHelper] 定位失败：{ex.Message}");
            }
        }, DispatcherPriority.Render);
    }

    /// <summary>
    /// 窗口关闭时从堆叠列表移除
    /// </summary>
    private static void OnNotificationClosed(object? sender, EventArgs e)
    {
        if (sender is Window window)
        {
            window.Closed -= OnNotificationClosed;
            _activeNotifications.Remove(window);
        }
    }
}
