using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// M8 设置中心 ViewModel
/// · 绑定 4 个设置项
/// · 设置变更时自动保存并应用
/// </summary>
public class SettingsViewModel : INotifyPropertyChanged
{
    private readonly SettingsService _service = SettingsService.Instance;

    // V28：玻璃态透明度滑块防抖 timer，拖动时只预览，停止 300ms 后才保存并广播
    private DispatcherTimer? _acrylicDebounceTimer;

    /// <summary>磨砂透明度（0.3~0.9）</summary>
    public double AcrylicOpacity
    {
        get => _service.Settings.AcrylicOpacity;
        set
        {
            var clamped = Math.Clamp(value, 0.3, 0.9);
            if (Math.Abs(_service.Settings.AcrylicOpacity - clamped) < 0.001) return;

            // V28 优化：拖动时只改内存 + 轻量刷新全局玻璃背景 Brush（不重算所有窗口材质）
            _service.Settings.AcrylicOpacity = clamped;
            AcrylicHelper.UpdateGlassBackgroundBrushes(clamped);

            OnPropertyChanged();
            OnPropertyChanged(nameof(AcrylicOpacityText));

            // 防抖：300ms 内无新值才保存并广播，避免拖动时每秒写文件 + 全窗口材质重算
            if (_acrylicDebounceTimer == null)
            {
                _acrylicDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                _acrylicDebounceTimer.Tick += OnAcrylicDebounceTick;
            }
            _acrylicDebounceTimer.Stop();
            _acrylicDebounceTimer.Start();
        }
    }

    /// <summary>玻璃态透明度拖动结束后的真正保存与广播</summary>
    private void OnAcrylicDebounceTick(object? sender, EventArgs e)
    {
        _acrylicDebounceTimer?.Stop();
        // 一次性保存并触发 SettingsChanged + AcrylicHelper.Changed，让所有窗口刷新材质
        _service.Update(s => s.AcrylicOpacity = _service.Settings.AcrylicOpacity);
        AcrylicHelper.RaiseChanged();
    }

    /// <summary>磨砂透明度显示文本（两位小数）</summary>
    public string AcrylicOpacityText => AcrylicOpacity.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>深色模式（P1-21 修复：使用 Application.RequestedThemeVariant 联动所有界面）</summary>
    public bool IsDarkMode
    {
        get => _service.Settings.IsDarkMode;
        set
        {
            if (_service.Settings.IsDarkMode == value) return;
            _service.Update(s => s.IsDarkMode = value);
            // P1-21 修复：使用 Application 主题接口，避免绑死在 View 后台代码
            if (Avalonia.Application.Current != null)
            {
                Avalonia.Application.Current.RequestedThemeVariant = value
                    ? Avalonia.Styling.ThemeVariant.Dark
                    : Avalonia.Styling.ThemeVariant.Light;
            }
            OnPropertyChanged();
        }
    }

    /// <summary>开机自启动</summary>
    public bool AutoStart
    {
        get => _service.Settings.AutoStart;
        set
        {
            if (_service.Settings.AutoStart == value) return;
            _service.Update(s => s.AutoStart = value);
            _service.SetAutoStart(value);
            OnPropertyChanged();
        }
    }

    /// <summary>通知开关</summary>
    public bool NotificationEnabled
    {
        get => _service.Settings.NotificationEnabled;
        set
        {
            if (_service.Settings.NotificationEnabled == value) return;
            _service.Update(s => s.NotificationEnabled = value);
            OnPropertyChanged();
        }
    }

    /// <summary>V52：自动检测更新开关（默认开启）
    /// · 关闭后启动时不再检测 GitHub Releases
    /// </summary>
    public bool AutoUpdateEnabled
    {
        get => _service.Settings.AutoUpdateEnabled;
        set
        {
            if (_service.Settings.AutoUpdateEnabled == value) return;
            _service.Update(s => s.AutoUpdateEnabled = value);
            OnPropertyChanged();
        }
    }

    /// <summary>V52：当前版本号（显示在设置面板）
    /// · 发布新版时需同步更新 SettingsService 中 AppSettings.CurrentVersion 默认值
    /// </summary>
    public string CurrentVersion => _service.Settings.CurrentVersion;

