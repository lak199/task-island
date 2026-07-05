using Avalonia;
using System;
using System.IO;
using System.Threading;

namespace TaskIslandInstaller;

class Program
{
    // V52 P0 修复：在启动早期就写分阶段日志，定位"转圈后无反应"具体卡住步骤
    // · 用户反馈：安装器双击后鼠标转圈，一会后无反应
    // · 原因可能是 XamlIlPopulate 阶段异常（被吞掉）或 AppDomain 钩子不触发
    // · 现在用 File.AppendAllText 在启动早期就写日志，捕获任何环节

    private static readonly object _logLock = new();
    private static string? _logPath;

    [STAThread]
    public static void Main(string[] args)
    {
        try
        {
            InitLog();
            LogStep("Program.Main: 开始执行");
            LogStep($"Program.Main: .NET 版本 = {Environment.Version}, OS = {Environment.OSVersion}");

            LogStep("Program.Main: 准备构建 AppBuilder");
            var builder = BuildAvaloniaApp();
            LogStep("Program.Main: AppBuilder 构建完成，准备启动 ClassicDesktopLifetime");

            builder.StartWithClassicDesktopLifetime(args);
            LogStep("Program.Main: ClassicDesktopLifetime 正常退出");
        }
        catch (Exception ex)
        {
            LogStep($"Program.Main 顶层异常: {ex.GetType().Name}: {ex.Message}");
            LogStep($"Program.Main 堆栈: {ex.StackTrace}");
            if (ex.InnerException != null)
            {
                LogStep($"Program.Main 内部异常: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}");
            }
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        try
        {
            LogStep("BuildAvaloniaApp: Configure<App>");
            var builder = AppBuilder.Configure<App>();

            LogStep("BuildAvaloniaApp: UsePlatformDetect");
            builder = builder.UsePlatformDetect();

            // V53 P0：移除 WithInterFont()（需 Avalonia.Fonts.Inter 5MB 包），改用系统默认字体
            LogStep("BuildAvaloniaApp: [skip WithInterFont to reduce size]");

            LogStep("BuildAvaloniaApp: LogToTrace");
            builder = builder.LogToTrace();

            LogStep("BuildAvaloniaApp: 完成");
            return builder;
        }
        catch (Exception ex)
        {
            LogStep($"BuildAvaloniaApp 异常: {ex.GetType().Name}: {ex.Message}");
            throw;
        }
    }

    private static void InitLog()
    {
        try
        {
            _logPath = Path.Combine(Path.GetTempPath(), $"TaskIslandInstaller_StartTrace_{DateTime.Now:yyyyMMddHHmmss}.log");
            File.WriteAllText(_logPath, $"=== Task Island Installer 启动跟踪 {DateTime.Now:O} ==={Environment.NewLine}");
        }
        catch { }
    }

    public static void LogStep(string message)
    {
        try
        {
            if (_logPath == null) return;
            var line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}";
            lock (_logLock)
            {
                File.AppendAllText(_logPath, line);
            }
        }
        catch { }
    }
}
