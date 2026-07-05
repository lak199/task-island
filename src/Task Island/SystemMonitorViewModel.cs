using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

#if WINDOWS
using System.Runtime.InteropServices;
#endif

namespace TaskIsland;

/// <summary>
/// M5 系统监控 ViewModel
/// · CPU 使用率（基于进程 CPU 时间近似计算）
/// · 内存占用率（GC.GetGCMemoryInfo）
/// · 网络上传/下载速度（NetworkInterface 轮询差值）
/// · 每 2 秒刷新一次
/// </summary>
public class SystemMonitorViewModel : INotifyPropertyChanged
{
#if WINDOWS
    // Windows 系统内存状态 API
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;       // 内存使用率百分比
        public ulong ullTotalPhys;      // 总物理内存（字节）
        public ulong ullAvailPhys;      // 可用物理内存（字节）
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
#endif

    // CPU
    private double _cpuUsage;
    private TimeSpan _lastTotalCpuTime;
    private DateTime _lastCpuCheck;

    // 内存
    private double _memoryUsage;
    private double _usedMemoryGB;
    private double _totalMemoryGB;

    // 网络
    private double _uploadSpeedKBps;
    private double _downloadSpeedKBps;
    private long _lastBytesSent;
    private long _lastBytesReceived;
    private DateTime _lastNetworkTime;

    // 颜色
    private string _cpuColor = "#4CAF50";
    private string _memoryColor = "#4CAF50";

    private CancellationTokenSource? _cts;

    /// <summary>CPU 使用率（0-100）</summary>
    public double CpuUsage
    {
        get => _cpuUsage;
        set { _cpuUsage = value; OnPropertyChanged(); UpdateCpuColor(); }
    }

    /// <summary>内存使用率（0-100）</summary>
    public double MemoryUsage
    {
        get => _memoryUsage;
        set { _memoryUsage = value; OnPropertyChanged(); UpdateMemoryColor(); }
    }

    /// <summary>已用内存（GB）</summary>
    public double UsedMemoryGB
    {
        get => _usedMemoryGB;
        set { _usedMemoryGB = value; OnPropertyChanged(); }
    }

    /// <summary>总内存（GB）</summary>
    public double TotalMemoryGB
    {
        get => _totalMemoryGB;
        set { _totalMemoryGB = value; OnPropertyChanged(); }
    }

    /// <summary>上传速度（KB/s）</summary>
    public double UploadSpeedKBps
    {
        get => _uploadSpeedKBps;
        set { _uploadSpeedKBps = value; OnPropertyChanged(); }
    }

    /// <summary>下载速度（KB/s）</summary>
    public double DownloadSpeedKBps
    {
        get => _downloadSpeedKBps;
        set { _downloadSpeedKBps = value; OnPropertyChanged(); }
    }

    /// <summary>CPU 进度条颜色</summary>
    public string CpuColor
    {
        get => _cpuColor;
        set { _cpuColor = value; OnPropertyChanged(); }
    }

    /// <summary>内存进度条颜色</summary>
    public string MemoryColor
    {
        get => _memoryColor;
        set { _memoryColor = value; OnPropertyChanged(); }
    }

    /// <summary>返回主菜单命令</summary>
    public ICommand BackCommand { get; }

    public SystemMonitorViewModel()
    {
        BackCommand = new RelayCommand(() => MainViewModel.Instance.RequestPage("home"));

        // 初始化内存总量
        var memInfo = GC.GetGCMemoryInfo();
        _totalMemoryGB = Math.Round(memInfo.TotalAvailableMemoryBytes / 1024.0 / 1024.0 / 1024.0, 1);
        TotalMemoryGB = _totalMemoryGB;

        // 初始化 CPU 基线
        _lastTotalCpuTime = Process.GetCurrentProcess().TotalProcessorTime;
        _lastCpuCheck = DateTime.Now;

        // 初始化网络基线
        UpdateNetworkBaseline();

        // 启动后台刷新
        StartRefreshLoop();
    }

    /// <summary>启动后台刷新循环（每 2 秒）</summary>
    private void StartRefreshLoop()
    {
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try { await RefreshAsync(); } catch { }
                await Task.Delay(2000, token);
            }
        }, token);
    }

    /// <summary>刷新所有数据</summary>
    private async Task RefreshAsync()
    {
        // P1-1 修复：使用系统级 CPU（GetSystemTimes）而非仅本进程 CPU
        double cpu = GetSystemCpuUsage();
        // 进程自身 CPU 保留作为辅助指标
        double procCpu = 0;
        try
        {
            var proc = Process.GetCurrentProcess();
            var currentCpuTime = proc.TotalProcessorTime;
            var now = DateTime.Now;
            var elapsed = (now - _lastCpuCheck).TotalSeconds;
            if (elapsed > 0)
            {
                var cpuUsed = (currentCpuTime - _lastTotalCpuTime).TotalSeconds;
                procCpu = (cpuUsed / elapsed / Environment.ProcessorCount) * 100;
            }
            _lastTotalCpuTime = currentCpuTime;
            _lastCpuCheck = now;
        }
        catch { }

        // 内存（使用 Windows API 获取真实系统内存）
        double memUsage = 0;
        double usedGB = 0;
#if WINDOWS
        try
        {
            var memStatus = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref memStatus))
            {
                memUsage = memStatus.dwMemoryLoad;
                usedGB = Math.Round((memStatus.ullTotalPhys - memStatus.ullAvailPhys) / 1024.0 / 1024.0 / 1024.0, 2);
            }
        }
        catch { }
