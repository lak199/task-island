using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace TaskIsland;

/// <summary>
/// 工具箱页面（V34 新增）
/// · 把 6 个二级工具卡片化展示在右侧内容区
/// · 点击卡片触发对应工具的展示逻辑
/// </summary>
public partial class ToolsHubView : UserControl
{
    /// <summary>工具卡片点击事件（参数：工具键名）</summary>
    public event Action<string>? ToolSelected;

    public ToolsHubView()
    {
        InitializeComponent();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>点击工具卡片：触发 ToolSelected 事件（V34 改用 PointerPressed）</summary>
    private void OnCardPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed &&
            sender is Border border && border.Tag is string tag)
        {
            Console.WriteLine($"[ToolsHub] 点击工具卡片：{tag}");
            ToolSelected?.Invoke(tag);
        }
    }
}
