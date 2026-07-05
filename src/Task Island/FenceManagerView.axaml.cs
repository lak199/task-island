using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace TaskIsland;

/// <summary>
/// 桌面分区管理内嵌视图（V3 网格式重构版）
/// · 替代原先列表式布局，改为 360 桌面助手风格的网格式分类展示
/// · 每个分区以磨砂玻璃卡片呈现，内部显示该分区下的文件图标网格
/// · 支持点击打开分区窗口、右键编辑/删除/打开文件夹
/// </summary>
public partial class FenceManagerView : UserControl
{
    /// <summary>单个分区卡片的固定宽度</summary>
    private const double CardWidth = 180;

    /// <summary>单个分区卡片的固定高度</summary>
    private const double CardHeight = 150;

    /// <summary>卡片内部文件图标网格最多显示的文件数量</summary>
    private const int MaxFileIcons = 9;

    /// <summary>文件图标的尺寸</summary>
    private const double FileIconSize = 36;

    public FenceManagerView()
    {
        InitializeComponent();
        RefreshGrid();

        // 订阅配置变更，实时刷新网格
        FenceService.Instance.FencesChanged += OnFencesChanged;

        // 控件卸载时取消订阅，防止内存泄漏
        Unloaded += (_, _) =>
        {
            FenceService.Instance.FencesChanged -= OnFencesChanged;
        };
    }

    /// <summary>配置变更时刷新网格</summary>
    private void OnFencesChanged()
    {
        RefreshGrid();
    }

