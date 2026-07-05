using Avalonia.Media;

namespace TaskIsland;

/// <summary>
/// 色轮功能项数据模型
/// · 每个项代表色轮上的一个功能入口（图标、标题、页面键、强调色）
/// · 7 个功能项均匀分布在色轮边缘
/// · 图标使用 SVG path data（Lucide 风格描边图标）
/// </summary>
public class ColorWheelItem
{
    /// <summary>功能显示标题（如"首页"、"计算器"）</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>页面导航键（对应 MainWindow.CreatePage 的 key）</summary>
    public string PageKey { get; set; } = string.Empty;

    /// <summary>SVG path data（Lucide 描边图标，用 Path 控件渲染）</summary>
    public string IconPath { get; set; } = string.Empty;

    /// <summary>该项的强调色（沿青→紫渐变取色）</summary>
    public Color AccentColor { get; set; } = Color.FromRgb(0x00, 0xD4, 0xFF);

    /// <summary>该项在色轮上的角度位置（度，0 = 正上方）</summary>
    public double Angle { get; set; }
}
