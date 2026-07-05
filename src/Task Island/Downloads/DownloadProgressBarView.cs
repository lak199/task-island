using System;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace TaskIsland;

/// <summary>
/// 下载进度条视图（紧凑态嵌入控件）
/// · 固定 260×40 尺寸（与 MusicBar 同尺寸）
/// · 单下载时显示完整进度；多下载时由 UI 改为显示"列表入口"图标
/// · 完成态：进度条/百分比区替换为"打开" + "位置"两个按钮
///
/// · 不在 XAML 中定义（用户硬约束），全部用 C# 代码构建
/// · 嵌入到 MainWindow.axaml.cs 的 CompactMode 中
/// </summary>
public class DownloadProgressBarView : Grid
{
    // ═══ 控件引用 ═══

    private readonly Image _appIcon;
    private readonly TextBlock _fileName;
    private readonly ProgressBar _progressBar;
    private readonly TextBlock _percentText;
    private readonly StackPanel _completeButtons;
    private readonly Button _openButton;
    private readonly Button _openFolderButton;
    private DownloadItem? _currentItem;

    // ═══ 视觉常量 ═══

    private static readonly IBrush AccentBrush = new SolidColorBrush(Color.FromRgb(0x00, 0xD4, 0xFF));
    private static readonly IBrush SecondaryTextBrush = new SolidColorBrush(Color.FromRgb(0xAA, 0xAA, 0xAA));
    private static readonly IBrush MainTextBrush = Brushes.White;

    public DownloadProgressBarView()
    {
        // 整体 260×40 网格：3 列 × 3 行
        Width = 260;
        Height = 40;
        Margin = new Thickness(0);
        IsVisible = false;

        ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto");
        RowDefinitions = new RowDefinitions("Auto,*,Auto");

        // ── 第 0 列：应用图标（跨 3 行） ──
        _appIcon = new Image
        {
            Width = 22,
            Height = 22,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(6, 0, 4, 0)
        };
        Grid.SetColumn(_appIcon, 0);
        Grid.SetRow(_appIcon, 0);
        Grid.SetRowSpan(_appIcon, 3);
        Children.Add(_appIcon);

        // ── 第 1 行：文件名（跨 2 列） ──
        _fileName = new TextBlock
        {
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = MainTextBrush,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(4, 4, 4, 0)
        };
        Grid.SetRow(_fileName, 0);
        Grid.SetColumn(_fileName, 1);
        Grid.SetColumnSpan(_fileName, 2);
        Children.Add(_fileName);

        // ── 第 2 行：进度条（跨 1 列） ──
        _progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 1,
            Value = 0,
            Height = 4,
            CornerRadius = new CornerRadius(2),
            Foreground = AccentBrush,
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            Margin = new Thickness(0, 2, 4, 2),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetRow(_progressBar, 1);
        Grid.SetColumn(_progressBar, 1);
        Children.Add(_progressBar);

        // ── 第 2 列：百分比文字 ──
        _percentText = new TextBlock
        {
            Text = "0%",
            FontSize = 10,
            FontWeight = FontWeight.SemiBold,
            Foreground = AccentBrush,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 6, 0),
            MinWidth = 38
        };
        Grid.SetRow(_percentText, 1);
        Grid.SetColumn(_percentText, 2);
        Children.Add(_percentText);

