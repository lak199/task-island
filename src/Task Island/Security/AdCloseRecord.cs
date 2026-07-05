using System;

namespace TaskIsland;

/// <summary>
/// 广告拦截记录（V36）
/// · 记录一次"被自动关闭的窗口"信息
/// · 仅保留最近 30 条（按时间倒序）
/// · 用于"广告拦截"子页面展示给用户查看
/// </summary>
public class AdCloseRecord
{
    /// <summary>被关闭的窗口标题</summary>
    public string WindowTitle { get; set; } = "";

    /// <summary>所属进程名（用于诊断）</summary>
    public string ProcessName { get; set; } = "";

    /// <summary>关闭时间</summary>
    public DateTime ClosedAt { get; set; } = DateTime.Now;

    /// <summary>显示用的相对时间（"刚刚"/"5 分钟前"/"2 小时前"）</summary>
    public string RelativeTime
    {
        get
        {
            var span = DateTime.Now - ClosedAt;
            if (span.TotalSeconds < 30) return "刚刚";
            if (span.TotalMinutes < 1) return $"{(int)span.TotalSeconds} 秒前";
            if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} 分钟前";
            if (span.TotalDays < 1) return $"{(int)span.TotalHours} 小时前";
            return ClosedAt.ToString("MM-dd HH:mm");
        }
    }
}
