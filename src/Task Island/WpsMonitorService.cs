using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// WPS 办公助手服务（V15 Nova 办公增强）
/// · 实时检测用户是否打开了 WPS 文档（文字/表格/演示）
/// · 检测到文档打开时主动弹出磨砂玻璃质感提示卡片
/// · 用户点击"需要协助"后启动 Nova 语音办公助手
/// · 使用方案 B：系统进程监控（轮询 wps.exe 窗口标题变化）
/// </summary>
public class WpsMonitorService
{
    public static WpsMonitorService Instance { get; } = new();

    private WpsMonitorService() { }

    /// <summary>是否正在监控</summary>
    public bool IsMonitoring { get; private set; }

    /// <summary>最近一次检测到的 WPS 窗口标题</summary>
    private string? _lastWpsTitle;

    /// <summary>已经提示过的文档标题集合（避免重复弹窗）</summary>
    private readonly HashSet<string> _notifiedTitles = new();

    /// <summary>监控定时器</summary>
    private Timer? _monitorTimer;

    /// <summary>当前弹出的提示窗口（避免重复弹出）</summary>
    private Window? _currentPromptWindow;

    // ── Win32 API：枚举窗口和获取窗口标题 ──────────

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    /// <summary>枚举所有顶层窗口的回调委托</summary>
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    // ── 启动/停止监控 ─────────────────────────────

    /// <summary>
    /// 启动 WPS 文档监控
    /// </summary>
    public void Start()
    {
        if (IsMonitoring) return;
        IsMonitoring = true;

        // 每 3 秒轮询一次 WPS 进程
        _monitorTimer = new Timer(CheckWpsProcesses, null,
            TimeSpan.FromSeconds(5),    // 首次延迟 5 秒（等应用完全启动）
            TimeSpan.FromSeconds(3));   // 之后每 3 秒检查一次

        Console.WriteLine("[WpsMonitor] WPS 文档监控已启动");
    }

    /// <summary>停止 WPS 文档监控</summary>
    public void Stop()
    {
        if (!IsMonitoring) return;
        IsMonitoring = false;
        _monitorTimer?.Dispose();
        _monitorTimer = null;
        Console.WriteLine("[WpsMonitor] WPS 文档监控已停止");
    }

    // ── 进程检测 ─────────────────────────────────

    /// <summary>定时检查 WPS 进程的窗口标题是否变化</summary>
    private void CheckWpsProcesses(object? state)
    {
        try
        {
            // 查找所有 wps.exe 进程（包括 wps.exe、et.exe、wpp.exe）
            var wpsProcesses = Process.GetProcesses()
                .Where(p => p.ProcessName.Equals("wps", StringComparison.OrdinalIgnoreCase) ||
                            p.ProcessName.Equals("et", StringComparison.OrdinalIgnoreCase) ||
                            p.ProcessName.Equals("wpp", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (wpsProcesses.Count == 0)
            {
                // 没有 WPS 运行，重置状态
                _lastWpsTitle = null;
                return;
            }

            // 收集所有 WPS 进程的窗口标题
            var currentTitles = new List<string>();
            foreach (var proc in wpsProcesses)
            {
                try
                {
                    var titles = GetProcessWindowTitles(proc.Id);
                    currentTitles.AddRange(titles);
                }
                catch { }
            }

            // 找到新的文档标题（之前没见过的）
            string? newTitle = null;
            foreach (var title in currentTitles)
            {
                // 过滤掉空标题和不含文档名的标题
                if (string.IsNullOrWhiteSpace(title)) continue;
                // WPS 窗口标题通常格式："文档名.docx - WPS 文字" 或 "工作簿1.xlsx - WPS 表格"
                // 排除 WPS 启动界面、首页等
                if (title.Contains("WPS") || title.Contains(".doc") || title.Contains(".xls") ||
                    title.Contains(".ppt") || title.Contains(".wps") || title.Contains(".et") ||
                    title.Contains(".dps"))
                {
                    // 跳过已经提示过的和上次已知的标题
                    if (!_notifiedTitles.Contains(title) && title != _lastWpsTitle)
                    {
                        newTitle = title;
                        _lastWpsTitle = title;
                        break;
                    }
                }
            }

            if (newTitle != null)
            {
                _notifiedTitles.Add(newTitle);
                // 限制记忆的标题数量（避免内存无限增长）
                if (_notifiedTitles.Count > 20)
                {
                    var first = _notifiedTitles.First();
                    _notifiedTitles.Remove(first);
                }

                Console.WriteLine($"[WpsMonitor] 检测到新的 WPS 文档：{newTitle}");
                // 在 UI 线程上弹出提示卡片
                Dispatcher.UIThread.Post(() => ShowWpsPrompt(newTitle));
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WpsMonitor] 检查异常：{ex.Message}");
        }
    }

    /// <summary>获取指定进程的所有可见窗口标题</summary>
    private List<string> GetProcessWindowTitles(int processId)
    {
        var titles = new List<string>();
        var pid = (uint)processId;

        EnumWindows((hWnd, _) =>
        {
            try
            {
                if (!IsWindowVisible(hWnd)) return true;

                GetWindowThreadProcessId(hWnd, out var windowPid);
                if (windowPid != pid) return true;

                int length = GetWindowTextLength(hWnd);
                if (length <= 0) return true;

                var sb = new StringBuilder(length + 1);
                GetWindowText(hWnd, sb, sb.Capacity);
                var title = sb.ToString();
                if (!string.IsNullOrWhiteSpace(title))
                    titles.Add(title);
            }
            catch { }
            return true;
        }, IntPtr.Zero);

        return titles;
    }

    // ── 主动弹窗提示 ─────────────────────────────

    /// <summary>
    /// 在屏幕右下角弹出磨砂玻璃质感的 WPS 协助提示卡片
    /// </summary>
    /// <param name="docTitle">检测到的文档标题</param>
    private void ShowWpsPrompt(string docTitle)
    {
        // 避免重复弹出
        if (_currentPromptWindow != null) return;

        // 外层 Border：圆角 16 + 裁切
        var outerBorder = new Border
        {
            CornerRadius = new CornerRadius(16),
            ClipToBounds = true,
            Background = Brushes.Transparent
        };

        var panel = new Panel();

        // 玻璃态亚克力背景层
        var acrylic = new ExperimentalAcrylicBorder
        {
            IsHitTestVisible = false,
        };
        acrylic.Material = new ExperimentalAcrylicMaterial
        {
            BackgroundSource = AcrylicBackgroundSource.Digger,
            TintColor = Color.FromRgb(0x00, 0x00, 0x00),
            TintOpacity = 0.0,
            MaterialOpacity = 0.70
        };
        AcrylicHelper.ApplyFromSettings(acrylic.Material);
        AcrylicHelper.Changed += () => Dispatcher.UIThread.Post(() =>
            AcrylicHelper.ApplyFromSettings(acrylic.Material));
        panel.Children.Add(acrylic);

        // 标题
        var titleBlock = new TextBlock
        {
            Text = "WPS 文档已打开",
            FontSize = 14,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Left
        };

        // 文档名
        var docNameBlock = new TextBlock
        {
            Text = docTitle,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        };

        // 提示信息
        var messageBlock = new TextBlock
        {
            Text = "检测到您正在编辑 WPS 文档，是否需要 Nova 协助办公？",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        };

        // "暂时不需要" 按钮
        var noBtn = new Button
        {
            Content = "❌ 暂时不需要",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(12, 8),
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0)
        };

        // "需要协助" 按钮（主题色高亮）
        var yesBtn = new Button
        {
            Content = "✅ 需要协助",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(12, 8),
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(0x66, 0x00, 0xD4, 0xFF)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0)
        };

        // 按钮行：两列等分
        Grid.SetColumn(noBtn, 0);
        Grid.SetColumn(yesBtn, 1);
        var buttonGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            Margin = new Thickness(0, 12, 0, 0),
            Children = { noBtn, yesBtn }
        };

