using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace TaskIsland;

/// <summary>
/// 统一后台调度器（V36）
/// · 单例服务，用单个 PeriodicTimer 250ms 唤醒一次，统一调度所有后台任务
/// · 减少 Timer 数量，降低 CPU 占用（替代各服务自带的 DispatcherTimer）
/// · 任务表：每项含名称、间隔、Tick 委托、下次执行时间
/// · 异常隔离：单个任务异常不影响其他任务和调度器本身
/// · 已注册任务：DownloadProgress（500ms）、DiskCleanupCheck（按用户设置）
/// </summary>
public class UnifiedBackgroundScheduler : IDisposable
{
    /// <summary>单例实例</summary>
    public static UnifiedBackgroundScheduler Instance { get; } = new();

    /// <summary>调度器唤醒周期（毫秒）</summary>
    private const int WakeupIntervalMs = 250;

    /// <summary>已注册任务列表（线程安全访问）</summary>
    private readonly List<ScheduledTask> _tasks = new();
    private readonly object _lock = new();

    private CancellationTokenSource? _cts;
    private Task? _runner;
    private bool _disposed;

    /// <summary>单个调度任务的内部表示</summary>
    private class ScheduledTask
    {
        public string Name { get; set; } = "";
        public int IntervalMs { get; set; }
        public Func<CancellationToken, Task<bool>> Tick { get; set; } = _ => Task.FromResult(true);
        public DateTime NextRunAt { get; set; } = DateTime.UtcNow;
    }

    private UnifiedBackgroundScheduler() { }

    /// <summary>注册一个后台任务（同名任务会覆盖之前的注册，实现幂等）</summary>
    /// <param name="name">任务名（全局唯一）</param>
    /// <param name="intervalMs">执行间隔（毫秒）</param>
    /// <param name="tick">执行逻辑，返回 true 继续调度，false 暂停</param>
    public void Register(string name, int intervalMs, Func<CancellationToken, Task<bool>> tick)
    {
        if (string.IsNullOrEmpty(name)) return;
        if (intervalMs < 100) intervalMs = 100;  // 最低 100ms 间隔，防止过于频繁

        lock (_lock)
        {
            // 幂等：先移除同名旧任务
            _tasks.RemoveAll(t => t.Name == name);
            _tasks.Add(new ScheduledTask
            {
                Name = name,
                IntervalMs = intervalMs,
                Tick = tick,
                NextRunAt = DateTime.UtcNow,
            });
        }
        Console.WriteLine($"[Scheduler] 注册：{name}（间隔 {intervalMs}ms）");
    }

    /// <summary>取消注册一个任务</summary>
    public void Unregister(string name)
    {
        lock (_lock)
        {
            _tasks.RemoveAll(t => t.Name == name);
        }
        Console.WriteLine($"[Scheduler] 取消注册：{name}");
    }

    /// <summary>启动调度器</summary>
    public void Start()
    {
        if (_runner != null) return;
        _cts = new CancellationTokenSource();
        _runner = Task.Run(() => RunAsync(_cts.Token));
        Console.WriteLine($"[Scheduler] 已启动（唤醒周期 {WakeupIntervalMs}ms）");
    }

    /// <summary>停止调度器</summary>
    public void Stop()
    {
        if (_cts == null) return;
        try { _cts.Cancel(); } catch { }
        _cts = null;
        _runner = null;
        Console.WriteLine("[Scheduler] 已停止");
    }

    /// <summary>主循环：每 250ms 唤醒一次，分发到期的任务</summary>
    private async Task RunAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(WakeupIntervalMs));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                DispatchDueTasks(ct);
            }
        }
        catch (OperationCanceledException)
        {
            // 正常停止路径
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Scheduler] 主循环异常：{ex.Message}");
        }
    }

    /// <summary>取出所有到期任务并执行</summary>
    private void DispatchDueTasks(CancellationToken ct)
    {
        List<ScheduledTask> dueTasks;
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            dueTasks = _tasks.Where(t => t.NextRunAt <= now).ToList();
            // 立即更新下次执行时间（即使 Tick 异常也不影响后续调度）
            foreach (var t in dueTasks)
            {
                t.NextRunAt = now.AddMilliseconds(t.IntervalMs);
            }
        }

        foreach (var task in dueTasks)
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                // 同步等待单个 Tick 完成后才执行下一个，避免任务堆积
                var keepRunning = task.Tick(ct).GetAwaiter().GetResult();
                if (!keepRunning)
                {
                    Unregister(task.Name);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Scheduler] {task.Name} Tick 异常：{ex.Message}");
            }
        }
    }

    /// <summary>当前已注册任务数（用于诊断）</summary>
    public int RegisteredCount
    {
        get { lock (_lock) return _tasks.Count; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