    /// <summary>刷新分区网格 UI</summary>
    private void RefreshGrid()
    {
        FenceGridPanel.Children.Clear();

        var fences = FenceService.Instance.Fences;
        if (fences.Count == 0)
        {
            // 空态提示：居中显示引导文字
            FenceGridPanel.Children.Add(new TextBlock
            {
                Text = "暂无分区。点击右上角\"新建分区\"创建第一个桌面分区。",
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 40),
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }

        foreach (var fence in fences)
        {
            FenceGridPanel.Children.Add(CreateFenceCard(fence));
        }
    }

    /// <summary>为单个分区创建网格卡片 UI</summary>
    private Border CreateFenceCard(FenceConfig fence)
    {
        // 外层卡片：使用全局 Border.card 样式，磨砂玻璃 + 12px 圆角
        var card = new Border
        {
            Classes = { "card" },
            Width = CardWidth,
            Height = CardHeight,
            Margin = new Thickness(6),
            Padding = new Thickness(12),
            Cursor = new Cursor(StandardCursorType.Hand)
        };

        // 卡片主布局：三行（标题 / 文件网格 / 数量）
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));      // 分区名称
        grid.RowDefinitions.Add(new RowDefinition(new GridLength(1, GridUnitType.Star))); // 文件网格
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));      // 文件数量

        // 左上角：分区名称（白色半透明文字）
        var nameText = new TextBlock
        {
            Text = fence.Name,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        Grid.SetRow(nameText, 0);
        grid.Children.Add(nameText);

        // 中间：文件图标网格
        var fileGrid = CreateFileGrid(fence);
        Grid.SetRow(fileGrid, 1);
        grid.Children.Add(fileGrid);

        // 右下角：文件数量（灰色小字）
        int fileCount = FenceService.Instance.GetFileCount(fence);
        var countText = new TextBlock
        {
            Text = $"{fileCount} 个文件",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.FromArgb(0x99, 0xAA, 0xAA, 0xAA)),
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        Grid.SetRow(countText, 2);
        grid.Children.Add(countText);

        card.Child = grid;

        // 左键点击：打开对应分区窗口
        card.PointerPressed += (s, e) =>
        {
            var point = e.GetCurrentPoint(card);
            if (point.Properties.IsLeftButtonPressed)
            {
                FenceService.Instance.ShowFence(fence);
                e.Handled = true;
            }
            else if (point.Properties.IsRightButtonPressed)
            {
                ShowCardContextMenu(card, fence);
                e.Handled = true;
            }
        };

        return card;
    }

    /// <summary>创建分区卡片内部的文件图标网格</summary>
    private Control CreateFileGrid(FenceConfig fence)
    {
        var files = GetFenceFiles(fence);

        if (files.Count == 0)
        {
            // 空态：显示提示文字
            return new TextBlock
            {
                Text = "拖入文件自动归类",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center
            };
        }

        // 使用 Grid 手动排列文件图标，3 列自适应
        var grid = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center
        };

        // 固定 3 列等宽
        grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));

        int columnCount = 3;
        int rowIndex = 0;
        int columnIndex = 0;

        foreach (var file in files.Take(MaxFileIcons))
        {
            // 新行：添加行定义
            if (columnIndex == 0)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            }

            var item = CreateFileItem(file);
            Grid.SetRow(item, rowIndex);
            Grid.SetColumn(item, columnIndex);
            grid.Children.Add(item);

            columnIndex++;
            if (columnIndex >= columnCount)
            {
                columnIndex = 0;
                rowIndex++;
            }
        }

        return grid;
    }

    /// <summary>获取分区目标文件夹中匹配扩展名的文件列表</summary>
    private List<string> GetFenceFiles(FenceConfig fence)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(fence.TargetFolder) || !Directory.Exists(fence.TargetFolder))
                return new List<string>();

            var files = Directory.GetFiles(fence.TargetFolder).ToList();

            // 按扩展名过滤（空列表表示接受所有文件）
            if (fence.Extensions.Count > 0)
            {
                files = files
                    .Where(f => fence.Extensions.Any(e =>
                        e.Equals(Path.GetExtension(f), StringComparison.OrdinalIgnoreCase)))
                    .ToList();
            }

            return files;
        }
        catch
        {
            return new List<string>();
        }
    }

    /// <summary>创建单个文件图标项（图标 + 文件名首字符回退）</summary>
    private Control CreateFileItem(string filePath)
    {
        var container = new Grid
        {
            Width = FileIconSize,
            Height = FileIconSize,
            Margin = new Thickness(4),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        // 尝试提取系统文件关联图标
        Bitmap? iconBitmap = null;
        try
        {
            iconBitmap = IconHelper.ExtractIcon(filePath, (int)FileIconSize);
        }
        catch { }

        if (iconBitmap != null)
        {
            container.Children.Add(new Image
            {
                Source = iconBitmap,
                Width = FileIconSize,
                Height = FileIconSize,
                Stretch = Stretch.Uniform
            });
        }
        else
        {
            // 无图标时：使用圆角色块 + 扩展名首字母作为回退
            var initial = IconHelper.GetInitial(filePath);
            var fallbackBorder = new Border
            {
                Width = FileIconSize,
                Height = FileIconSize,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            fallbackBorder.Child = new TextBlock
            {
                Text = initial,
                FontSize = 12,
                FontWeight = FontWeight.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            container.Children.Add(fallbackBorder);
        }

        // 鼠标悬停提示：显示完整文件名
        ToolTip.SetTip(container, Path.GetFileName(filePath));

        return container;
    }

    /// <summary>显示卡片右键菜单</summary>
    private void ShowCardContextMenu(Control target, FenceConfig fence)
    {
        var menu = new ContextMenu();

        var openItem = new MenuItem { Header = "打开分区" };
        openItem.Click += (_, _) => FenceService.Instance.ShowFence(fence);

        var editItem = new MenuItem { Header = "编辑分区" };
        editItem.Click += (_, _) =>
        {
            var editor = new FenceEditorWindow(fence);
            editor.Show();
        };

        var openFolderItem = new MenuItem { Header = "打开目标文件夹" };
        openFolderItem.Click += (_, _) => OpenTargetFolder(fence);

        var deleteItem = new MenuItem { Header = "删除分区" };
        deleteItem.Click += (_, _) => FenceService.Instance.DeleteFence(fence.Id);

        menu.Items.Add(openItem);
        menu.Items.Add(editItem);
        menu.Items.Add(openFolderItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(deleteItem);

        menu.Open(target);
    }

    /// <summary>打开分区的目标文件夹</summary>
    private void OpenTargetFolder(FenceConfig fence)
    {
        if (string.IsNullOrWhiteSpace(fence.TargetFolder)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{fence.TargetFolder}\"",
                UseShellExecute = true
            });
        }
        catch { }
    }

    /// <summary>"新建分区"按钮点击事件</summary>
    private void OnAddFence(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var editor = new FenceEditorWindow(null);
        editor.Show();
    }
}
