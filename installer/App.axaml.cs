using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using TaskIslandInstaller.Services;

namespace TaskIslandInstaller;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // V52 P0 误报修复：增强安装器启动错误处理
        // · 之前 new MainWindow() 同步调用，XamlIlPopulate 阶段若 BitmapTypeConverter 失败
        //   会抛出 ArgumentException 但 AppDomain 钩子不一定能捕获（特别是 native code 层的崩溃）
        // · 现在包到 try/catch 中，捕获后写入详细日志 + 显示错误窗口 + 强制退出
        // 全局异常日志：安装器崩溃时写入临时目录，便于排查
        AppDomain.CurrentDomain.UnhandledException += (s, e) => LogException($"AppDomain.UnhandledException: {e.ExceptionObject}");

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? Array.Empty<string>();
            if (args.Contains("--uninstall"))
            {
                RunUninstall(args.Contains("--silent"));
                return;
            }
            if (IsSilentInstall(args))
            {
                // P1-17 修复：使用同步包装器调用 async 方法（不能直接 await OnFrameworkInitializationCompleted）
                _ = RunSilentInstallWrapperAsync(args);
                return;
            }
            // V52 P0 误报修复：包到 try/catch，捕获 MainWindow 构造/初始化时的异常
            try
            {
                LogException("[App] OnFrameworkInitializationCompleted: 开始创建 MainWindow");
                desktop.MainWindow = new MainWindow();
                LogException("[App] OnFrameworkInitializationCompleted: MainWindow 创建完成");
            }
            catch (Exception ex)
            {
                LogException($"[App] MainWindow 创建失败: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n--- Inner: {ex.InnerException?.Message}");
                ShowStartupErrorWindow(ex);
                return;
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>V52 P0 误报修复：显示启动失败窗口（含堆栈信息）</summary>
    private static void ShowStartupErrorWindow(Exception ex)
    {
        try
        {
            var errorWin = new Avalonia.Controls.Window
            {
                Title = "Task Island 安装器启动失败",
                Width = 640,
                Height = 400,
                CanResize = false,
                WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen,
                Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0x1C, 0x1C, 0x1E)),
                Foreground = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Colors.White)
            };
            var textBox = new Avalonia.Controls.TextBox
            {
                Text = $"启动失败：{ex.GetType().Name}\n\n{ex.Message}\n\n堆栈：\n{ex.StackTrace}\n\n日志位置：%TEMP%\\TaskIslandInstaller_*.log",
                IsReadOnly = true,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Colors.Transparent),
                Foreground = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Colors.White),
                Padding = new Avalonia.Thickness(20),
                FontSize = 12
            };
            errorWin.Content = textBox;
            // 关闭时强制退出，避免隐形进程
            errorWin.Closed += (_, _) =>
            {
                try { Environment.Exit(1); } catch { }
            };
            errorWin.Show();
        }
        catch
        {
            // 连错误窗口都创建不了，直接强制退出
            try { Environment.Exit(1); } catch { }
        }
    }

    /// <summary>将异常写入临时日志文件</summary>
    private static void LogException(string message)
    {
        try
        {
            var logPath = Path.Combine(Path.GetTempPath(), $"TaskIslandInstaller_Debug_{DateTime.Now:yyyyMMddHHmmss}.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:O}] {message}{Environment.NewLine}");
            // V52 P0：同步输出到 StartTrace 日志
            Program.LogStep(message);
        }
        catch { }
    }

    /// <summary>判断是否为静默安装模式</summary>
    private static bool IsSilentInstall(string[] args)
    {
        return args.Any(a =>
            a.Equals("/S", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--silent", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>解析静默安装参数并构造安装上下文</summary>
    private static InstallContext ParseInstallArgs(string[] args)
    {
        var context = new InstallContext();

        foreach (var arg in args)
        {
            if (arg.StartsWith("/D=", StringComparison.OrdinalIgnoreCase))
            {
                context.InstallPath = arg.Substring(3).Trim('"');
            }
            else if (arg.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase))
            {
                context.InstallPath = arg.Substring(6).Trim('"');
            }
            else if (arg.Equals("--no-desktop-shortcut", StringComparison.OrdinalIgnoreCase))
            {
                context.CreateDesktopShortcut = false;
            }
            else if (arg.Equals("--no-startmenu-shortcut", StringComparison.OrdinalIgnoreCase))
            {
                context.CreateStartMenuShortcut = false;
            }
            else if (arg.Equals("--no-launch", StringComparison.OrdinalIgnoreCase))
            {
                context.LaunchAfterInstall = false;
            }
            else if (arg.Equals("--online", StringComparison.OrdinalIgnoreCase))
            {
                context.ForceOnlineInstall = true;
            }
            else if (arg.Equals("--offline", StringComparison.OrdinalIgnoreCase))
            {
                context.ForceOnlineInstall = false;
            }
            else if (arg.StartsWith("--download-proxy=", StringComparison.OrdinalIgnoreCase))
            {
                context.DownloadProxy = arg.Substring(17).Trim('"');
            }
        }

        if (string.IsNullOrWhiteSpace(context.InstallPath))
        {
            context.InstallPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "TaskIsland");
        }

        return context;
    }

    /// <summary>P1-17 修复：从同步上下文调用 async RunSilentInstallAsync 的包装方法</summary>
    private static async Task RunSilentInstallWrapperAsync(string[] args)
    {
        try
        {
            await RunSilentInstallAsync(args);
        }
        catch (Exception ex)
        {
            LogException($"Silent install wrapper failed: {ex}");
            Environment.Exit(1);
        }
    }

    /// <summary>执行静默安装（P1-17 修复：改为 async，避免 sync-over-async 阻塞 UI 线程）</summary>
    private static async Task RunSilentInstallAsync(string[] args)
    {
        var context = ParseInstallArgs(args);
        var skipRuntime = args.Contains("--skip-runtime", StringComparer.OrdinalIgnoreCase);
        var exitCode = 0;

        try
        {
            // 1. 确保运行环境
            if (!skipRuntime)
            {
                var runtimeService = new RuntimeService();
                var runtimeExit = await runtimeService.EnsureRuntimeInstalledAsync(proxy: context.DownloadProxy);
                if (runtimeExit == 3010)
                {
                    exitCode = 3010;
                }
                else if (runtimeExit != 0 && runtimeExit != 1638)
                {
                    Environment.Exit(1);
                    return;
                }
            }

            // 2. 执行安装
            var installService = new InstallService();
            var success = await installService.InstallAsync(context);
            if (!success)
            {
                Environment.Exit(1);
                return;
            }

            // 3. 安装完成后启动主程序
            if (context.LaunchAfterInstall && !args.Contains("--no-launch", StringComparer.OrdinalIgnoreCase))
            {
                var exePath = Path.Combine(context.InstallPath, "TaskIsland.exe");
                if (File.Exists(exePath))
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = exePath,
                        UseShellExecute = true
                    });
                }
            }
        }
        catch (Exception ex)
        {
            LogException($"Silent install failed: {ex}");
            Environment.Exit(1);
            return;
        }

        Environment.Exit(exitCode);
    }

    /// <summary>执行卸载</summary>
    private static void RunUninstall(bool silent)
    {
        var installPath = RegistryHelper.GetInstallLocation();
        if (string.IsNullOrEmpty(installPath) || !Directory.Exists(installPath))
        {
            if (!silent)
                ShowUninstallResult("未找到 Task Island 安装记录");
            Environment.Exit(0);
            return;
        }

        try
        {
            // 1. 结束运行中的 TaskIsland 主程序
            foreach (var proc in System.Diagnostics.Process.GetProcessesByName("TaskIsland"))
            {
                try { proc.Kill(); proc.WaitForExit(3000); } catch { }
            }

            // P1-18 修复：清理自启注册项（避免卸载后 TaskIsland 还在开机自启）
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
                if (key?.GetValue("TaskIsland") != null)
                {
                    key.DeleteValue("TaskIsland", false);
                    Console.WriteLine("[Uninstall] 已清理开机自启项");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Uninstall] 清理自启项失败：{ex.Message}");
            }

            // 2. 删除快捷方式与注册表
            ShortcutHelper.RemoveShortcuts();
            RegistryHelper.UnregisterUninstall();

            // P1-18 修复：询问用户是否清理用户数据（聊天记录、设置、固定应用等）
            if (!silent)
            {
                var result = NativeMessageBox.ShowWithResult(
                    "是否同时清理用户数据（聊天记录、设置、附属岛数据等）？\n选择\"是\"彻底清除，选择\"否\"保留数据。",
                    "卸载选项",
                    0x24); // Yes/No
                if (result == 6) // IDYES
                {
                    try
                    {
                        var userDataDir = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "TaskIsland");
                        if (Directory.Exists(userDataDir))
                        {
                            Directory.Delete(userDataDir, recursive: true);
                            Console.WriteLine($"[Uninstall] 已清理用户数据：{userDataDir}");
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[Uninstall] 清理用户数据失败：{ex.Message}");
                    }
                }
            }

            // 3. 删除安装目录（Uninstall.exe 自身无法删除，需要自删除脚本）
            var uninstallerPath = Path.Combine(installPath, "Uninstall.exe");
            var selfDeleteBat = Path.Combine(Path.GetTempPath(), $"ti_uninstall_{Guid.NewGuid():N}.bat");
            var batContent = $@"
@echo off
chcp 65001 >nul
ping 127.0.0.1 -n 2 >nul
rd /s /q ""{installPath}"" 2>nul
if exist ""{uninstallerPath}"" del /f /q ""{uninstallerPath}"" 2>nul
rmdir /s /q ""{Path.Combine(installPath, "..")}\TaskIsland"" 2>nul
del /f /q ""%~f0"" 2>nul
";
            File.WriteAllText(selfDeleteBat, batContent);

            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{selfDeleteBat}\"",
                CreateNoWindow = true,
                UseShellExecute = false
            };
            System.Diagnostics.Process.Start(psi);

            if (!silent)
                ShowUninstallResult("Task Island 已成功卸载");
        }
        catch (Exception ex)
        {
            if (!silent)
                ShowUninstallResult($"卸载失败：{ex.Message}");
        }

        Environment.Exit(0);
    }

    private static void ShowUninstallResult(string message)
    {
        // 使用原生 Windows API MessageBox（不依赖 WPF / WinForms）
        NativeMessageBox.Show(message, "Task Island 卸载", 0x40);
    }
}