    /// <summary>语音唤醒开关（第一阶段：已废弃，属性仍保留但不再触发服务调用）</summary>
    [Obsolete("语音唤醒功能已移除，仅保留 Ctrl+K 唤醒")]
    public bool VoiceWakeupEnabled
    {
        get => _service.Settings.VoiceWakeupEnabled;
        set
        {
            if (_service.Settings.VoiceWakeupEnabled == value) return;
            _service.Update(s => s.VoiceWakeupEnabled = value);
            // 第一阶段：不再调用 VoiceWakeupService
            OnPropertyChanged();
        }
    }

    /// <summary>唤醒词一（已废弃）</summary>
    [Obsolete]
    public string WakeupWord1
    {
        get => _service.Settings.WakeupWord1;
        set
        {
            if (_service.Settings.WakeupWord1 == value) return;
            _service.Update(s => s.WakeupWord1 = value);
            OnPropertyChanged();
        }
    }

    /// <summary>唤醒词二（已废弃）</summary>
    [Obsolete]
    public string WakeupWord2
    {
        get => _service.Settings.WakeupWord2;
        set
        {
            if (_service.Settings.WakeupWord2 == value) return;
            _service.Update(s => s.WakeupWord2 = value);
            OnPropertyChanged();
        }
    }

    /// <summary>强调色（HEX 字符串，如 "#00D4FF"）</summary>
    public string AccentColor
    {
        get => _service.Settings.AccentColor;
        set
        {
            var v = string.IsNullOrWhiteSpace(value) ? "#00D4FF" : value;
            if (_service.Settings.AccentColor == v) return;
            _service.Update(s => s.AccentColor = v);
            OnPropertyChanged();
        }
    }

    /// <summary>AI 模型模式：Auto / Fast / Strong</summary>
    public string AiModelMode
    {
        get => _service.Settings.AiModelMode;
        set
        {
            var v = string.IsNullOrWhiteSpace(value) ? "Auto" : value;
            if (_service.Settings.AiModelMode == v) return;
            _service.Update(s => s.AiModelMode = v);
            OnPropertyChanged();
            OnPropertyChanged(nameof(AiModelModeDisplay));
        }
    }

    /// <summary>AI 模式显示文本</summary>
    public string AiModelModeDisplay => AiModelMode switch
    {
        "Fast" => "极速模式",
        "Strong" => "强力模式",
        _ => "自动路由"
    };

    /// <summary>可用的 AI 模式列表</summary>
    public static string[] AiModelModes { get; } = { "Auto", "Fast", "Strong" };

    // ═══ V36：功能一（下载监控）相关设置 ═══

    /// <summary>下载进度监控总开关（自定义目录非空即视为启用）</summary>
    public bool DownloadMonitorEnabled
    {
        get => _service.Settings.DownloadWatchPaths != null && _service.Settings.DownloadWatchPaths.Count > 0;
        set
        {
            var currentEnabled = DownloadMonitorEnabled;
            if (currentEnabled == value) return;
            _service.Update(s =>
            {
                if (value && (s.DownloadWatchPaths == null || s.DownloadWatchPaths.Count == 0))
                {
                    s.DownloadWatchPaths = new List<string> { DownloadPathProvider.GetSystemDownloadsPath() };
                }
                else if (!value)
                {
                    s.DownloadWatchPaths = new List<string>();
                }
            });
            OnPropertyChanged();
        }
    }

    // ═══ V36：功能二（安全与优化）相关设置 ═══

    /// <summary>广告拦截总开关</summary>
    public bool AdBlockerEnabled
    {
        get => _service.Settings.AdBlockerEnabled;
        set
        {
            if (_service.Settings.AdBlockerEnabled == value) return;
            _service.Update(s => s.AdBlockerEnabled = value);
            AdBlockerService.Instance.ApplyEnabled(value);
            OnPropertyChanged();
        }
    }

    /// <summary>C 盘清理周期（天，0 = 关闭）</summary>
    public int DiskCleanupIntervalDays
    {
        get => _service.Settings.DiskCleanupIntervalDays;
        set
        {
            var clamped = Math.Max(0, Math.Min(30, value));
            if (_service.Settings.DiskCleanupIntervalDays == clamped) return;
            _service.Update(s => s.DiskCleanupIntervalDays = clamped);
            RescheduleDiskCleanup(clamped);
            OnPropertyChanged();
        }
    }

