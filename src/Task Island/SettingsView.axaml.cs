using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;

namespace TaskIsland;

/// <summary>
/// M8 设置中心视图
/// · 展示 4 个设置项
/// · 设置变更通过 ViewModel 双向绑定自动保存
/// </summary>
public partial class SettingsView : UserControl
{
    private SettingsViewModel? _vm;

    public SettingsView()
    {
        InitializeComponent();
        _vm = new SettingsViewModel();
        DataContext = _vm;

        // 根据已保存的强调色，标记对应色板为选中态
        Loaded += UpdateSwatchSelection;
    }

    /// <summary>根据设置中的 AccentColor 标记对应色板选中</summary>
    private void UpdateSwatchSelection(object? sender, EventArgs e)
    {
        var hex = SettingsService.Instance.Settings.AccentColor.ToUpperInvariant();
        if (string.IsNullOrEmpty(hex)) return;

        // 找到色板容器（StackPanel Orientation="Horizontal"）
        var swatchPanel = this.FindControl<StackPanel>("SwatchPanel");
        if (swatchPanel == null) return;

        foreach (var child in swatchPanel.Children)
        {
            if (child is not Button swatch) continue;
            swatch.Classes.Remove("selected");
            // 使用 Tag 中存储的 HEX 进行匹配，兼容渐变背景
            if (swatch.Tag is string swatchHex && swatchHex.Equals(hex, StringComparison.OrdinalIgnoreCase))
                swatch.Classes.Add("selected");
        }
    }

    /// <summary>恢复出厂设置：重置所有设置项并立即应用</summary>
    private void OnResetClick(object? sender, RoutedEventArgs e)
    {
        // 重置 settings.json 为默认配置
        var defaults = SettingsService.Instance.ResetToDefaults();

        // 重新绑定 ViewModel，让设置界面各控件回到默认值
        _vm = new SettingsViewModel();
        DataContext = _vm;

        // 重新应用强调色、深色主题、玻璃态参数
        AccentHelper.Initialize();
        if (Application.Current is not null)
            Application.Current.RequestedThemeVariant = ThemeVariant.Dark;
        AcrylicHelper.RaiseChanged();

        // 第一阶段：删除语音唤醒开关同步（VoiceWakeupService 已移除）
        // VoiceWakeupService.Instance.IsEnabled = defaults.VoiceWakeupEnabled;

        ToastService.Instance.ShowSuccess("已恢复出厂设置");
    }

    /// <summary>退出应用按钮点击</summary>
    private async void OnExitClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new Window
        {
            Title = "确认退出",
            Width = 320,
            Height = 160,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#1A1A1E"), 0.95),
            CanResize = false,
            ShowInTaskbar = false
        };

        var panel = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 16,
            VerticalAlignment = VerticalAlignment.Center
        };

        panel.Children.Add(new TextBlock
        {
            Text = "确定要退出 Task Island 吗？",
            Foreground = Brushes.White,
            FontSize = 14,
            HorizontalAlignment = HorizontalAlignment.Center
        });

        var btnPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 12
        };

        var confirmBtn = new Button { Content = "确定退出", Classes = { "accent-btn" } };
        var cancelBtn = new Button { Content = "取消", Padding = new Thickness(14, 8) };

        btnPanel.Children.Add(confirmBtn);
        btnPanel.Children.Add(cancelBtn);
        panel.Children.Add(btnPanel);
        dialog.Content = panel;

        confirmBtn.Click += (_, _) =>
        {
            dialog.Close();
            Environment.Exit(0);
        };
        cancelBtn.Click += (_, _) => dialog.Close();

        await dialog.ShowDialog(TopLevel.GetTopLevel(this) as Window
            ?? throw new InvalidOperationException("无法获取主窗口"));
    }

    /// <summary>色板按钮点击：单选切换选中状态 + 写入设置 + 应用强调色</summary>
    private void OnSwatchClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not Button clicked)
            {
                Console.WriteLine("[Settings] OnSwatchClick: sender is not Button");
                return;
            }

            Color color;
            if (clicked.Tag is string hexTag && Color.TryParse(hexTag, out var parsedColor))
            {
                color = parsedColor;
                Console.WriteLine($"[Settings] OnSwatchClick: tag color = {hexTag}");
            }
            else if (clicked.Background is ISolidColorBrush brush)
            {
                color = brush.Color;
                Console.WriteLine($"[Settings] OnSwatchClick: brush color = {brush.Color}");
            }
            else
            {
                Console.WriteLine("[Settings] OnSwatchClick: unable to determine color");
                return;
            }

            var swatchPanel = this.FindControl<StackPanel>("SwatchPanel");
            if (swatchPanel != null)
            {
                foreach (var child in swatchPanel.Children)
                {
                    if (child is Button swatch)
                        swatch.Classes.Remove("selected");
                }
            }
            clicked.Classes.Add("selected");

            var hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            Console.WriteLine($"[Settings] OnSwatchClick: color = {hex}");

            if (_vm != null)
            {
                _vm.AccentColor = hex;
                Console.WriteLine("[Settings] AccentColor set in ViewModel");
            }

            AccentHelper.ApplyAccent(color);
            Console.WriteLine("[Settings] AccentHelper.ApplyAccent called");

            ToastService.Instance.ShowSuccess($"强调色已切换为 {hex}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Settings] OnSwatchClick error: {ex.Message}");
        }
    }

    /// <summary>主题切换点击：实时修改应用主题（深色/浅色），无需重启</summary>
    private void OnThemeToggleClick(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch ts && Application.Current is not null)
        {
            // 根据 ToggleSwitch 当前状态切换 RequestedThemeVariant
            Application.Current.RequestedThemeVariant = ts.IsChecked == true
                ? ThemeVariant.Dark
                : ThemeVariant.Light;

            // V16 同步滑块、按钮、卡片等所有依赖强调色的视觉元素
            AccentHelper.RefreshAll();

            // Toast 反馈：主题已切换
            ToastService.Instance.ShowInfo(ts.IsChecked == true ? "已切换到深色主题" : "已切换到浅色主题");
        }
    }

    /// <summary>V36：打开安全中心 - 切换到 security 页面</summary>
    private void OnOpenSecurityCenter(object? sender, RoutedEventArgs e)
    {
        try
        {
            // 通过 MainViewModel.RequestPage 切换到安全中心（满足"不修改主样式"约束）
            MainViewModel.Instance.RequestPage("security");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SettingsView] 打开安全中心失败：{ex.Message}");
        }
    }
}
