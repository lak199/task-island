using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace TaskIsland;

/// <summary>
/// 日历格子项
/// </summary>
public class CalendarDay
{
    public DateTime Date { get; set; }
    public int Day => Date.Day;
    public bool IsToday { get; set; }
    public bool HasReminder { get; set; }
    public bool IsCurrentMonth { get; set; }
}

/// <summary>
/// M3 日历 ViewModel
/// · 6×7 月视图网格
/// · 月份切换
/// · 点击日期查看/添加日程
/// </summary>
public class CalendarViewModel : INotifyPropertyChanged
{
    private DateTime _currentMonth;
    private CalendarDay? _selectedDay;
    private string _newReminderTitle = "";
    private string _newReminderTime = "09:00";

    /// <summary>当前显示的月份</summary>
    public DateTime CurrentMonth
    {
        get => _currentMonth;
        set { _currentMonth = value; OnPropertyChanged(); OnPropertyChanged(nameof(MonthTitle)); RefreshGrid(); }
    }

    /// <summary>月份标题（如：2026年6月）</summary>
    public string MonthTitle => $"{_currentMonth.Year}年{_currentMonth.Month}月";

    /// <summary>日历网格（42 个格子）</summary>
    public ObservableCollection<CalendarDay> Days { get; } = new();

    /// <summary>当前选中的日期</summary>
    public CalendarDay? SelectedDay
    {
        get => _selectedDay;
        set
        {
            _selectedDay = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedDayReminders));
            RefreshReminders();
        }
    }

    /// <summary>选中日期的提醒列表</summary>
    public ObservableCollection<Reminder> SelectedDayReminders { get; } = new();

    /// <summary>新提醒标题（输入框）</summary>
    public string NewReminderTitle
    {
        get => _newReminderTitle;
        set { _newReminderTitle = value; OnPropertyChanged(); }
    }

    /// <summary>新提醒时间（输入框 HH:mm）</summary>
    public string NewReminderTime
    {
        get => _newReminderTime;
        set { _newReminderTime = value; OnPropertyChanged(); }
    }

    // 命令
    public ICommand PrevMonthCommand { get; }
    public ICommand NextMonthCommand { get; }
    public ICommand SelectDayCommand { get; }
    public ICommand AddReminderCommand { get; }
    public ICommand DeleteReminderCommand { get; }
    public ICommand BackCommand { get; }

    public CalendarViewModel()
    {
        _currentMonth = new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1);

        PrevMonthCommand = new RelayCommand(() => CurrentMonth = CurrentMonth.AddMonths(-1));
        NextMonthCommand = new RelayCommand(() => CurrentMonth = CurrentMonth.AddMonths(1));
        SelectDayCommand = new RelayCommand(param =>
        {
            if (param is CalendarDay day) SelectedDay = day;
        });
        AddReminderCommand = new RelayCommand(AddReminder);
        DeleteReminderCommand = new RelayCommand(param =>
        {
            if (param is Reminder r)
            {
                ReminderService.Instance.Remove(r);
                RefreshReminders();
                RefreshGrid();
            }
        });
        BackCommand = new RelayCommand(() => MainViewModel.Instance.RequestPage("home"));

        RefreshGrid();
    }

    /// <summary>刷新日历网格（6行×7列 = 42 格）</summary>
    private void RefreshGrid()
    {
        Days.Clear();

        int year = _currentMonth.Year;
        int month = _currentMonth.Month;

        // 该月第一天是星期几（周日=0）
        int firstDayOfWeek = (int)new DateTime(year, month, 1).DayOfWeek;
        // 该月天数
        int daysInMonth = DateTime.DaysInMonth(year, month);
        // 上个月天数
        int daysInPrevMonth = DateTime.DaysInMonth(year, month == 1 ? 12 : month - 1);

        var today = DateTime.Today;

        for (int i = 0; i < 42; i++)
        {
            int day;
            DateTime date;
            bool isCurrentMonth;

            if (i < firstDayOfWeek)
            {
                // 上月日期
                day = daysInPrevMonth - firstDayOfWeek + i + 1;
                date = new DateTime(year, month == 1 ? 12 : month - 1, day);
                if (month == 1) date = new DateTime(year - 1, 12, day);
                isCurrentMonth = false;
            }
            else if (i < firstDayOfWeek + daysInMonth)
            {
                // 当月日期
                day = i - firstDayOfWeek + 1;
                date = new DateTime(year, month, day);
                isCurrentMonth = true;
            }
            else
            {
                // 下月日期
                day = i - firstDayOfWeek - daysInMonth + 1;
                date = month == 12
                    ? new DateTime(year + 1, 1, day)
                    : new DateTime(year, month + 1, day);
                isCurrentMonth = false;
            }

            Days.Add(new CalendarDay
            {
                Date = date,
                IsToday = date.Date == today.Date,
                HasReminder = ReminderService.Instance.HasReminder(date),
                IsCurrentMonth = isCurrentMonth
            });
        }
    }

    /// <summary>添加新提醒</summary>
    private void AddReminder()
    {
        if (SelectedDay == null || string.IsNullOrWhiteSpace(NewReminderTitle)) return;

        // 解析时间
        TimeSpan time = TimeSpan.Parse("09:00");
        try { time = TimeSpan.Parse(NewReminderTime); } catch { }

        var reminder = new Reminder
        {
            Date = SelectedDay.Date,
            Title = NewReminderTitle,
            Content = "",
            RemindTime = time,
            IsCompleted = false
        };

        ReminderService.Instance.Add(reminder);
        NewReminderTitle = "";

        RefreshReminders();
        RefreshGrid();
    }

    /// <summary>刷新选中日期的提醒列表</summary>
    private void RefreshReminders()
    {
        SelectedDayReminders.Clear();
        if (SelectedDay != null)
        {
            foreach (var r in ReminderService.Instance.GetByDate(SelectedDay.Date))
                SelectedDayReminders.Add(r);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
