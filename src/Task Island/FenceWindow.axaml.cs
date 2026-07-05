using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// 桌面分区窗口（V17 新增 — 智能桌面分区）
/// · 透明悬浮在桌面之上（Topmost）
/// · 半透明磨砂背景，与任务岛风格一致
/// · 接受文件拖拽 → 自动移动到目标文件夹
/// · 可拖动重新定位，右键菜单编辑/删除
/// </summary>
public partial class FenceWindow : Window
{
    private FenceConfig? _config;

    public FenceWindow()
    {
        InitializeComponent();

        // 拖拽事件
        RootBorder.AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
        RootBorder.AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        RootBorder.AddHandler(DragDrop.DropEvent, OnDrop);

        // 玻璃态参数联动
        AcrylicHelper.Changed += OnAcrylicChanged;
        ApplyAcrylic();

        // 窗口位置变化事件（Avalonia 11 使用事件而非虚方法）
        PositionChanged += OnWindowPositionChanged;
    }

    /// <summary>窗口移动结束后保存位置</summary>
    private void OnWindowPositionChanged(object? sender, PixelPointEventArgs e)
    {
        if (_config != null)
        {
            FenceService.Instance.UpdateFencePosition(_config.Id, e.Point.X, e.Point.Y);
        }
    }

    /// <summary>当前分区配置</summary>
    public FenceConfig? Config => _config;

    /// <summary>应用分区配置到窗口</summary>
    public void ApplyConfig(FenceConfig config)
    {
        _config = config;

        // 窗口位置和大小
        Width = Math.Max(80, config.Width);
        Height = Math.Max(60, config.Height);
        Position = new PixelPoint((int)config.X, (int)config.Y);

        // 分区名称
        FenceNameText.Text = config.Name;

        // 提示文字
        FenceHintText.Text = config.Extensions.Count > 0
            ? $"接受：{string.Join(" ", config.Extensions)}"
            : "拖入文件自动归类";

        // 主题色装饰条
        try
        {
            var color = Color.Parse(config.Color);
            AccentBar.Background = new SolidColorBrush(color);
            RootBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, color.R, color.G, color.B));
        }
        catch
        {
            AccentBar.Background = new SolidColorBrush(Color.FromRgb(0x4A, 0x6C, 0xF7));
        }

        // 更新文件计数
        UpdateFileCount();
    }

    /// <summary>更新右下角文件数量显示</summary>
    private void UpdateFileCount()
    {
        if (_config == null) return;
        int count = FenceService.Instance.GetFileCount(_config);
        FileCountText.Text = $"{count} 个文件";
    }

    /// <summary>应用玻璃态参数</summary>
    private void OnAcrylicChanged()
    {
        Dispatcher.UIThread.Post(ApplyAcrylic);
    }

    private void ApplyAcrylic()
    {
        AcrylicHelper.ApplyFromSettings(AcrylicLayer.Material);
    }

    // ── 窗口拖动 ───────────────────────────────────

    /// <summary>鼠标按下：左键拖动窗口，右键显示菜单</summary>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        var point = e.GetCurrentPoint(this);

        if (point.Properties.IsLeftButtonPressed)
        {
            // 左键拖动窗口
            try
            {
                BeginMoveDrag(e);
                e.Handled = true;
            }
            catch { }
        }
        else if (point.Properties.IsRightButtonPressed)
        {
            // 右键菜单
            ShowContextMenu(e);
            e.Handled = true;
        }
    }

    // ── 右键菜单 ───────────────────────────────────

    private void ShowContextMenu(PointerPressedEventArgs e)
    {
        if (_config == null) return;

        var menu = new ContextMenu();

        var editItem = new MenuItem { Header = "编辑分区" };
        editItem.Click += (_, _) => OpenEditor();

        var refreshItem = new MenuItem { Header = "刷新文件计数" };
        refreshItem.Click += (_, _) => UpdateFileCount();

        var openFolderItem = new MenuItem { Header = "打开目标文件夹" };
        openFolderItem.Click += (_, _) => OpenTargetFolder();

        var deleteItem = new MenuItem { Header = "删除分区" };
        deleteItem.Click += (_, _) => DeleteSelf();

        menu.Items.Add(editItem);
        menu.Items.Add(refreshItem);
        menu.Items.Add(openFolderItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(deleteItem);

        menu.Open(this);
    }

    /// <summary>打开分区编辑器</summary>
    private void OpenEditor()
    {
        if (_config == null) return;
        var editor = new FenceEditorWindow(_config);
        editor.Show();
    }

    /// <summary>打开目标文件夹</summary>
    private void OpenTargetFolder()
    {
        if (_config == null || string.IsNullOrWhiteSpace(_config.TargetFolder)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{_config.TargetFolder}\"",
                UseShellExecute = true
            });
        }
        catch { }
    }

    /// <summary>删除当前分区</summary>
    private void DeleteSelf()
    {
        if (_config == null) return;
        FenceService.Instance.DeleteFence(_config.Id);
    }

    // ── 文件拖拽 ───────────────────────────────────

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        DropHighlight.IsVisible = true;
        e.DragEffects = DragDropEffects.Move;
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        DropHighlight.IsVisible = false;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        DropHighlight.IsVisible = false;

        if (_config == null) return;

        var files = e.Data.GetFileNames();
        if (files == null) return;

        int successCount = 0;
        int failCount = 0;
        string lastError = "";

        foreach (var file in files)
        {
            var (ok, msg) = FenceService.Instance.MoveFileToFence(_config, file);
            if (ok)
            {
                successCount++;
            }
            else
            {
                failCount++;
                lastError = msg;
            }
        }

        // 更新计数
        UpdateFileCount();

        // 显示结果通知
        string resultMsg = failCount == 0
            ? $"✅ 已将 {successCount} 个文件归类到 {_config.Name}"
            : $"⚠️ 成功 {successCount} 个，失败 {failCount} 个。{lastError}";

        Console.WriteLine($"[Fence] {resultMsg}");
        NotificationService.Show("桌面分区", resultMsg);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        AcrylicHelper.Changed -= OnAcrylicChanged;
    }
}
