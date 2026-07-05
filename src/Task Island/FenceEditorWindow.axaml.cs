using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace TaskIsland;

/// <summary>
/// 分区编辑窗口（V17 新增）
/// · 新建或编辑桌面分区配置
/// · 支持名称、颜色、目标文件夹、扩展名、尺寸、位置的设置
/// </summary>
public partial class FenceEditorWindow : Window
{
    /// <summary>编辑模式：null=新建，非null=编辑现有分区</summary>
    private readonly FenceConfig? _editing;

    /// <summary>当前选中的颜色</summary>
    private string _selectedColor = "#4A6CF7";

    /// <summary>预设颜色列表</summary>
    private static readonly string[] PresetColors =
    {
        "#4A6CF7", // 蓝
        "#00D4FF", // 青
        "#34C759", // 绿
        "#FF9500", // 橙
        "#FF453A", // 红
        "#FF2D55", // 粉
        "#AF52DE", // 紫
        "#FFD60A", // 黄
        "#8E8E93", // 灰
    };

    /// <summary>无参构造函数（供 Avalonia XAML 运行时加载器使用）</summary>
    public FenceEditorWindow() : this(null)
    {
        // 委托给带参构造函数，editing=null 表示新建模式
    }

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="editing">要编辑的分区，null 表示新建</param>
    public FenceEditorWindow(FenceConfig? editing)
    {
        InitializeComponent();
        _editing = editing;

        // 初始化颜色选择器
        InitColorPicker();

        // 填充表单
        if (editing != null)
        {
            TitleText.Text = "编辑分区";
            NameBox.Text = editing.Name;
            FolderBox.Text = editing.TargetFolder;
            ExtensionsBox.Text = string.Join(" ", editing.Extensions);
            WidthBox.Text = ((int)editing.Width).ToString();
            HeightBox.Text = ((int)editing.Height).ToString();
            XBox.Text = ((int)editing.X).ToString();
            YBox.Text = ((int)editing.Y).ToString();
            _selectedColor = editing.Color;
            UpdateColorSelection();
        }
        else
        {
            // 新建：默认位置在屏幕左上角偏移
            TitleText.Text = "新建分区";
            WidthBox.Text = "200";
            HeightBox.Text = "150";
            XBox.Text = "100";
            YBox.Text = "100";
        }
    }

    /// <summary>初始化颜色选择器按钮</summary>
    private void InitColorPicker()
    {
        ColorPanel.Children.Clear();
        foreach (var colorHex in PresetColors)
        {
            var btn = new Button
            {
                Classes = { "swatch" },
                Tag = colorHex,
                Background = new SolidColorBrush(Color.Parse(colorHex))
            };
            btn.Click += (_, _) =>
            {
                _selectedColor = colorHex;
                UpdateColorSelection();
            };
            ColorPanel.Children.Add(btn);
        }
    }

    /// <summary>更新颜色选中状态（白色描边）</summary>
    private void UpdateColorSelection()
    {
        foreach (var child in ColorPanel.Children)
        {
            if (child is Button btn && btn.Tag is string hex)
            {
                btn.Classes.Set("selected", hex == _selectedColor);
            }
        }
    }

    /// <summary>"浏览"按钮：选择目标文件夹</summary>
    private async void OnBrowseFolder(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var storage = GetTopLevel(this)?.StorageProvider;
            if (storage == null) return;

            var options = new FolderPickerOpenOptions
            {
                Title = "选择分区的目标文件夹",
                AllowMultiple = false
            };

            var result = await storage.OpenFolderPickerAsync(options);
            if (result.Count > 0)
            {
                FolderBox.Text = result[0].Path.LocalPath;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Fence] 选择文件夹失败：{ex.Message}");
        }
    }

    /// <summary>"保存"按钮</summary>
    private void OnSave(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        // 验证输入
        string name = NameBox.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(name))
        {
            NotificationService.Show("提示", "请输入分区名称");
            return;
        }

        string folder = FolderBox.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(folder))
        {
            NotificationService.Show("提示", "请选择目标文件夹");
            return;
        }

        // 解析扩展名
        var extensions = (ExtensionsBox.Text ?? "")
            .Split(new[] { ' ', ',', '，' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.Trim())
            .Where(e => !string.IsNullOrEmpty(e))
            .ToList();

        // 解析尺寸和位置
        double width = ParseDouble(WidthBox.Text, 200);
        double height = ParseDouble(HeightBox.Text, 150);
        double x = ParseDouble(XBox.Text, 100);
        double y = ParseDouble(YBox.Text, 100);

        if (_editing != null)
        {
            // 编辑模式：更新现有分区
            _editing.Name = name;
            _editing.Color = _selectedColor;
            _editing.TargetFolder = folder;
            _editing.Extensions = extensions;
            _editing.Width = width;
            _editing.Height = height;
            _editing.X = x;
            _editing.Y = y;

            FenceService.Instance.UpdateFence(_editing);
            Console.WriteLine($"[Fence] 已更新分区：{name}");
        }
        else
        {
            // 新建模式：创建新分区
            FenceService.Instance.AddFence(name, _selectedColor, folder,
                extensions, x, y, width, height);
            Console.WriteLine($"[Fence] 已新建分区：{name}");
        }

        NotificationService.Show("桌面分区", _editing != null ? "分区已更新" : "分区已创建");
        Close();
    }

    /// <summary>"取消"按钮</summary>
    private void OnCancel(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Close();
    }

    /// <summary>安全解析 double，失败时返回默认值</summary>
    private static double ParseDouble(string? text, double defaultValue)
    {
        if (double.TryParse(text?.Trim(), out var result))
            return result;
        return defaultValue;
    }
}