#else
        // 非 Windows 平台回退到 GC 堆内存
        var memInfo = GC.GetGCMemoryInfo();
        var usedBytes = memInfo.HeapSizeBytes;
        var totalBytes = memInfo.TotalAvailableMemoryBytes;
        memUsage = totalBytes > 0 ? (double)usedBytes / totalBytes * 100 : 0;
        usedGB = Math.Round(usedBytes / 1024.0 / 1024.0 / 1024.0, 2);
#endif

        // 网络
        double uploadKBps = 0, downloadKBps = 0;
        try
        {
            var now = DateTime.Now;
            long totalSent = 0, totalReceived = 0;

            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                var stats = nic.GetIPv4Statistics();
                totalSent += stats.BytesSent;
                totalReceived += stats.BytesReceived;
            }

            if (_lastNetworkTime != default)
            {
                var elapsed = (now - _lastNetworkTime).TotalSeconds;
                if (elapsed > 0)
                {
                    uploadKBps = Math.Round((totalSent - _lastBytesSent) / 1024.0 / elapsed, 1);
                    downloadKBps = Math.Round((totalReceived - _lastBytesReceived) / 1024.0 / elapsed, 1);
                }
            }

            _lastBytesSent = totalSent;
            _lastBytesReceived = totalReceived;
            _lastNetworkTime = now;
        }
        catch { }

        // 更新 UI（回到 UI 线程）
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            CpuUsage = Math.Round(Math.Max(0, Math.Min(100, cpu)), 1);
            MemoryUsage = Math.Round(Math.Max(0, Math.Min(100, memUsage)), 1);
            UsedMemoryGB = usedGB;
            UploadSpeedKBps = Math.Max(0, uploadKBps);
            DownloadSpeedKBps = Math.Max(0, downloadKBps);
        });
    }

    /// <summary>初始化网络基线</summary>
    private void UpdateNetworkBaseline()
    {
        try
        {
            long totalSent = 0, totalReceived = 0;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                var stats = nic.GetIPv4Statistics();
                totalSent += stats.BytesSent;
                totalReceived += stats.BytesReceived;
            }
            _lastBytesSent = totalSent;
            _lastBytesReceived = totalReceived;
            _lastNetworkTime = DateTime.Now;
        }
        catch { }
    }

    /// <summary>根据 CPU 使用率更新颜色</summary>
    private void UpdateCpuColor()
    {
        CpuColor = _cpuUsage switch
        {
            < 50 => "#4CAF50",  // 绿
            < 80 => "#FFC107",  // 黄
            _ => "#F44336"       // 红
        };
    }

    /// <summary>根据内存使用率更新颜色</summary>
    private void UpdateMemoryColor()
    {
        MemoryColor = _memoryUsage switch
        {
            < 50 => "#4CAF50",
            < 80 => "#FFC107",
            _ => "#F44336"
        };
    }

    /// <summary>停止刷新（页面离开时调用）</summary>
    public void Stop()
    {
        _cts?.Cancel();
    }

    // ═══ P1-1 修复：使用 Win32 GetSystemTimes 获取真实系统级 CPU 使用率 ═══

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(
        out System.Runtime.InteropServices.ComTypes.FILETIME lpIdleTime,
        out System.Runtime.InteropServices.ComTypes.FILETIME lpKernelTime,
        out System.Runtime.InteropServices.ComTypes.FILETIME lpUserTime);

    private static long _lastSysIdle;
    private static long _lastSysKernel;
    private static long _lastSysUser;
    private static DateTime _lastSysCheck = DateTime.MinValue;

    /// <summary>获取系统级 CPU 使用率（百分比，0~100）</summary>
    private static double GetSystemCpuUsage()
    {
        try
        {
            if (!GetSystemTimes(out var idle, out var kernel, out var user))
                return 0;

            long idleTime = ((long)idle.dwHighDateTime << 32) | (uint)idle.dwLowDateTime;
            long kernelTime = ((long)kernel.dwHighDateTime << 32) | (uint)kernel.dwLowDateTime;
            long userTime = ((long)user.dwHighDateTime << 32) | (uint)user.dwLowDateTime;

            var now = DateTime.UtcNow;
            if (_lastSysCheck == DateTime.MinValue)
            {
                _lastSysIdle = idleTime;
                _lastSysKernel = kernelTime;
                _lastSysUser = userTime;
                _lastSysCheck = now;
                return 0;
            }

            long dIdle = idleTime - _lastSysIdle;
            long dKernel = kernelTime - _lastSysKernel;
            long dUser = userTime - _lastSysUser;
            long dTotal = dKernel + dUser;
            _lastSysIdle = idleTime;
            _lastSysKernel = kernelTime;
            _lastSysUser = userTime;
            _lastSysCheck = now;

            if (dTotal <= 0) return 0;
            return Math.Clamp((1.0 - (double)dIdle / dTotal) * 100, 0, 100);
        }
        catch
        {
            return 0;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
