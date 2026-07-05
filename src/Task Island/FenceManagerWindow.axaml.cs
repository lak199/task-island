using Avalonia.Controls;

namespace TaskIsland;

/// <summary>
/// 桌面分区管理独立窗口（V35 重构）
/// · 仅作为 FenceManagerView 的容器
/// · 具体逻辑全部在 FenceManagerView 中实现
/// </summary>
public partial class FenceManagerWindow : Window
{
    public FenceManagerWindow()
    {
        InitializeComponent();
    }
}
