using System;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// M7 应用商店视图
/// · 展示软件列表
/// · 点击"下载"按钮在默认浏览器打开下载链接，并切换为"已获取"状态 3 秒
/// · 分类 chip 按钮支持单选选中态切换
/// </summary>
public partial class AppStoreView : UserControl
{
    private AppStoreViewModel? _vm;

    public AppStoreView()
    {
        InitializeComponent();
        _vm = new AppStoreViewModel();
        DataContext = _vm;
    }

    /// <summary>
    /// 点击下载按钮：
    /// 1. 用默认浏览器打开下载链接
    /// 2. 按钮文字切换为"✓ 已获取"并禁用，3 秒后恢复原状态
    /// </summary>
    private void OnDownloadClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;

        // 记录原始按钮文字（默认"下载"）
        var original = btn.Content as string ?? "下载";
        // 切换为"已获取"状态并禁用，防止重复点击
        btn.Content = "✓ 已获取";
        btn.IsEnabled = false;
        // Toast 反馈：正在获取应用
        ToastService.Instance.ShowSuccess("正在获取应用...");

        // 3 秒后恢复原文字与可点击状态
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            btn.Content = original;
            btn.IsEnabled = true;
        };
        timer.Start();

        // 用默认浏览器打开下载链接
        if (btn.Tag is string url && !string.IsNullOrWhiteSpace(url))
        {
            try
            {
                // Windows 使用 UseShellExecute 打开默认浏览器
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
        }
    }

    /// <summary>分类 chip 按钮点击：单选切换选中状态（同一时间仅一个 chip 选中）</summary>
    private void OnCategoryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button clicked) return;
        if (clicked.Parent is not Panel parent) return;

        // 取消同级所有 chip 的选中状态
        foreach (var child in parent.Children)
        {
            if (child is Button chip && chip.Classes.Contains("chip"))
            {
                chip.Classes.Remove("selected");
            }
        }
        // 选中当前点击的 chip
        clicked.Classes.Add("selected");
    }
}
