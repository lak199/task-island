using Avalonia;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace TaskIsland;

class Program
{
    private static Mutex? _singleInstanceMutex;
    private static readonly string CrashLogDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TaskIsland");
    private static readonly string CrashLogPath = Path.Combine(CrashLogDir, "crash.log");

    private static void LogUnhandledException(Exception ex, string source)
    {
        try
        {
            Directory.CreateDirectory(CrashLogDir);
            var time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
            var line = $"[{time}] [{source}] {ex.Message}{Environment.NewLine}{ex.StackTrace}{Environment.NewLine}---{Environment.NewLine}";
            File.AppendAllText(CrashLogPath, line);
        }
        catch
        {
        }
    }

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        // V34：解析启动参数，--demo 启用演示模式
        foreach (var arg in args)
        {
            if (string.Equals(arg, "--demo", StringComparison.OrdinalIgnoreCase))
            {
                DemoMode.IsEnabled = true;
                DemoMode.PrintStatus();
            }
        }

        // 单实例启动：如果已有实例在运行则直接退出
        // 注意：使用不带 "Global\" 的命名空间，避免在非管理员账号下抛出 UnauthorizedAccessException
        bool createdNew = true;
        try
        {
            _singleInstanceMutex = new Mutex(true, "TaskIsland_SingleInstance", out createdNew);
        }
        catch
        {
            // 命名互斥体创建失败（权限不足等）时，直接运行，不强求单实例
            createdNew = true;
        }
        if (!createdNew)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(CrashLogDir);
        }
        catch { }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                LogUnhandledException(ex, "AppDomain.UnhandledException");
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogUnhandledException(e.Exception, "TaskScheduler.UnobservedTaskException");
            e.SetObserved();
        };

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            LogUnhandledException(ex, "Main");
        }
        finally
        {
            _singleInstanceMutex?.ReleaseMutex();
            _singleInstanceMutex?.Dispose();
        }
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
