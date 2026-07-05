using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TaskIsland;

/// <summary>
/// 下载历史记录服务
/// · 持久化已完成的下载项（最近 50 条）到本地 JSON
/// · 用于"下载列表"弹窗的"历史"标签（V1 暂用单一列表）
/// · 线程安全（基于 List + lock）
/// </summary>
public class DownloadHistoryService
{
    public static DownloadHistoryService Instance { get; } = new();

    private const int MaxRecords = 50;

    private static readonly string DataPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TaskIsland",
        "download_history.json");

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly List<DownloadItem> _history = new();
    private readonly object _lock = new();

    private DownloadHistoryService()
    {
        Load();
    }

    /// <summary>历史记录变更事件</summary>
    public event Action? HistoryChanged;

    /// <summary>添加一条已完成下载</summary>
    public void MarkCompleted(DownloadItem item)
    {
        lock (_lock)
        {
            _history.Insert(0, item);  // 最新的在前面
            // 限制最大数量
            while (_history.Count > MaxRecords)
            {
                _history.RemoveAt(_history.Count - 1);
            }
            Save();
        }
        HistoryChanged?.Invoke();
    }

    /// <summary>获取历史记录（最新在前）</summary>
    public IReadOnlyList<DownloadItem> GetRecent(int n = 50)
    {
        lock (_lock)
        {
            return _history.Take(n).ToList();
        }
    }

    /// <summary>清空历史</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _history.Clear();
            Save();
        }
        HistoryChanged?.Invoke();
    }

    // ═══ 持久化 ═══

    private void Load()
    {
        try
        {
            if (!File.Exists(DataPath)) return;
            var json = File.ReadAllText(DataPath);
            var items = JsonSerializer.Deserialize<List<DownloadItem>>(json);
            if (items != null)
            {
                lock (_lock)
                {
                    _history.Clear();
                    _history.AddRange(items);
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DownloadHistory] 加载历史失败：{ex.Message}");
        }
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(DataPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(_history, JsonOpts);
            File.WriteAllText(DataPath, json);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DownloadHistory] 保存历史失败：{ex.Message}");
        }
    }
}
