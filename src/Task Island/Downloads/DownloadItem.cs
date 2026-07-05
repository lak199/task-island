using System;

namespace TaskIsland;

/// <summary>
/// 下载任务状态枚举
/// </summary>
public enum DownloadStatus
{
    /// <summary>正在下载（检测到临时文件并持续更新进度）</summary>
    Downloading,

    /// <summary>下载完成（临时文件已消失，真实文件已生成）</summary>
    Completed,

    /// <summary>下载失败（临时文件被杀毒清理、磁盘满等）</summary>
    Failed,

    /// <summary>用户取消</summary>
    Cancelled,

    /// <summary>已被移除（用于 UI 收回）</summary>
    Removed,
}

/// <summary>
/// 单个下载任务的数据模型
/// · 表示一个正在被监控的下载项
/// · 字段设计为简单的 POCO（不参与 JSON 持久化，仅运行时使用）
/// · 完成态会写入 DownloadHistoryService
/// </summary>
public class DownloadItem
{
    /// <summary>唯一 ID（GUID，用于区分多个并发下载）</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>临时文件完整路径（含 .crdownload 等扩展名）</summary>
    public string TempPath { get; set; } = "";

    /// <summary>原始文件名（含临时扩展名，如 "video.mp4.crdownload"）</summary>
    public string FileName { get; set; } = "";

    /// <summary>最终文件路径（完成后填充）</summary>
    public string? FinalPath { get; set; }

    /// <summary>应用名（如 "Microsoft Edge"）</summary>
    public string AppName { get; set; } = "未知应用";

    /// <summary>应用图标路径（PNG/ICO 路径，用于紧凑态显示）</summary>
    public string? AppIconPath { get; set; }

    /// <summary>应用进程 ID</summary>
    public int ProcessId { get; set; }

    /// <summary>已接收字节数</summary>
    public long BytesReceived { get; set; }

    /// <summary>总字节数（0 表示未知，部分下载器无 Content-Length）</summary>
    public long TotalBytes { get; set; }

    /// <summary>下载进度（0.0 ~ 1.0）</summary>
    public double Progress => TotalBytes > 0 ? Math.Min(1.0, (double)BytesReceived / TotalBytes) : 0;

    /// <summary>下载状态</summary>
    public DownloadStatus Status { get; set; } = DownloadStatus.Downloading;

    /// <summary>开始时间</summary>
    public DateTime StartedAt { get; set; } = DateTime.Now;

    /// <summary>完成时间（仅 Completed 状态有效）</summary>
    public DateTime? CompletedAt { get; set; }

    /// <summary>格式化显示的文件名（去掉临时扩展名）</summary>
    public string DisplayName
    {
        get
        {
            if (string.IsNullOrEmpty(FileName)) return "未知文件";
            // 去掉常见的临时扩展名
            var name = FileName;
            foreach (var ext in new[] { ".crdownload", ".part", ".td", ".xltd", ".tmp", ".downloading" })
            {
                if (name.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                {
                    name = name[..^ext.Length];
                    break;
                }
            }
            // 去掉数字后缀（如 .0 .1 .2）
            int dotIdx = name.LastIndexOf('.');
            if (dotIdx > 0 && dotIdx < name.Length - 1 && char.IsDigit(name[dotIdx + 1]))
            {
                name = name[..dotIdx];
            }
            return name;
        }
    }

    /// <summary>格式化的进度文本（如 "45%"）</summary>
    public string ProgressText
    {
        get
        {
            if (Status == DownloadStatus.Completed) return "完成";
            if (TotalBytes > 0) return $"{(int)(Progress * 100)}%";
            // 未知总大小时显示已下载量
            return FormatBytes(BytesReceived);
        }
    }

    /// <summary>格式化字节数为可读字符串</summary>
    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / 1024.0 / 1024.0:F1} MB";
        return $"{bytes / 1024.0 / 1024.0 / 1024.0:F2} GB";
    }
}
