using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// 应用程序入口 — M1 核心骨架
/// 仅负责创建主窗口（悬浮任务岛）
/// </summary>
public partial class App : Application
{
    private MainWindow? _mainWindow;

    /// <summary>系统托盘图标实例（供其他模块显示气泡通知）</summary>
    public static TrayIcon? TrayIconInstance { get; private set; }

    /// <summary>加载 XAML 资源</summary>
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>框架初始化完成 — 创建主窗口</summary>
    public override void OnFrameworkInitializationCompleted()
    {
        // P0 修复：在框架初始化完成后立刻检测 Windows 版本与性能档位
        // · 必须在 Avalonia 任何窗口创建前完成，避免窗口一创建就用上 Win10 不兼容的设置
        // · PerformanceManager 内部按档位决定动画倍率、阴影启用等全局参数
#if WINDOWS
        PerformanceManager.Initialize();
#endif

        // 把 Console 输出重定向到日志文件，方便调试语音唤醒等问题
        try
        {
            var logPath = Path.Combine(AppContext.BaseDirectory, "taskisland.log");
            var writer = new StreamWriter(logPath, append: true) { AutoFlush = true };
            writer.WriteLine($"\n--- Task Island 启动 {DateTime.Now:yyyy-MM-dd HH:mm:ss} ---");
            Console.SetOut(writer);
            Console.SetError(writer);
        }
        catch { }

        // V26：注册全局异常处理，捕获未处理异常并写入日志，避免应用直接闪退
        try
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                try
                {
                    Console.WriteLine($"[App] 未处理异常（AppDomain）：{e.ExceptionObject}");
                    if (e.ExceptionObject is Exception ex)
                    {
                        // V52 P0：同步写一份到 crash.log，确保即使 Console flush 失败也能定位
                        var crashLog = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "TaskIsland", "crash.log");
                        Directory.CreateDirectory(Path.GetDirectoryName(crashLog)!);
                        File.AppendAllText(crashLog, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [AppDomain] {ex.Message}\n{ex.StackTrace}\n---\n");
                    }
                }
                catch { }
            };

