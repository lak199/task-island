using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// M3 日程提醒卡片
/// · 到点弹出在屏幕右下角
/// · 5 秒后自动消失
/// · 磨砂材质风格
/// </summary>
public partial class ReminderCardWindow : Window
{
    public ReminderCardWindow()
    {
        InitializeComponent();

        if (RootAcrylic.Material is ExperimentalAcrylicMaterial m)
            AcrylicHelper.ApplyFromSettings(m);
        AcrylicHelper.Changed += () => Dispatcher.UIThread.Post(() =>
        {
            if (RootAcrylic.Material is ExperimentalAcrylicMaterial mm)
                AcrylicHelper.ApplyFromSettings(mm);
        });
    }

    /// <summary>设置提醒内容</summary>
    public void SetReminder(Reminder reminder)
    {
        TitleText.Text = reminder.Title;
        TimeText.Text = $"{reminder.Date:MM月dd日} {reminder.RemindTime:hh\\:mm}";
    }

    /// <summary>在屏幕右下角显示提醒卡片，5 秒后自动关闭</summary>
    public static async Task ShowAsync(Reminder reminder)
    {
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var card = new ReminderCardWindow();
            card.SetReminder(reminder);

            // 定位到屏幕右下角
            var screen = card.Screens.Primary;
            if (screen != null)
            {
                card.Position = new PixelPoint(
                    (int)(screen.WorkingArea.X + screen.WorkingArea.Width - card.Width - 20),
                    (int)(screen.WorkingArea.Y + screen.WorkingArea.Height - card.Height - 20));
            }

            card.Show();

            // 5 秒后关闭
            await Task.Delay(5000);
            card.Close();
        });
    }
}
