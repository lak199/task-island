using Avalonia;

namespace TaskIsland;

/// <summary>
/// 屏幕文本块（V41）
/// · 包含识别到的原始文字及其在屏幕上的边界矩形
/// · 用于沉浸式翻译在原位置下方渲染译文
/// </summary>
public class ScreenTextBlock
{
    /// <summary>识别到的原始文字</summary>
    public string Text { get; set; } = "";

    /// <summary>文字块在屏幕坐标系中的边界矩形</summary>
    public Rect Bounds { get; set; }

    /// <summary>译文（翻译后填充）</summary>
    public string? Translation { get; set; }

    /// <summary>是否已成功翻译</summary>
    public bool IsTranslated { get; set; }
}
