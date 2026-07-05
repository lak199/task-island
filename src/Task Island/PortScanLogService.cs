using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace TaskIsland;

/// <summary>
/// 端口扫描日志服务（V17 新增）
/// · 存储最近的端口扫描告警记录，供"查看详情"按钮展示
/// · 线程安全的环形缓冲，最多保留 50 条
/// </summary>
public class PortScanLogService
{
    public static PortScanLogService Instance { get; } = new();

    private readonly ConcurrentQueue<PortScanLogEntry> _logs = new();
    private const int MaxLogs = 50;

    private PortScanLogService() { }

    /// <summary>添加一条扫描告警日志</summary>
    public void AddLog(string remoteIp, int portCount, string scanType, DateTime time, List<int> ports)
    {
        var entry = new PortScanLogEntry
        {
            RemoteIp = remoteIp,
            PortCount = portCount,
            ScanType = scanType,
            Time = time,
            ScannedPorts = ports.Take(20).ToList() // 最多记录 20 个端口
        };

        // V38：附加 Kali 工具识别结果（如果有）
        try
        {
            var fp = PortScanDetector.Instance.GetKaliToolFingerprint(remoteIp);
            if (fp != null && fp.DetectedTools.Count > 0)
            {
                entry.DetectedTools = new HashSet<PortScanDetector.KaliToolType>(fp.DetectedTools);
                entry.DetectedToolsList = fp.DetectedTools
                    .Select(t => PortScanDetector.GetKaliToolDisplayName(t))
                    .ToList();
            }
        }
        catch { /* 静默失败 */ }

        _logs.Enqueue(entry);

        // 保持队列大小
        while (_logs.Count > MaxLogs && _logs.TryDequeue(out _)) { }
    }

    /// <summary>最近 N 条记录（V36：供 SecurityCenterView 卡片直接读取）</summary>
    public IReadOnlyList<PortScanLogEntry> RecentRecords
    {
        get
        {
            // ConcurrentQueue 没有 Reverse，这里通过 ToArray 复制后反向
            return _logs.ToArray().Reverse().ToList();
        }
    }

    /// <summary>获取最近的扫描日志（按时间倒序）</summary>
    public List<PortScanLogEntry> GetRecentLogs(int count = 10)
    {
        return _logs.Reverse().Take(count).ToList();
    }

    /// <summary>获取最近一条日志</summary>
    public PortScanLogEntry? GetLatestLog()
    {
        return _logs.Reverse().FirstOrDefault();
    }

    /// <summary>清空所有日志</summary>
    public void Clear()
    {
        while (_logs.TryDequeue(out _)) { }
    }
}

/// <summary>端口扫描日志条目</summary>
public class PortScanLogEntry
{
    /// <summary>扫描源 IP</summary>
    public string RemoteIp { get; set; } = "";

    /// <summary>扫描的端口数</summary>
    public int PortCount { get; set; }

    /// <summary>扫描类型（SYN 半开扫描 / 连接扫描）</summary>
    public string ScanType { get; set; } = "";

    /// <summary>检测时间</summary>
    public DateTime Time { get; set; }

    /// <summary>被扫描的端口列表</summary>
    public List<int> ScannedPorts { get; set; } = new();

    /// <summary>V38：已识别的 Kali 工具集合（同一攻击可识别出多个工具）</summary>
    public HashSet<PortScanDetector.KaliToolType> DetectedTools { get; set; } = new();

    /// <summary>V38：已识别工具的中文显示名列表（便于 UI 直接显示）</summary>
    public List<string> DetectedToolsList { get; set; } = new();

    /// <summary>格式化为可读文本（供"查看详情"展示）</summary>
    public string ToDetailText()
    {
        var portsText = ScannedPorts.Count > 0
            ? string.Join(", ", ScannedPorts)
            : "（未记录）";

        var toolsText = DetectedToolsList.Count > 0
            ? string.Join("、", DetectedToolsList)
            : "未识别具体工具（通用扫描器）";

        return $"检测时间：{Time:yyyy-MM-dd HH:mm:ss}\n" +
               $"扫描来源：{RemoteIp}\n" +
               $"扫描类型：{ScanType}\n" +
               $"扫描端口数：{PortCount}\n" +
               $"被扫描的端口：{portsText}\n" +
               $"识别出的工具：{toolsText}\n" +
               $"\n说明：{toolsText}等Kali安全工具在短时间内探测了大量端口。任务岛已自动识别工具类型并记录此行为，已自动拦截该源 IP 1 小时。";
    }
}
