using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using TaskIslandInstaller.Models;

namespace TaskIslandInstaller;

/// <summary>
/// 初始设置页：配置 Task Island 首次运行选项
/// </summary>
public partial class SettingsPage : InstallerPageBase
{
    public override string Title => "初始设置";
    public override string Subtitle => "配置 Task Island 首次运行选项";
    public override bool CanGoBack => true;
    public override bool CanGoNext { get; set; } = true;
    public override string NextButtonText { get; set; } = "下一步";

    private string _selectedAccentColor = "#00D4FF";

    public SettingsPage()
    {
        InitializeComponent();
        InitializeDefaults();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>初始化默认值并同步到 UI</summary>
    private void InitializeDefaults()
    {
        if (InstallContext == null) return;

        var settings = InstallContext.InitialSettings;

        // 外观
        var darkModeSwitch = this.FindControl<ToggleSwitch>("DarkModeSwitch");
        if (darkModeSwitch != null) darkModeSwitch.IsChecked = settings.IsDarkMode;

        var opacitySlider = this.FindControl<Slider>("OpacitySlider");
        if (opacitySlider != null) opacitySlider.Value = settings.AcrylicOpacity;

        var opacityText = this.FindControl<TextBlock>("OpacityValueText");
        if (opacityText != null) opacityText.Text = settings.AcrylicOpacity.ToString("F1");

        _selectedAccentColor = settings.AccentColor;
        UpdateSelectedColorSwatch();

        // 系统
        var autoStartSwitch = this.FindControl<ToggleSwitch>("AutoStartSwitch");
        if (autoStartSwitch != null) autoStartSwitch.IsChecked = settings.AutoStart;

        var notificationSwitch = this.FindControl<ToggleSwitch>("NotificationSwitch");
        if (notificationSwitch != null) notificationSwitch.IsChecked = settings.NotificationEnabled;

        // 第一阶段：语音唤醒已删除，VoiceWakeupSwitch 已从 XAML 移除
        // V52 P0：AI 功能已删除，AiModelCombo 已从 XAML 移除

        // 安全与优化
        var adBlockerSwitch = this.FindControl<ToggleSwitch>("AdBlockerSwitch");
        if (adBlockerSwitch != null) adBlockerSwitch.IsChecked = settings.AdBlockerEnabled;

        var diskCleanupSwitch = this.FindControl<ToggleSwitch>("DiskCleanupSwitch");
        if (diskCleanupSwitch != null) diskCleanupSwitch.IsChecked = settings.DiskCleanupEnabled;

        // 用代码控制磁盘清理详情的可见性（避免 bool? 不能直接绑 IsVisible）
        var detailPanel = this.FindControl<StackPanel>("DiskCleanupDetailPanel");
        if (detailPanel != null)
            detailPanel.IsVisible = settings.DiskCleanupEnabled;

        var driveLetterCombo = this.FindControl<ComboBox>("DriveLetterCombo");
        if (driveLetterCombo != null)
        {
            driveLetterCombo.Items.Clear();
            for (char c = 'C'; c <= 'Z'; c++)
                driveLetterCombo.Items.Add(c.ToString());

            var selected = settings.DiskCleanupDriveLetter?.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(selected) || selected.Length != 1 || selected[0] < 'C' || selected[0] > 'Z')
                selected = "C";
            driveLetterCombo.SelectedItem = selected;
        }

        var diskThresholdSlider = this.FindControl<Slider>("DiskThresholdSlider");
        if (diskThresholdSlider != null) diskThresholdSlider.Value = settings.DiskCleanupThresholdGb;

        var diskThresholdText = this.FindControl<TextBlock>("DiskThresholdText");
        if (diskThresholdText != null) diskThresholdText.Text = $"{settings.DiskCleanupThresholdGb:F1} GB";
    }

    private void UpdateSelectedColorSwatch()
    {
        var swatchesPanel = this.FindControl<StackPanel>("ColorSwatches");
        if (swatchesPanel == null) return;

        foreach (var child in swatchesPanel.Children)
        {
            if (child is Border border)
            {
                var tag = border.Tag?.ToString();
                if (tag != null && tag.Equals(_selectedAccentColor, StringComparison.OrdinalIgnoreCase))
                {
                    border.BorderBrush = new SolidColorBrush(Colors.Black);
                    border.BorderThickness = new Thickness(2);
                }
                else
                {
                    border.BorderBrush = Brushes.Transparent;
                    border.BorderThickness = new Thickness(0);
                }
            }
        }
    }

    private void OnDarkModeChanged(object? sender, RoutedEventArgs e)
    {
        if (InstallContext == null) return;
        var sw = this.FindControl<ToggleSwitch>("DarkModeSwitch");
        if (sw == null) return;

        var isDark = sw.IsChecked == true;
        InstallContext.InitialSettings.IsDarkMode = isDark;

        // 实时切换安装器主题色（深色 ↔ 浅色）
        ApplyThemeMode(isDark);
    }