            Dispatcher.UIThread.UnhandledException += (s, e) =>
            {
                try
                {
                    Console.WriteLine($"[App] 未处理异常（UIThread）：{e.Exception}");
                    // V52 P0：UI 线程异常时不让窗口静默消失
                    if (e.Exception is Exception ex)
                    {
                        var crashLog = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "TaskIsland", "crash.log");
                        Directory.CreateDirectory(Path.GetDirectoryName(crashLog)!);
                        File.AppendAllText(crashLog, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [UIThread] {ex.Message}\n{ex.StackTrace}\n---\n");
                    }
                }
                catch { }
                e.Handled = true;
            };

            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                try
                {
                    Console.WriteLine($"[App] 未处理异常（TaskScheduler）：{e.Exception}");
                    if (e.Exception is Exception ex)
                    {
                        var crashLog = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "TaskIsland", "crash.log");
                        File.AppendAllText(crashLog, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [TaskScheduler] {ex.Message}\n{ex.StackTrace}\n---\n");
                    }
                }
                catch { }
                e.SetObserved();
            };
        }
        catch { }

        // V16 初始化强调色（从设置读取）
        AccentHelper.Initialize();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // V52 P0：分阶段 try/catch 精确定位 MainWindow 构造/初始化中的异常
            try
            {
                Console.WriteLine("[App] 开始创建 MainWindow...");
                _mainWindow = new MainWindow();
                Console.WriteLine("[App] MainWindow 构造完成");
                desktop.MainWindow = _mainWindow;
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

                try
                {
                    ApplyWindowIcon(_mainWindow);
                    Console.WriteLine("[App] 主窗口图标已应用");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[App] ApplyWindowIcon 失败（不影响主流程）：{ex.Message}");
                }

                try
                {
                    InitializeTrayIcon();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[App] InitializeTrayIcon 失败（不影响主流程）：{ex.Message}");
                }
            }
            catch (Exception ex)
            {
                // V52 P0：构造/初始化时崩溃必须写入 crash.log，避免 Win10/Win11 双击无反应时无据可查
                try
                {
                    Console.WriteLine($"[App] 创建 MainWindow 时异常：{ex.Message}");
                    Console.WriteLine($"[App] StackTrace: {ex.StackTrace}");
                    var crashLog = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "TaskIsland", "crash.log");
                    Directory.CreateDirectory(Path.GetDirectoryName(crashLog)!);
                    File.AppendAllText(crashLog, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [MainWindowCtor] {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n--- Inner: {ex.InnerException?.Message}\n---\n");
                }
                catch { }

                // V52 P0：降级方案 - 显示一个极简"启动失败"窗口给用户看堆栈
                try
                {
                    var errorWin = new Avalonia.Controls.Window
                    {
                        Title = "Task Island 启动失败",
                        Width = 640,
                        Height = 400,
                        CanResize = false,
                        WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen,
                        Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0x1C, 0x1C, 0x1E)),
                        Foreground = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Colors.White)
                    };
                    var textBox = new Avalonia.Controls.TextBox
                    {
                        Text = $"启动失败：{ex.GetType().Name}\n\n{ex.Message}\n\n堆栈：\n{ex.StackTrace}\n\n日志位置：%LocalAppData%\\TaskIsland\\taskisland.log",
                        IsReadOnly = true,
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                        Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Colors.Transparent),
                        Foreground = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Colors.White),
                        Padding = new Avalonia.Thickness(20),
                        FontSize = 12
                    };
                    errorWin.Content = textBox;
                    // V52 P0 修复隐形进程：错误窗口关闭时必须强制退出进程
                    // · 之前 catch 块 Show() 后未绑定 Closed 事件，若 ShutdownMode 被设为
                    //   OnExplicitShutdown，进程会残留（用户看不到窗口但进程在跑，无法删除文件）
                    // · 现在无论 ShutdownMode 是什么，Closed 时都调用 Environment.Exit(1) 确保退出
                    errorWin.Closed += (_, _) =>
                    {
                        try { Environment.Exit(1); } catch { }
                    };
                    errorWin.Show();
                }
                catch
                {
                    // V52 P0：连错误窗口都创建失败，直接强制退出，避免隐形进程
                    try { Environment.Exit(1); } catch { }
                }
                return;
            }
        }

        // M3：订阅日程提醒事件，到点弹出提醒卡片
        ReminderService.Instance.ReminderTriggered += async reminder =>
        {
            await ReminderCardWindow.ShowAsync(reminder);
        };

        // M6：恢复桌面小组件
        foreach (var widget in WidgetService.Instance.DesktopWidgets)
        {
            DesktopWidgetWindow.CreateAndShow(widget);
        }

        // V17：启动端口扫描检测器（网络安全哨兵）
        // · 检测 Nmap 等扫描工具的特征行为，在右下角弹出告警通知
        // · 定位为"哨兵"——告警而非拦截，避免与系统防火墙冲突
        try
        {
            PortScanDetector.Instance.ScanDetected += (remoteIp, portCount, scanType, blocked) =>
            {
                Console.WriteLine($"[App] 端口扫描告警事件触发：{remoteIp}（{scanType}，{portCount} 端口，拦截：{blocked}）");
                PortScanNotificationWindow.ShowAlert(remoteIp, portCount, scanType, blocked);
            };
            PortScanDetector.Instance.Start();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[App] 启动端口扫描检测器失败：{ex.Message}");
        }

        // V36：启动统一后台调度器
        // · 单 PeriodicTimer 250ms 唤醒，统一调度所有后台 Tick 任务
        // · 降低多 Timer 并发导致的 CPU 占用峰值
        try
        {
            UnifiedBackgroundScheduler.Instance.Start();

            // 注册下载监控 Tick（500ms 一次，扫描下载目录）
            UnifiedBackgroundScheduler.Instance.Register(
                "DownloadProgress",
                DownloadProgressService.TickIntervalMs,
                DownloadProgressService.Instance.TickAsync);
            DownloadProgressService.Instance.Start();
            Console.WriteLine("[App] 统一后台调度器已启动（含下载监控）");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[App] 启动调度器失败：{ex.Message}");
        }

        // V36：启动广告拦截（用户硬约束：默认关闭，需用户主动开启）
        try
        {
            if (SettingsService.Instance.Settings.AdBlockerEnabled)
            {
                AdBlockerService.Instance.Start();

                // V38：广告拦截时弹 Toast 通知（避免静默执行）
                AdBlockerService.Instance.AdClosed += record =>
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        try
                        {
                            // 截断 30 字符防止弹窗过长
                            var title = record.WindowTitle.Length > 30
                                ? record.WindowTitle.Substring(0, 30) + "..."
                                : record.WindowTitle;
                            NotificationService.Show("🛡 已拦截广告", $"窗口：{title}（{record.ProcessName}）");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"[AdBlocker] Toast 失败：{ex.Message}");
                        }
                    });
                };
                Console.WriteLine("[App] 广告拦截服务已启动（含 Toast 提示）");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[App] 启动广告拦截失败：{ex.Message}");
        }



        // V40：注册磁盘清理周期检查任务
        // · 先扫描指定盘符的可清理垃圾大小，超过阈值才弹出右下角确认窗
        // · 点击"立即扫描"打开 Windows 磁盘清理工具
        try
        {
            var settings = SettingsService.Instance.Settings;
            if (settings.DiskCleanupEnabled && settings.DiskCleanupIntervalDays > 0)
            {
                var days = settings.DiskCleanupIntervalDays;
                var drive = settings.DiskCleanupDriveLetter;
                var thresholdGb = settings.DiskCleanupThresholdGb;

                // V40：后台执行磁盘清理检查（显式方法避免 Task.Run(async lambda) 的歧义编译错误）
                async Task RunDiskCleanupCheckAsync(string d, double threshold, int intervalDays)
                {
                    try
                    {
                        var last = settings.LastDiskCleanupAt;
                        bool needNotify = last == null || (DateTime.Now - last.Value).TotalDays >= intervalDays;
                        if (!needNotify) return;

                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                        var sizeBytes = await Task.Run(() => DiskCleanupService.Instance.ScanDriveSizeAsync(d, cts.Token));
                        var sizeGb = sizeBytes / (1024.0 * 1024.0 * 1024.0);

                        Console.WriteLine($"[App] {d} 盘可清理垃圾：{sizeGb:F2} GB，阈值：{threshold} GB");

                        // 未超过阈值 → 不弹窗，但更新上次检查时间
                        if (sizeGb < threshold)
                        {
                            settings.LastDiskCleanupAt = DateTime.Now;
                            SettingsService.Instance.Save();
                            return;
                        }

                        var sizeText = DownloadItem.FormatBytes(sizeBytes);
                        var shouldScan = await ConfirmDialogService.ShowAsync(
                            $"{d} 盘清理提醒",
                            $"检测到 {d} 盘有 {sizeText} 垃圾可清理（超过 {threshold} GB 阈值），是否立即扫描？",
                            confirmText: "立即扫描",
                            cancelText: "稍后");

                        if (shouldScan)
                        {
                            Process.Start(new ProcessStartInfo("cleanmgr.exe")
                            {
                                UseShellExecute = true
                            });
                            Console.WriteLine("[App] 已打开 Windows 磁盘清理工具");
                        }

                        // 无论是否扫描，都更新上次提醒时间
                        settings.LastDiskCleanupAt = DateTime.Now;
                        SettingsService.Instance.Save();
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[App] 磁盘清理检查失败：{ex.Message}");
                    }
                }

                UnifiedBackgroundScheduler.Instance.Register("DiskCleanupCheck", 60 * 1000, ct =>
                {
                    _ = Task.Run(() => RunDiskCleanupCheckAsync(drive, thresholdGb, days));
                    // 保持注册，由内部判断是否需要真正执行
                    return Task.FromResult(true);
                });
                Console.WriteLine($"[App] 磁盘清理周期已注册：{drive} 盘，每 {days} 天检查一次，阈值 {thresholdGb} GB");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[App] 注册磁盘清理失败：{ex.Message}");
        }

        // V17：恢复智能桌面分区（Fences）
        try
        {
            FenceService.Instance.RestoreAllFences();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[App] 恢复桌面分区失败：{ex.Message}");
        }

        // 启动英文界面检测服务
        // · 检测到当前活动窗口含大量英文时，根据设置决定：
        //   - 自动翻译开启 → 直接后台翻译并显示面板
        //   - 自动翻译关闭 → 右下角弹出磨砂玻璃询问窗
        try
        {
            EnglishUiDetector.Instance.Start();
            Console.WriteLine("[App] 英文界面检测服务已启动");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[App] 启动英文界面检测失败：{ex.Message}");
        }

        // V42：启动剪贴板翻译服务（剪贴板监听 + Ctrl+Shift+T/Ctrl+Alt+T 快捷键）
        // · 完全取代旧的 OCR 路径
        // · 监听剪贴板变化 → 异步翻译 → 右下角气泡显示
        // · Ctrl+Shift+T 主动翻译当前剪贴板内容
        // · Ctrl+Alt+T 唤起"全页翻译"（保留 OCR 高级路径）
        try
        {
            // P0 修复：重新订阅 Ctrl+K 全局热键事件
            // V52.5 注释说"改用窗口级 KeyBinding"，但窗口级 KeyBinding 只在窗口有焦点时响应，
            // 当用户在其他应用（浏览器/编辑器）中按 Ctrl+K 时无法呼出 Nova。
            // ClipboardTranslationService 通过 WM_HOTKEY 注册了全局热键（ID=9001），
            // 必须订阅 CtrlKPressed 事件才能将全局热键转发到 MainWindow.OnGlobalCtrlK。
            // 仅订阅一次（在 App.axaml.cs），避免重复注册导致状态切换冲突。
            ClipboardTranslationService.Instance.CtrlKPressed += () =>
            {
                _mainWindow?.OnGlobalCtrlK();
            };
            ClipboardTranslationService.Instance.TranslationRequested += (text) =>
            {
                TranslationBubbleWindow.ShowAndTranslate(text);
            };
            ClipboardTranslationService.Instance.FullPageTranslateRequested += () =>
            {
                _ = EnglishUiDetector.Instance.AutoTranslateAsync();
            };
            ClipboardTranslationService.Instance.Register();
            Console.WriteLine("[App] 剪贴板翻译服务已启动（Ctrl+K 呼出 Nova，Ctrl+Shift+T 主动翻译，Ctrl+Alt+T 全页翻译）");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[App] 启动剪贴板翻译失败：{ex.Message}");
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>设置主窗口图标（使用用户 SVG 图标）</summary>
    private static void ApplyWindowIcon(MainWindow window)
    {
        try
        {
            var stream = IconHelper.LoadAppIconStream();
            if (stream != null)
            {
                window.Icon = new WindowIcon(stream);
                Console.WriteLine("[App] 主窗口图标已设置");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[App] 设置主窗口图标失败：{ex.Message}");
        }
    }

    /// <summary>初始化系统托盘图标和右键菜单</summary>
    private void InitializeTrayIcon()
    {
        try
        {
            var iconStream = IconHelper.LoadAppIconStream();
            if (iconStream == null)
            {
                Console.WriteLine("[App] 未找到托盘图标，跳过托盘初始化");
                return;
            }

            var trayIcon = new TrayIcon
            {
                Icon = new WindowIcon(iconStream),
                ToolTipText = "Task Island"
            };

            var menu = new NativeMenu();

            var settingsItem = new NativeMenuItem("打开任务岛设置");
            settingsItem.Click += (_, _) => OpenSettings();
            menu.Items.Add(settingsItem);

            var fenceItem = new NativeMenuItem("桌面分区管理");
            fenceItem.Click += (_, _) => OpenFenceManager();
            menu.Items.Add(fenceItem);

            menu.Items.Add(new NativeMenuItemSeparator());

            var exitItem = new NativeMenuItem("退出 Task Island");
            exitItem.Click += (_, _) => ExitApp();
            menu.Items.Add(exitItem);

            trayIcon.Menu = menu;
            trayIcon.Clicked += (_, _) => OpenSettings();

            TrayIcon.SetIcons(this, new TrayIcons { trayIcon });
            TrayIconInstance = trayIcon;
            Console.WriteLine("[App] 系统托盘图标已初始化");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[App] 初始化托盘图标失败：{ex.Message}");
        }
    }

    /// <summary>打开任务岛设置界面</summary>
    private void OpenSettings()
    {
        if (_mainWindow == null) return;

        _mainWindow.Show();
        _mainWindow.Activate();
        _mainWindow.WindowState = WindowState.Normal;

        MainViewModel.Instance.RequestPage("settings");
    }

    /// <summary>打开桌面分区管理窗口</summary>
    private void OpenFenceManager()
    {
        try
        {
            var manager = new FenceManagerWindow();
            manager.Show();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[App] 打开桌面分区管理失败：{ex.Message}");
        }
    }

    /// <summary>退出应用</summary>
    private void ExitApp()
    {
        // V17：停止端口扫描检测器
        try { PortScanDetector.Instance.Stop(); } catch { }

        // V36：停止新增的后台服务
        try { AdBlockerService.Instance.Stop(); } catch { }
        try { UnifiedBackgroundScheduler.Instance.Stop(); } catch { }
        try { DownloadProgressService.Instance.Stop(); } catch { }

        // 停止英文界面检测服务
        try { EnglishUiDetector.Instance.Stop(); } catch { }

        // V42：停止剪贴板翻译服务
        try { ClipboardTranslationService.Instance.Dispose(); } catch { }

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
        else
        {
            Environment.Exit(0);
        }
    }
}
