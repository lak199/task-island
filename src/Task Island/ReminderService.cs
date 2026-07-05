using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace TaskIsland;

/// <summary>
/// 日程提醒数据模型
/// </summary>
public class Reminder
{
    /// <summary>提醒日期</summary>
    public DateTime Date { get; set; }

    /// <summary>标题</summary>
    public string Title { get; set; } = "";

    /// <summary>内容</summary>
    public string Content { get; set; } = "";

    /// <summary>提醒时间</summary>
    public TimeSpan RemindTime { get; set; }

    /// <summary>是否已完成</summary>
    public bool IsCompleted { get; set; }

    /// <summary>P1-20 修复：是否已触发过弹窗（避免同一时段重复弹窗）</summary>
    public bool IsTriggered { get; set; }
}

/// <summary>
/// M3 日程提醒服务
/// · 存储到本地 reminders.json
/// · 提供增删查改
/// · 到点触发提醒事件
/// </summary>
public class ReminderService
{
    public static ReminderService Instance { get; } = new();

    private static readonly string DataPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TaskIsland", "reminders.json");

    private List<Reminder> _reminders = new();

    /// <summary>所有提醒列表</summary>
    public IReadOnlyList<Reminder> All => _reminders;

    /// <summary>到点提醒事件</summary>
    public event Action<Reminder>? ReminderTriggered;

    private ReminderService()
    {
        Load();
        _ = StartCheckLoopAsync();
    }

    /// <summary>加载本地数据</summary>
    private void Load()
    {
        try
        {
            if (File.Exists(DataPath))
            {
                var json = File.ReadAllText(DataPath);
                _reminders = JsonSerializer.Deserialize<List<Reminder>>(json) ?? new();
            }
        }
        catch { _reminders = new(); }
    }

    /// <summary>保存到本地</summary>
    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DataPath)!);
            var json = JsonSerializer.Serialize(_reminders, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(DataPath, json);
        }
        catch { }
    }

    /// <summary>添加提醒</summary>
    public void Add(Reminder r)
    {
        _reminders.Add(r);
        Save();
    }

    /// <summary>删除提醒</summary>
    public void Remove(Reminder r)
    {
        _reminders.Remove(r);
        Save();
    }

    /// <summary>获取指定日期的提醒</summary>
    public List<Reminder> GetByDate(DateTime date)
    {
        return _reminders.FindAll(r => r.Date.Date == date.Date);
    }

    /// <summary>判断指定日期是否有提醒</summary>
    public bool HasReminder(DateTime date)
    {
        return _reminders.Exists(r => r.Date.Date == date.Date);
    }

    /// <summary>后台轮询：检查到点提醒（P1-20 修复：已触发的提醒标记为 Triggered，避免重复弹窗）</summary>
    private async System.Threading.Tasks.Task StartCheckLoopAsync()
    {
        while (true)
        {
            await System.Threading.Tasks.Task.Delay(10000); // 每 10 秒检查一次

            var now = DateTime.Now;
            foreach (var r in _reminders)
            {
                // P1-20 修复：跳过已完成或已触发的提醒
                if (r.IsCompleted || r.IsTriggered) continue;

                // 检查是否到了提醒时间（日期 + 时间匹配，精度 1 分钟）
                var remindAt = r.Date.Date + r.RemindTime;
                if (now >= remindAt && now < remindAt.AddMinutes(1))
                {
                    // P1-20 修复：标记为已触发，避免同一分钟内重复弹窗
                    r.IsTriggered = true;
                    try { ReminderTriggered?.Invoke(r); } catch { }
                }
                // P1-20 修复：跨时段触发（如 5:00 时应用未运行，5:30 才启动，则补触发）
                else if (r.Date.Date < now.Date || (r.Date.Date == now.Date && now.TimeOfDay > r.RemindTime + TimeSpan.FromMinutes(1)))
                {
                    if (!r.IsTriggered && !r.IsCompleted)
                    {
                        r.IsTriggered = true;
                        try { ReminderTriggered?.Invoke(r); } catch { }
                    }
                }
            }
        }
    }
}
