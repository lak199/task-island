using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace TaskIsland;

/// <summary>
/// M3 日历视图
/// · 点击日期格子 → 选中该日期
/// · 点击删除按钮 → 删除对应提醒
/// </summary>
public partial class CalendarView : UserControl
{
    public CalendarView()
    {
        InitializeComponent();
        DataContext = new CalendarViewModel();
    }

    /// <summary>获取当前 ViewModel</summary>
    public CalendarViewModel ViewModel => (CalendarViewModel)DataContext!;

    /// <summary>点击日期格子</summary>
    private void OnDayPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Border border && border.Tag is CalendarDay day)
        {
            ViewModel.SelectedDay = day;
        }
    }

    /// <summary>点击删除提醒按钮</summary>
    private void OnDeleteReminderClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is Reminder r)
        {
            ReminderService.Instance.Remove(r);
            // 触发刷新
            ViewModel.SelectedDay = ViewModel.SelectedDay; // 触发 setter 刷新列表
        }
    }
}
