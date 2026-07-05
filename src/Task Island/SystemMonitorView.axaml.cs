using Avalonia.Controls;

namespace TaskIsland;

/// <summary>
/// M5 系统监控视图
/// · DataContext 绑定到 SystemMonitorViewModel
/// · 页面离开时停止刷新
/// </summary>
public partial class SystemMonitorView : UserControl
{
    private SystemMonitorViewModel? _vm;

    public SystemMonitorView()
    {
        InitializeComponent();
        _vm = new SystemMonitorViewModel();
        DataContext = _vm;
    }

    /// <summary>页面离开时停止刷新</summary>
    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        _vm?.Stop();
        base.OnDetachedFromVisualTree(e);
    }
}
