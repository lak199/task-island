using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace TaskIsland;

/// <summary>
/// 可用小组件定义
/// </summary>
public class WidgetItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";        // clock/weather/cpu/memory/note/calendar
    public string Description { get; set; } = "";
    public string Icon { get; set; } = "";        // emoji 图标
    public string Category { get; set; } = "";    // 效率/信息/工具
}

/// <summary>
/// 桌面小组件实例
/// </summary>
public class DesktopWidget
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Type { get; set; } = "";
    public double X { get; set; } = 100;
    public double Y { get; set; } = 100;
    public string Content { get; set; } = "";     // 便签内容等
    public double Width { get; set; } = 220;      // 窗口宽度
    public double Height { get; set; } = 150;     // 窗口高度
}

/// <summary>
/// M6 小组件服务
/// · 管理可用小组件列表
/// · 管理桌面小组件实例（增删改查 + JSON 持久化）
/// </summary>
public class WidgetService
{
    public static WidgetService Instance { get; } = new();

    private static readonly string DataPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TaskIsland", "widgets.json");

    private List<DesktopWidget> _desktopWidgets = new();

    /// <summary>所有桌面小组件实例</summary>
    public IReadOnlyList<DesktopWidget> DesktopWidgets => _desktopWidgets;

    /// <summary>可用小组件定义列表</summary>
    public List<WidgetItem> AvailableWidgets { get; } = new()
    {
        new WidgetItem { Id = "clock", Name = "时钟", Type = "clock", Description = "显示当前时间", Icon = AppIcons.GetWidgetPath("clock"), Category = "效率" },
        new WidgetItem { Id = "weather", Name = "天气", Type = "weather", Description = "显示天气信息", Icon = AppIcons.GetWidgetPath("weather"), Category = "信息" },
        new WidgetItem { Id = "cpu", Name = "CPU监控", Type = "cpu", Description = "实时CPU使用率", Icon = AppIcons.GetWidgetPath("cpu"), Category = "工具" },
        new WidgetItem { Id = "memory", Name = "内存监控", Type = "memory", Description = "实时内存使用率", Icon = AppIcons.GetWidgetPath("memory"), Category = "工具" },
        new WidgetItem { Id = "note", Name = "便签", Type = "note", Description = "快速记录文字", Icon = AppIcons.GetWidgetPath("note"), Category = "效率" },
        new WidgetItem { Id = "calendar", Name = "日历概览", Type = "calendar", Description = "显示当月日历", Icon = AppIcons.GetWidgetPath("calendar"), Category = "信息" },
    };

    private WidgetService()
    {
        Load();
    }

    /// <summary>加载本地数据</summary>
    private void Load()
    {
        try
        {
            if (File.Exists(DataPath))
            {
                var json = File.ReadAllText(DataPath);
                _desktopWidgets = JsonSerializer.Deserialize<List<DesktopWidget>>(json) ?? new();
            }
        }
        catch { _desktopWidgets = new(); }
    }

    /// <summary>保存到本地</summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DataPath)!);
            var json = JsonSerializer.Serialize(_desktopWidgets, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(DataPath, json);
        }
        catch { }
    }

    /// <summary>添加桌面小组件</summary>
    public DesktopWidget AddToDesktop(string type, double x = 100, double y = 100)
    {
        var widget = new DesktopWidget
        {
            Type = type,
            X = x,
            Y = y,
            Content = type == "note" ? "点击编辑..." : ""
        };
        _desktopWidgets.Add(widget);
        Save();
        return widget;
    }

    /// <summary>移除桌面小组件</summary>
    public void RemoveFromDesktop(string id)
    {
        _desktopWidgets.RemoveAll(w => w.Id == id);
        Save();
    }

    /// <summary>更新桌面小组件位置</summary>
    public void UpdatePosition(string id, double x, double y)
    {
        var w = _desktopWidgets.Find(w => w.Id == id);
        if (w != null)
        {
            w.X = x;
            w.Y = y;
            Save();
        }
    }

    /// <summary>更新桌面小组件尺寸</summary>
    public void UpdateSize(string id, double width, double height)
    {
        var w = _desktopWidgets.Find(w => w.Id == id);
        if (w != null)
        {
            w.Width = width;
            w.Height = height;
            Save();
        }
    }

    /// <summary>更新桌面小组件内容</summary>
    public void UpdateContent(string id, string content)
    {
        var w = _desktopWidgets.Find(w => w.Id == id);
        if (w != null)
        {
            w.Content = content;
            Save();
        }
    }
}
