using System;
using System.Collections.Generic;

namespace TaskIsland;

/// <summary>
/// 桌面分区配置（V17 新增 — 智能桌面分区）
/// · 定义一个透明悬浮分区区域
/// · 拖入文件后自动移动到目标文件夹
/// · 配置持久化到 fences.json
/// </summary>
public class FenceConfig
{
    /// <summary>唯一标识</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>分区名称（左上角显示）</summary>
    public string Name { get; set; } = "新分区";

    /// <summary>主题色（HEX 字符串，如 "#4A6CF7"）</summary>
    public string Color { get; set; } = "#4A6CF7";

    /// <summary>桌面 X 坐标</summary>
    public double X { get; set; } = 100;

    /// <summary>桌面 Y 坐标</summary>
    public double Y { get; set; } = 100;

    /// <summary>宽度</summary>
    public double Width { get; set; } = 200;

    /// <summary>高度</summary>
    public double Height { get; set; } = 150;

    /// <summary>关联的扩展名列表（如 .jpg .png），为空表示接受所有文件</summary>
    public List<string> Extensions { get; set; } = new();

    /// <summary>目标文件夹路径（拖入的文件移动到此目录）</summary>
    public string TargetFolder { get; set; } = "";

    /// <summary>是否启用</summary>
    public bool Enabled { get; set; } = true;
}