        // ── 第 3 行：完成态按钮组（默认隐藏） ──
        _openButton = CreateIconButton("📂 打开");
        _openFolderButton = CreateIconButton("📁 位置");
        _completeButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            IsVisible = false,
            Margin = new Thickness(0, 0, 4, 0)
        };
        _completeButtons.Children.Add(_openButton);
        _completeButtons.Children.Add(_openFolderButton);

        Grid.SetRow(_completeButtons, 2);
        Grid.SetColumn(_completeButtons, 1);
        Grid.SetColumnSpan(_completeButtons, 2);
        Children.Add(_completeButtons);

        // 按钮事件
        _openButton.Click += (_, _) => OnOpenClicked();
        _openFolderButton.Click += (_, _) => OnOpenFolderClicked();
    }

    /// <summary>创建一个小巧的图标按钮（玻璃态风格 + 悬停动效）</summary>
    private static Button CreateIconButton(string text)
    {
        var btn = new Button
        {
            Content = text,
            FontSize = 10,
            Padding = new Thickness(6, 2),
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            // V38：用于悬停缩放
            RenderTransform = new ScaleTransform(1.0, 1.0),
            RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
        };

        // V38：悬停动效（玻璃态按钮专属反馈，匹配 iOS 灵动岛高级感）
        // · Avalonia 11.1 不支持 TransformOperationsTransition，用 DoubleTransition 接管 ScaleX/ScaleY
        btn.Transitions = new Avalonia.Animation.Transitions
        {
            new Avalonia.Animation.DoubleTransition
            {
                Property = ScaleTransform.ScaleXProperty,
                Duration = System.TimeSpan.FromMilliseconds(100),
            },
            new Avalonia.Animation.DoubleTransition
            {
                Property = ScaleTransform.ScaleYProperty,
                Duration = System.TimeSpan.FromMilliseconds(100),
            },
            new Avalonia.Animation.BrushTransition
            {
                Property = Button.BackgroundProperty,
                Duration = System.TimeSpan.FromMilliseconds(120),
            },
        };

        // 悬停进入：1.08x 缩放 + 强调色高亮
        btn.PointerEntered += (_, _) =>
        {
            if (btn.RenderTransform is ScaleTransform st)
            {
                st.ScaleX = 1.08;
                st.ScaleY = 1.08;
            }
            btn.Background = new SolidColorBrush(Color.FromArgb(0x55, 0x00, 0xD4, 0xFF));
        };
        // 悬停离开：恢复 1.0x + 玻璃态灰
        btn.PointerExited += (_, _) =>
        {
            if (btn.RenderTransform is ScaleTransform st)
            {
                st.ScaleX = 1.0;
                st.ScaleY = 1.0;
            }
            btn.Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
        };
        // 按下：0.95x 缩放回弹
        btn.PointerPressed += (_, _) =>
        {
            if (btn.RenderTransform is ScaleTransform st)
            {
                st.ScaleX = 0.95;
                st.ScaleY = 0.95;
            }
        };
        // 释放：恢复悬停态（1.08x）
        btn.PointerReleased += (_, _) =>
        {
            if (btn.RenderTransform is ScaleTransform st)
            {
                st.ScaleX = 1.08;
                st.ScaleY = 1.08;
            }
        };

        return btn;
    }

    // ═══ 公开 API ═══

    /// <summary>更新显示内容（由 MainWindow 在收到事件时调用）</summary>
    public void Update(DownloadItem item)
    {
        _currentItem = item;

        // 1) 应用图标
        if (!string.IsNullOrEmpty(item.AppIconPath) && File.Exists(item.AppIconPath))
        {
            try
            {
                _appIcon.Source = new Bitmap(item.AppIconPath);
            }
            catch
            {
                _appIcon.Source = null;
            }
        }
        else
        {
            // 默认占位：蓝色圆点
            _appIcon.Source = null;
        }

        // 2) 文件名
        _fileName.Text = TruncateForDisplay(item.DisplayName, maxChars: 22);

        // 3) 进度条 / 百分比 / 完成态
        if (item.Status == DownloadStatus.Completed)
        {
            // V36：Avalonia 11.1 使用 IsVisible 属性（非 Visibility 枚举）
            _progressBar.IsVisible = false;
            _percentText.IsVisible = false;
            _completeButtons.IsVisible = true;
            _fileName.Text = $"✅ {item.DisplayName}";
        }
        else
        {
            _progressBar.IsVisible = true;
            _percentText.IsVisible = true;
            _completeButtons.IsVisible = false;
            _progressBar.Value = item.Progress;
            _percentText.Text = item.ProgressText;
        }
    }

    /// <summary>清除显示（无活跃下载时）</summary>
    public void Clear()
    {
        _currentItem = null;
        _appIcon.Source = null;
        _fileName.Text = "";
        _progressBar.Value = 0;
        _percentText.Text = "0%";
        _completeButtons.IsVisible = false;
    }

    /// <summary>显示一个"下载列表"入口模式（多下载时折叠为单个按钮）</summary>
    public void ShowListEntry(int count)
    {
        _currentItem = null;
        _appIcon.Source = null;
        _fileName.Text = "下载中";
        _progressBar.IsIndeterminate = true;
        // V36：Avalonia 11.1 使用 IsVisible 属性
        _progressBar.IsVisible = true;
        _percentText.Text = $"{count} 项";
        _percentText.Foreground = AccentBrush;
        _completeButtons.IsVisible = false;
    }

    // ═══ 内部事件处理 ═══

    private void OnOpenClicked()
    {
        if (_currentItem?.FinalPath == null) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _currentItem.FinalPath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DownloadBar] 打开文件失败：{ex.Message}");
        }
    }

    private void OnOpenFolderClicked()
    {
        if (_currentItem?.FinalPath == null) return;
        try
        {
            // /select 参数让资源管理器高亮该文件
            Process.Start("explorer.exe", $"/select,\"{_currentItem.FinalPath}\"");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DownloadBar] 打开位置失败：{ex.Message}");
        }
    }

    /// <summary>截断文本用于显示</summary>
    private static string TruncateForDisplay(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return text.Length <= maxChars ? text : text[..(maxChars - 1)] + "…";
    }
}