    /// <summary>实时切换安装器配色（深色/浅色）</summary>
    private static void ApplyThemeMode(bool isDark)
    {
        var app = Application.Current;
        if (app == null) return;

        // 深色配色
        if (isDark)
        {
            app.Resources["BackgroundColor"] = Color.FromRgb(0x00, 0x00, 0x00);
            app.Resources["CardBackgroundColor"] = Color.FromRgb(0x1C, 0x1C, 0x1E);
            app.Resources["InputBackgroundColor"] = Color.FromRgb(0x0A, 0x0A, 0x0F);
            app.Resources["ForegroundColor"] = Color.FromRgb(0xFF, 0xFF, 0xFF);
            app.Resources["SecondaryForegroundColor"] = Color.FromRgb(0x8E, 0x8E, 0x93);
            app.Resources["BodyColor"] = Color.FromRgb(0xCC, 0xCC, 0xCC);
            app.Resources["CaptionColor"] = Color.FromRgb(0x99, 0x99, 0x99);

            if (app.Resources["BackgroundBrush"] is SolidColorBrush bg) bg.Color = Color.FromRgb(0x00, 0x00, 0x00);
            if (app.Resources["CardBackgroundBrush"] is SolidColorBrush cb) cb.Color = Color.FromRgb(0x1C, 0x1C, 0x1E);
            if (app.Resources["InputBackgroundBrush"] is SolidColorBrush ib) ib.Color = Color.FromRgb(0x0A, 0x0A, 0x0F);
            if (app.Resources["ForegroundBrush"] is SolidColorBrush fg) fg.Color = Color.FromRgb(0xFF, 0xFF, 0xFF);
            if (app.Resources["SecondaryForegroundBrush"] is SolidColorBrush sf) sf.Color = Color.FromRgb(0x8E, 0x8E, 0x93);
            if (app.Resources["BodyBrush"] is SolidColorBrush bb) bb.Color = Color.FromRgb(0xCC, 0xCC, 0xCC);
            if (app.Resources["CaptionBrush"] is SolidColorBrush cb2) cb2.Color = Color.FromRgb(0x99, 0x99, 0x99);
            if (app.Resources["HoverBrush"] is SolidColorBrush hb) hb.Color = Color.FromRgb(0x2C, 0x2C, 0x2E);
        }
        // 浅色配色
        else
        {
            app.Resources["BackgroundColor"] = Color.FromRgb(0xF2, 0xF2, 0xF7);
            app.Resources["CardBackgroundColor"] = Color.FromRgb(0xFF, 0xFF, 0xFF);
            app.Resources["InputBackgroundColor"] = Color.FromRgb(0xE5, 0xE5, 0xEA);
            app.Resources["ForegroundColor"] = Color.FromRgb(0x00, 0x00, 0x00);
            app.Resources["SecondaryForegroundColor"] = Color.FromRgb(0x3C, 0x3C, 0x43);
            app.Resources["BodyColor"] = Color.FromRgb(0x33, 0x33, 0x33);
            app.Resources["CaptionColor"] = Color.FromRgb(0x66, 0x66, 0x66);

            if (app.Resources["BackgroundBrush"] is SolidColorBrush bg) bg.Color = Color.FromRgb(0xF2, 0xF2, 0xF7);
            if (app.Resources["CardBackgroundBrush"] is SolidColorBrush cb) cb.Color = Color.FromRgb(0xFF, 0xFF, 0xFF);
            if (app.Resources["InputBackgroundBrush"] is SolidColorBrush ib) ib.Color = Color.FromRgb(0xE5, 0xE5, 0xEA);
            if (app.Resources["ForegroundBrush"] is SolidColorBrush fg) fg.Color = Color.FromRgb(0x00, 0x00, 0x00);
            if (app.Resources["SecondaryForegroundBrush"] is SolidColorBrush sf) sf.Color = Color.FromRgb(0x3C, 0x3C, 0x43);
            if (app.Resources["BodyBrush"] is SolidColorBrush bb) bb.Color = Color.FromRgb(0x33, 0x33, 0x33);
            if (app.Resources["CaptionBrush"] is SolidColorBrush cb2) cb2.Color = Color.FromRgb(0x66, 0x66, 0x66);
            if (app.Resources["HoverBrush"] is SolidColorBrush hb) hb.Color = Color.FromRgb(0xE5, 0xE5, 0xEA);
        }
    }

