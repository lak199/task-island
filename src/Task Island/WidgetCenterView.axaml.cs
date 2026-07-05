using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace TaskIsland;

/// <summary>
/// M6 小组件中心视图
/// · 点击卡片上的"添加到桌面"按钮 → 在屏幕右下角生成独立桌面小组件窗口
/// </summary>
public partial class WidgetCenterView : UserControl
{
    private WidgetCenterViewModel? _vm;

    public WidgetCenterView()
    {
        InitializeComponent();
        _vm = new WidgetCenterViewModel();
        DataContext = _vm;
    }

    /// <summary>点击类别筛选按钮</summary>
    private void OnCategoryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Content is string category && _vm != null)
        {
            _vm.SelectedCategory = category;
        }
    }

    // ─────────────────────────────────────────────
    //  添加到桌面
    // ─────────────────────────────────────────────

    /// <summary>
    /// 点击"添加到桌面"按钮：在屏幕右下角（偏移 50px）创建桌面小组件窗口
    /// </summary>
    private void OnAddToDesktopClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not WidgetItem widget)
            return;

        // 默认位置：屏幕最左侧（macOS 风格），垂直向下排布
        double x = 200, y = 200;
        if (this.VisualRoot is Window window && window.Screens != null)
        {
            var screen = window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary;
            if (screen != null)
            {
                var wa = screen.WorkingArea;
                var scaling = window.RenderScaling;
                var widgetW = 180 * scaling;
                var widgetH = 120 * scaling;
                var offset = 30 * scaling;  // 离屏幕左边 30px
                var topOffset = 120 * scaling;  // 离屏幕顶部 120px（避开任务栏/标题栏）
                // 多个小组件垂直向下错开，像 macOS 一样堆叠
                var count = WidgetService.Instance.DesktopWidgets.Count;
                var cascade = (count % 8) * (widgetH + 20 * scaling);
                // 左侧定位：左边贴左、顶部偏移，向下堆叠
                x = wa.X + offset;
                y = wa.Y + topOffset + cascade;
            }
        }

        var dw = WidgetService.Instance.AddToDesktop(widget.Type, x, y);
        DesktopWidgetWindow.CreateAndShow(dw);
    }
}
