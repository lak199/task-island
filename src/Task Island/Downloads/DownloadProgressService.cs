using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// 多应用下载进度监控服务（功能一核心）
/// · 通过 FileSystemWatcher + 周期性轮询检测下载任务
/// · 识别临时扩展名（.crdownload/.part/.td/.xltd/.tmp 等）
/// · 通过进程匹配确定下载应用
/// · 提供 ItemAdded/Updated/Completed/Removed 事件供 UI 订阅
///
/// · 默认扫描间隔 500ms
/// · 支持单实例（Singleton）
/// · 完全异步（TickAsync 由 UnifiedBackgroundScheduler 驱动）
/// </summary>
public class DownloadProgressService : IDisposable
{
    public static DownloadProgressService Instance { get; } = new();

    // ═══ 状态字段 ═══

    /// <summary>当前正在监控的下载项（Key = 临时文件路径）</summary>
    private readonly ConcurrentDictionary<string, DownloadItem> _items = new();

    /// <summary>已知下载器进程名（用于快速过滤候选进程）</summary>
    private static readonly HashSet<string> DownloaderProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi",
        "thunder", "QQDownload", "BitTorrent", "utorrent", "qbittorrent",
        "IDMan", "fdm", "EagleGet", "FreeDownloadManager"
    };

    /// <summary>临时扩展名集合（不区分大小写）</summary>
    private static readonly HashSet<string> TempExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".crdownload",  // Chrome / Edge
        ".part",        // Firefox
        ".td",          // 迅雷
        ".xltd",        // QQ 旋风
        ".tmp",         // 通用
        ".downloading", // 部分下载器
        ".0", ".1", ".2", ".3", ".4",  // 数字后缀（多线程分块下载）
    };

    /// <summary>扫描间隔（由 UnifiedBackgroundScheduler 决定，TickAsync 内部使用此值做节流）</summary>
    public const int TickIntervalMs = 500;

    private bool _disposed;

    // ═══ 事件 ═══

    /// <summary>新增下载项时触发（在 UI 线程触发）</summary>
    public event Action<DownloadItem>? ItemAdded;

    /// <summary>下载进度更新时触发（在 UI 线程触发）</summary>
    public event Action<DownloadItem>? ItemUpdated;

    /// <summary>下载完成时触发（在 UI 线程触发）</summary>
    public event Action<DownloadItem>? ItemCompleted;

    /// <summary>下载被取消/失败时触发（在 UI 线程触发）</summary>
    public event Action<DownloadItem>? ItemRemoved;

    // ═══ 对外 API ═══

    /// <summary>当前活跃下载项快照（线程安全）</summary>
    public IReadOnlyList<DownloadItem> ActiveItems => _items.Values.ToList();

    /// <summary>是否有正在下载的任务</summary>
    public bool HasActiveDownloads => !_items.IsEmpty;

    /// <summary>当前活跃下载数量</summary>
    public int ActiveCount => _items.Count;

    /// <summary>获取当前主显示项（单下载时显示该项；多下载时返回 null，由 UI 弹出列表）</summary>
    public DownloadItem? GetPrimaryItem()
    {
        if (_items.IsEmpty) return null;
        // 多个时返回 null → UI 显示"列表入口"图标
        if (_items.Count > 1) return null;
        return _items.Values.FirstOrDefault();
    }

    // ═══ 启动/停止 ═══

    private DownloadProgressService()
    {
        Console.WriteLine("[DownloadProgress] 多应用下载监控服务已初始化");
    }

    /// <summary>启动服务（订阅 UnifiedBackgroundScheduler 后会自动 Tick）</summary>
    public void Start()
    {
        Console.WriteLine("[DownloadProgress] 下载监控服务已启动（Tick 间隔 500ms）");
        // Tick 由 UnifiedBackgroundScheduler 驱动，本方法仅做日志
    }

    /// <summary>停止服务（清理所有监控项）</summary>
    public void Stop()
    {
        _items.Clear();
        Console.WriteLine("[DownloadProgress] 下载监控服务已停止");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }

    // ═══ 核心 Tick 循环（由 UnifiedBackgroundScheduler 调用） ═══

    /// <summary>
    /// 周期性扫描所有下载目录
    /// · 由 UnifiedBackgroundScheduler 每 500ms 调用一次
    /// · 包含：发现新下载 + 更新进度 + 检测完成
    /// </summary>
    public async Task<bool> TickAsync(CancellationToken ct)
    {
        if (_disposed) return true;

        try
        {
            var watchDirs = DownloadPathProvider.GetWatchDirectories(
                SettingsService.Instance.Settings.DownloadWatchPaths);

            foreach (var dir in watchDirs)
            {
                if (ct.IsCancellationRequested) break;
                if (!Directory.Exists(dir)) continue;

                await ScanDirectoryAsync(dir, ct);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DownloadProgress] Tick 异常：{ex.Message}");
        }

        return true;  // 继续下次 Tick
    }

    /// <summary>扫描单个目录</summary>
    private async Task ScanDirectoryAsync(string dir, CancellationToken ct)
    {
        // 1) 查找所有临时文件（TopDirectoryOnly，避免递归到子目录）
        List<string> tempFiles;
        try
        {
            tempFiles = Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly)
                .Where(f => TempExtensions.Contains(Path.GetExtension(f)))
                .ToList();
        }
        catch (Exception ex)
        {
            // 目录无权限访问 → 静默跳过
            Console.WriteLine($"[DownloadProgress] 枚举目录失败（{dir}）：{ex.Message}");
            return;
        }

        // 2) 处理每个临时文件
        foreach (var tempPath in tempFiles)
        {
            if (ct.IsCancellationRequested) break;

            if (_items.TryGetValue(tempPath, out var existing))
            {
                // 已有记录 → 更新进度
                await UpdateProgressAsync(existing, ct);
            }
            else
            {
                // 新文件 → 创建 DownloadItem
                var item = await CreateItemAsync(tempPath, ct);
                if (item != null)
                {
                    _items[tempPath] = item;
                    // 异步触发 UI 事件
                    Dispatcher.UIThread.Post(() => ItemAdded?.Invoke(item), DispatcherPriority.Background);
                }
            }
        }

        // 3) 检测已完成的下载（临时文件消失 + 真实文件出现）
        var toRemove = new List<string>();
        foreach (var kv in _items)
        {
            if (ct.IsCancellationRequested) break;

            var tempPath = kv.Key;
            if (File.Exists(tempPath)) continue;  // 仍在下载

            var item = kv.Value;
            var finalPath = FindFinalFile(dir, item.FileName);

            if (finalPath != null && File.Exists(finalPath))
            {
                // 完成
                item.Status = DownloadStatus.Completed;
                item.FinalPath = finalPath;
                item.BytesReceived = new FileInfo(finalPath).Length;
                item.CompletedAt = DateTime.Now;
                DownloadHistoryService.Instance.MarkCompleted(item);
                toRemove.Add(tempPath);
                Dispatcher.UIThread.Post(() => ItemCompleted?.Invoke(item), DispatcherPriority.Background);
            }
            else
            {
                // 取消/失败
                item.Status = DownloadStatus.Cancelled;
                toRemove.Add(tempPath);
                Dispatcher.UIThread.Post(() => ItemRemoved?.Invoke(item), DispatcherPriority.Background);
            }
        }

        foreach (var key in toRemove) _items.TryRemove(key, out _);
    }

    // ═══ 单个文件处理 ═══

    /// <summary>创建新下载项</summary>
    private async Task<DownloadItem?> CreateItemAsync(string tempPath, CancellationToken ct)
    {
        try
        {
            var fi = new FileInfo(tempPath);
            if (!fi.Exists) return null;

            var item = new DownloadItem
            {
                TempPath = tempPath,
                FileName = fi.Name,
                BytesReceived = fi.Length,
                TotalBytes = 0,  // 初始未知，后续更新
                StartedAt = DateTime.Now,
            };

            // 解析下载应用（通过进程）
            ResolveOwningProcess(item, tempPath);

            return item;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>更新下载进度</summary>
    private async Task UpdateProgressAsync(DownloadItem item, CancellationToken ct)
    {
        try
        {
            if (!File.Exists(item.TempPath))
            {
                // 临时文件已消失 → 会在下次扫描时由"完成检测"处理
                return;
            }

            var newSize = new FileInfo(item.TempPath).Length;
            if (newSize == item.BytesReceived) return;  // 无变化

            var oldProgress = item.Progress;
            item.BytesReceived = newSize;

            // 触发进度更新事件
            Dispatcher.UIThread.Post(() => ItemUpdated?.Invoke(item), DispatcherPriority.Background);
        }
        catch
        {
            // 静默
        }
    }

    /// <summary>解析哪个进程在下载此文件</summary>
    private void ResolveOwningProcess(DownloadItem item, string filePath)
    {
        try
        {
            // 简化版：通过当前正在运行的下载器进程名启发式识别
            // （不做句柄级匹配，避免 Restart Manager 复杂度）
            var processes = Process.GetProcesses()
                .Where(p => DownloaderProcessNames.Contains(p.ProcessName))
                .OrderByDescending(p => p.StartTime)
                .ToList();

            // 取最近启动的下载器作为"该文件所属应用"
            var proc = processes.FirstOrDefault();
            if (proc != null)
            {
                item.AppName = GetFriendlyProcessName(proc.ProcessName);
                item.ProcessId = proc.Id;
                item.AppIconPath = DownloadIconResolver.GetIconPathForProcess(proc.Id);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DownloadProgress] 解析进程失败：{ex.Message}");
        }
    }

    /// <summary>将进程名转为友好显示名</summary>
    private static string GetFriendlyProcessName(string processName) => processName.ToLowerInvariant() switch
    {
        "chrome" => "Google Chrome",
        "msedge" => "Microsoft Edge",
        "firefox" => "Mozilla Firefox",
        "brave" => "Brave",
        "opera" => "Opera",
        "vivaldi" => "Vivaldi",
        "thunder" => "迅雷",
        "qqdownload" => "QQ 旋风",
        "bittorrent" => "BitTorrent",
        "utorrent" => "uTorrent",
        "qbittorrent" => "qBittorrent",
        "idman" => "Internet Download Manager",
        "fdm" => "Free Download Manager",
        "eagleget" => "EagleGet",
        "freedownloadmanager" => "Free Download Manager",
        _ => processName,
    };

    /// <summary>查找与临时文件对应的最终文件</summary>
    private string? FindFinalFile(string dir, string tempFileName)
    {
        try
        {
            // 临时文件名规则：<原文件名>.<临时扩展名>，完成后临时扩展名被去掉
            // 例：video.mp4.crdownload → video.mp4
            var originalName = tempFileName;
            foreach (var ext in TempExtensions)
            {
                if (originalName.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                {
                    originalName = originalName[..^ext.Length];
                    break;
                }
            }
            // 数字后缀
            int dotIdx = originalName.LastIndexOf('.');
            if (dotIdx > 0 && dotIdx < originalName.Length - 1 && char.IsDigit(originalName[dotIdx + 1]))
            {
                originalName = originalName[..dotIdx];
            }

            var finalPath = Path.Combine(dir, originalName);
            return File.Exists(finalPath) ? finalPath : null;
        }
        catch
        {
            return null;
        }
    }
}