    private void OnOpacityChanged(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (InstallContext == null) return;
        var slider = this.FindControl<Slider>("OpacitySlider");
        var text = this.FindControl<TextBlock>("OpacityValueText");
        var preview = this.FindControl<Border>("OpacityPreview");
        if (slider != null)
        {
            var opacity = Math.Round(slider.Value, 2);
            if (text != null) text.Text = opacity.ToString("F1");

            // 实时联动安装器玻璃态（拖动过程中不写 InitialSettings，只刷新 UI）
            InstallerGlassController.Apply(opacity);

            // 实时预览方块 alpha 同步
            if (preview != null)
            {
                var normalized = Math.Clamp((opacity - 0.3) / 0.6, 0, 1);
                var eased = 1 - Math.Pow(1 - normalized, 2);
                byte alpha = (byte)Math.Clamp(eased * 102 + 8, 8, 110);
                preview.Background = new SolidColorBrush(Color.FromArgb(alpha, 0xF5, 0xF5, 0xF5));
            }

            // 停止拖动 300ms 后再写回 InitialSettings（与主应用逻辑一致）
            _opacityDebounce?.Dispose();
            _opacityDebounce = new System.Threading.Timer(_ =>
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    InstallContext.InitialSettings.AcrylicOpacity = Math.Round(slider.Value, 1);
                });
            }, null, 300, System.Threading.Timeout.Infinite);
        }
    }

    private System.Threading.Timer? _opacityDebounce;

    private void OnColorSwatchClick(object? sender, PointerPressedEventArgs e)
    {
        if (InstallContext == null || sender is not Border border) return;
        var color = border.Tag?.ToString();
        if (string.IsNullOrEmpty(color)) return;

        _selectedAccentColor = color;
        InstallContext.InitialSettings.AccentColor = color;
        UpdateSelectedColorSwatch();

        // 实时更新安装器强调色（所有引用 AccentBrush 的控件立即变化）
        ApplyAccentColor(color);
    }

    /// <summary>实时更新应用强调色资源</summary>
    private static void ApplyAccentColor(string hex)
    {
        var app = Application.Current;
        if (app == null) return;
        try
        {
            var color = Color.Parse(hex);
            // 主强调色画刷
            if (app.Resources["AccentBrush"] is SolidColorBrush accent)
                accent.Color = color;
            // 半透明强调色画刷
            var alpha20 = Color.FromArgb(0x20, color.R, color.G, color.B);
            var alpha28 = Color.FromArgb(0x28, color.R, color.G, color.B);
            var alpha40 = Color.FromArgb(0x40, color.R, color.G, color.B);
            var alpha66 = Color.FromArgb(0x66, color.R, color.G, color.B);
            if (app.Resources["AccentBrushAlpha20"] is SolidColorBrush b20) b20.Color = alpha20;
            if (app.Resources["AccentBrushAlpha28"] is SolidColorBrush b28) b28.Color = alpha28;
            if (app.Resources["AccentBrushAlpha40"] is SolidColorBrush b40) b40.Color = alpha40;
            if (app.Resources["AccentBrushAlpha66"] is SolidColorBrush b66) b66.Color = alpha66;
        }
        catch { }
    }

    private void OnAutoStartChanged(object? sender, RoutedEventArgs e)
    {
        if (InstallContext == null) return;
        var sw = this.FindControl<ToggleSwitch>("AutoStartSwitch");
        if (sw != null) InstallContext.InitialSettings.AutoStart = sw.IsChecked == true;
    }

    private void OnNotificationChanged(object? sender, RoutedEventArgs e)
    {
        if (InstallContext == null) return;
        var sw = this.FindControl<ToggleSwitch>("NotificationSwitch");
        if (sw != null) InstallContext.InitialSettings.NotificationEnabled = sw.IsChecked == true;
    }

    // 第一阶段：OnVoiceWakeupChanged 已移除（语音唤醒功能已删除）
    // private void OnVoiceWakeupChanged(object? sender, RoutedEventArgs e) { ... }

    // V52 P0：AI 功能已删除，OnAiModelChanged 已无 XAML 引用，方法体移到下方保留为 no-op

    private void OnAiModelChanged(object? sender, SelectionChangedEventArgs e)
    {
        // V52 P0：AI 功能已删除，此方法保留为空避免破坏 XAML 引用（实际上已无控件触发）
    }

    private void OnAdBlockerChanged(object? sender, RoutedEventArgs e)
    {
        if (InstallContext == null) return;
        var sw = this.FindControl<ToggleSwitch>("AdBlockerSwitch");
        if (sw != null) InstallContext.InitialSettings.AdBlockerEnabled = sw.IsChecked == true;
    }

    private void OnDiskCleanupChanged(object? sender, RoutedEventArgs e)
    {
        if (InstallContext == null) return;
        var sw = this.FindControl<ToggleSwitch>("DiskCleanupSwitch");
        if (sw == null) return;
        var isEnabled = sw.IsChecked == true;
        InstallContext.InitialSettings.DiskCleanupEnabled = isEnabled;

        // 同步显示/隐藏磁盘清理详情面板
        var detailPanel = this.FindControl<StackPanel>("DiskCleanupDetailPanel");
        if (detailPanel != null)
            detailPanel.IsVisible = isEnabled;
    }

    private void OnDiskThresholdChanged(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (InstallContext == null) return;
        var slider = this.FindControl<Slider>("DiskThresholdSlider");
        var text = this.FindControl<TextBlock>("DiskThresholdText");
        if (slider != null)
        {
            InstallContext.InitialSettings.DiskCleanupThresholdGb = Math.Round(slider.Value, 1);
            if (text != null) text.Text = $"{InstallContext.InitialSettings.DiskCleanupThresholdGb:F1} GB";
        }
    }

    private void OnDriveLetterChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (InstallContext == null) return;
        var combo = this.FindControl<ComboBox>("DriveLetterCombo");
        if (combo?.SelectedItem is string letter)
            InstallContext.InitialSettings.DiskCleanupDriveLetter = letter;
    }
}