        // 内容布局
        var content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 4,
            Children =
            {
                titleBlock,
                docNameBlock,
                messageBlock,
                buttonGrid
            }
        };
        panel.Children.Add(content);

        outerBorder.Child = panel;

        // 创建提示窗口（定位到屏幕右下角）
        var window = new Window
        {
            Title = "WPS 协助提示",
            Width = 320,
            Height = 200,
            CanResize = false,
            ShowInTaskbar = false,
            Topmost = true,
            Background = Brushes.Transparent,
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
            SystemDecorations = SystemDecorations.None,
            Content = outerBorder
        };

        // 定位到屏幕右下角（距边缘 20px）
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        var screen = window.Screens.Primary;
        if (screen != null)
        {
            var x = screen.WorkingArea.Right - window.Width - 20;
            var y = screen.WorkingArea.Bottom - window.Height - 20;
            window.Position = new PixelPoint((int)x, (int)y);
        }

        _currentPromptWindow = window;

        // 按钮事件
        yesBtn.Click += async (_, _) =>
        {
            window.Close();
            _currentPromptWindow = null;
            // 启动 Nova 办公助手（语音对话模式，附带 WPS 上下文）
            await StartOfficeAssistantAsync(docTitle);
        };

        noBtn.Click += (_, _) =>
        {
            window.Close();
            _currentPromptWindow = null;
        };

        // 30 秒后自动关闭
        DispatcherTimer.RunOnce(() =>
        {
            if (window != null && _currentPromptWindow == window)
            {
                window.Close();
                _currentPromptWindow = null;
            }
        }, TimeSpan.FromSeconds(30));

        window.Closed += (_, _) =>
        {
            if (_currentPromptWindow == window)
                _currentPromptWindow = null;
        };

        window.Show();
    }

    /// <summary>
    /// 启动 Nova 办公助手（第一阶段：语音对话已删除，改为弹窗提示用户使用 Ctrl+K 唤醒）
    /// </summary>
    /// <param name="docTitle">当前 WPS 文档标题</param>
    private async Task StartOfficeAssistantAsync(string docTitle)
    {
        try
        {
            // 第一阶段：删除语音对话入口，改用通知提示用户通过 Ctrl+K 唤醒后输入指令
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                NotificationService.Show("Nova 办公助手", $"已检测到 WPS 文档：{docTitle}\n请按 Ctrl+K 唤醒 Nova，输入您的需求（如『帮我润色这段文字』)。");
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WpsMonitor] 启动办公助手失败：{ex.Message}");
        }
    }
}