    /// <summary>V40：监控盘符（如 C / G）</summary>
    public string DiskCleanupDriveLetter
    {
        get => _service.Settings.DiskCleanupDriveLetter;
        set
        {
            var cleaned = value?.Trim().ToUpperInvariant() ?? "C";
            if (cleaned.Length == 0) cleaned = "C";
            if (cleaned.Length > 1) cleaned = cleaned.Substring(0, 1);
            if (_service.Settings.DiskCleanupDriveLetter == cleaned) return;
            _service.Update(s => s.DiskCleanupDriveLetter = cleaned);
            RescheduleDiskCleanup(DiskCleanupIntervalDays);
            OnPropertyChanged();
        }
    }

    /// <summary>V40：垃圾大小阈值（GB），超过才弹窗</summary>
    public double DiskCleanupThresholdGb
    {
        get => _service.Settings.DiskCleanupThresholdGb;
        set
        {
            var clamped = Math.Max(0.1, Math.Min(100.0, value));
            if (Math.Abs(_service.Settings.DiskCleanupThresholdGb - clamped) < 0.01) return;
            _service.Update(s => s.DiskCleanupThresholdGb = clamped);
            OnPropertyChanged();
        }
    }

    /// <summary>上次磁盘清理时间（显示文本）</summary>
    public string LastDiskCleanupAtText
    {
        get
        {
            var last = _service.Settings.LastDiskCleanupAt;
            return last == null
                ? "从未清理"
                : $"上次清理：{last:yyyy-MM-dd HH:mm}";
        }
    }



    /// <summary>重新调度磁盘清理周期检查（V40：支持盘符与阈值）</summary>
    private void RescheduleDiskCleanup(int days)
    {
        if (UnifiedBackgroundScheduler.Instance.RegisteredCount == 0)
        {
            // 调度器可能未启动（如设置页单独打开），先尝试启动
            try { UnifiedBackgroundScheduler.Instance.Start(); } catch { }
        }

        if (days <= 0)
        {
            // 0 表示关闭周期检查
            UnifiedBackgroundScheduler.Instance.Register("DiskCleanupCheck", 24 * 60 * 60 * 1000, _ => Task.FromResult(true));
            return;
        }

        var drive = DiskCleanupDriveLetter;
        var thresholdGb = DiskCleanupThresholdGb;
        var intervalMs = days * 24L * 60 * 60 * 1000;

        UnifiedBackgroundScheduler.Instance.Register("DiskCleanupCheck", (int)intervalMs, ct =>
        {
            var last = SettingsService.Instance.Settings.LastDiskCleanupAt;
            if (last != null && (DateTime.Now - last.Value).TotalDays < days)
            {
                return Task.FromResult(true);
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    var sizeBytes = await DiskCleanupService.Instance.ScanDriveSizeAsync(drive, cts.Token);
                    var sizeGb = sizeBytes / (1024.0 * 1024.0 * 1024.0);

                    // 未超过阈值 → 静默更新检查时间
                    if (sizeGb < thresholdGb)
                    {
                        SettingsService.Instance.Settings.LastDiskCleanupAt = DateTime.Now;
                        SettingsService.Instance.Save();
                        return;
                    }

                    await Dispatcher.UIThread.InvokeAsync(async () =>
                    {
                        try
                        {
                            var sizeText = DownloadItem.FormatBytes(sizeBytes);
                            var shouldScan = await ConfirmDialogService.ShowAsync(
                                $"{drive} 盘清理提醒",
                                $"检测到 {drive} 盘有 {sizeText} 垃圾可清理（超过 {thresholdGb} GB 阈值），是否立即扫描？",
                                confirmText: "立即扫描",
                                cancelText: "稍后");

                            if (shouldScan)
                            {
                                Process.Start(new ProcessStartInfo("cleanmgr.exe")
                                {
                                    UseShellExecute = true
                                });
                                Console.WriteLine("[DiskCleanup] 已打开 Windows 磁盘清理工具");
                            }

                            SettingsService.Instance.Settings.LastDiskCleanupAt = DateTime.Now;
                            SettingsService.Instance.Save();
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"[DiskCleanup] 提醒失败：{ex.Message}");
                        }
                    });
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[DiskCleanup] 扫描失败：{ex.Message}");
                }
            });

            return Task.FromResult(true);
        });
    }

    /// <summary>返回主菜单命令</summary>
    public ICommand BackCommand { get; }

    public SettingsViewModel()
    {
        BackCommand = new RelayCommand(() => MainViewModel.Instance.RequestPage("home"));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
