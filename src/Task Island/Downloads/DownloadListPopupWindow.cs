using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// 多下载列表弹窗（多下载同时进行时弹出）
/// · 显示所有活跃下载项
/// · 每行：图标 + 文件名 + 进度条 + 百分比 + 打开/位置按钮
/// · 玻璃态背景
/// · 自动跟随任务岛位置
/// </summary>
public class DownloadListPopupWindow : Window
{
    private readonly StackPanel _itemsPanel;

    public DownloadListPopupWindow()
    {
        // 窗口基础设置
        Title = "下载管理";
        Width = 460;
        Height = 380;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Topmost = true;
        ShowInTaskbar = false;
        SystemDecorations = SystemDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.AcrylicBlur };

        // 主体内容
        var root = new Border
        {
            CornerRadius = new CornerRadius(16),
            ClipToBounds = true,
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1C, 0x1C, 0x1E)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
        };

        var mainGrid = new Grid();
        mainGrid.RowDefinitions = new RowDefinitions("Auto,*");

        // 标题栏
        var titleBar = new Grid
        {
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0x00, 0xD4, 0xFF)),
            Margin = new Thickness(0),
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        };
        var titleText = new TextBlock
        {
            Text = "📥 下载管理",
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(titleText, 0);
        titleBar.Children.Add(titleText);

        var closeBtn = new Button
        {
            Content = "✕",
            FontSize = 14,
            Padding = new Thickness(8, 2),
            Background = Brushes.Transparent,
            Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(0),
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
        };
        closeBtn.Click += (_, _) => Close();
        Grid.SetColumn(closeBtn, 1);
        titleBar.Children.Add(closeBtn);

        Grid.SetRow(titleBar, 0);
        mainGrid.Children.Add(titleBar);

        // 列表区（可滚动）
        _itemsPanel = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(8, 8, 8, 8)
        };

        var scroller = new ScrollViewer
        {
            Content = _itemsPanel,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        Grid.SetRow(scroller, 1);
        mainGrid.Children.Add(scroller);

        root.Child = mainGrid;
        Content = root;

        // 关闭时清理引用
        Closed += (_, _) => _isShowing = false;
    }

    private static bool _isShowing;
    private static DownloadListPopupWindow? _currentInstance;

    /// <summary>显示下载列表弹窗（单例模式，避免重复弹出）
    /// · V36：改名为 ShowList 避免与基类 Window.Show() 冲突
    /// </summary>
    public static void ShowList()
    {
        if (_isShowing && _currentInstance != null)
        {
            _currentInstance.Activate();
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _currentInstance = new DownloadListPopupWindow();
                _currentInstance.PositionToTaskIsland();
                _currentInstance.RefreshItems();
                // 显式调用 Window.Show()（避免与我们的 static ShowList 冲突）
                ((Window)_currentInstance).Show();
                _isShowing = true;

                // 启动 1 秒刷新循环（简单实现，避免引入额外服务）
                var timer = new DispatcherTimer(DispatcherPriority.Background)
                {
                    Interval = TimeSpan.FromSeconds(1)
                };
                timer.Tick += (_, _) =>
                {
                    if (_currentInstance != null && _currentInstance.IsVisible)
                        _currentInstance.RefreshItems();
                    else
                        timer.Stop();
                };
                timer.Start();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DownloadList] 弹窗失败：{ex.Message}");
            }
        });
    }

    /// <summary>把弹窗定位到任务岛右侧</summary>
    private void PositionToTaskIsland()
    {
        try
        {
            var mainWindow = App.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime;
            var main = mainWindow?.MainWindow;
            if (main != null)
            {
                Position = new PixelPoint(
                    main.Position.X + (int)main.Width + 8,
                    main.Position.Y);
            }
        }
        catch
        {
            // 静默
        }
    }

    /// <summary>刷新列表内容</summary>
    private void RefreshItems()
    {
        _itemsPanel.Children.Clear();

        var items = DownloadProgressService.Instance.ActiveItems;
        if (items.Count == 0)
        {
            _itemsPanel.Children.Add(new TextBlock
            {
                Text = "📭 当前没有下载任务",
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 60, 0, 0)
            });
            return;
        }

        foreach (var item in items)
        {
            _itemsPanel.Children.Add(CreateItemRow(item));
        }
    }

    /// <summary>创建单个下载项行</summary>
    private Border CreateItemRow(DownloadItem item)
    {
        var row = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6),
            Margin = new Thickness(0, 2, 0, 2)
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto")
        };

        // 应用图标
        var icon = new Avalonia.Controls.Shapes.Ellipse
        {
            Width = 28,
            Height = 28,
            Fill = new SolidColorBrush(Color.FromRgb(0x00, 0xD4, 0xFF)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        // 文件名 + 进度条
        var infoPanel = new StackPanel
        {
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        var nameText = new TextBlock
        {
            Text = item.DisplayName,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };
        var progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 1,
            Value = item.Progress,
            Height = 4,
            CornerRadius = new CornerRadius(2),
            Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0xD4, 0xFF)),
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF))
        };
        var metaText = new TextBlock
        {
            Text = $"{item.AppName} · {item.ProgressText}",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93))
        };
        infoPanel.Children.Add(nameText);
        infoPanel.Children.Add(progressBar);
        infoPanel.Children.Add(metaText);
        Grid.SetColumn(infoPanel, 1);
        grid.Children.Add(infoPanel);

        // 完成态：显示"打开" + "位置"按钮
        if (item.Status == DownloadStatus.Completed && !string.IsNullOrEmpty(item.FinalPath))
        {
            var btnPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center
            };
            var openBtn = MakeSmallButton("打开");
            openBtn.Click += (_, _) => OpenFile(item);
            var locBtn = MakeSmallButton("位置");
            locBtn.Click += (_, _) => OpenFolder(item);
            btnPanel.Children.Add(openBtn);
            btnPanel.Children.Add(locBtn);
            Grid.SetColumn(btnPanel, 2);
            grid.Children.Add(btnPanel);
        }

        row.Child = grid;
        return row;
    }

    private static Button MakeSmallButton(string text) => new()
    {
        Content = text,
        FontSize = 10,
        Padding = new Thickness(6, 2),
        Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
        Foreground = Brushes.White,
        BorderThickness = new Thickness(0),
        CornerRadius = new CornerRadius(4),
        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
    };

    private static void OpenFile(DownloadItem item)
    {
        if (item.FinalPath == null) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = item.FinalPath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DownloadList] 打开失败：{ex.Message}");
        }
    }

    private static void OpenFolder(DownloadItem item)
    {
        if (item.FinalPath == null) return;
        try
        {
            Process.Start("explorer.exe", $"/select,\"{item.FinalPath}\"");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DownloadList] 打开位置失败：{ex.Message}");
        }
    }
}
