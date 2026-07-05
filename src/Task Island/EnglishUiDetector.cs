using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// 英文界面检测服务
/// · 定时检测当前活动窗口标题与 UI 文本
/// · 当英文占比超过阈值时，弹出右下角磨砂玻璃询问窗或自动翻译
/// · 避免对同一窗口重复提示（记录忽略/翻译的窗口句柄与时间）
/// </summary>
public class EnglishUiDetector : IDisposable
{
    public static EnglishUiDetector Instance { get; } = new();

    // 检测间隔：2 秒一次，兼顾实时性与 CPU 占用
    private static readonly TimeSpan DetectInterval = TimeSpan.FromSeconds(2);

    // 英文判定阈值：字母字符数 > 20 且占总字符比例 > 50%
    private const int MinEnglishChars = 20;
    private const double EnglishRatioThreshold = 0.5;

    // 同一窗口句柄被忽略后，15 分钟内不再提示
    private static readonly TimeSpan IgnoreCooldown = TimeSpan.FromMinutes(15);

    private Timer? _timer;
    private bool _isRunning;
    private IntPtr _lastDetectedHwnd = IntPtr.Zero;
    private DateTime _lastPromptTime = DateTime.MinValue;
    private readonly Dictionary<IntPtr, DateTime> _ignoredHandles = new();
    private readonly object _lock = new();

    /// <summary>检测到英文界面事件（参数：窗口句柄、标题、文本样本）</summary>
    public event Action<IntPtr, string, string>? EnglishUiDetected;

    private EnglishUiDetector() { }

    /// <summary>启动检测</summary>
    public void Start()
    {
        if (_isRunning) return;
        _isRunning = true;

        _timer = new Timer(_ => _ = DetectAsync(), null, TimeSpan.Zero, DetectInterval);
        Console.WriteLine("[EnglishUiDetector] 英文界面检测已启动");
    }

    /// <summary>停止检测</summary>
    public void Stop()
    {
        if (!_isRunning) return;
        _isRunning = false;

        _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        _timer?.Dispose();
        _timer = null;
        Console.WriteLine("[EnglishUiDetector] 英文界面检测已停止");
    }

    /// <summary>单次检测</summary>
    private async Task DetectAsync()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return;

            // 获取窗口标题
            string title = GetWindowTitle(hwnd);
            if (string.IsNullOrWhiteSpace(title)) return;

            // V40：先以窗口标题快速判断；标题不像英文时，使用 OCR 识别屏幕文字二次确认
            var combined = title;
            if (!IsMostlyEnglish(combined))
            {
                try
                {
                    // 优先 OCR 截图识别网页/窗口中的英文
                    var ocrLines = await OcrHelper.CaptureForegroundWindowTextAsync();
                    if (ocrLines.Count > 0)
                    {
                        combined = title + " " + string.Join(" ", ocrLines);
                    }
                    else
                    {
                        // OCR 无结果时回退到 UI Automation
                        var captured = TranslateService.Instance.CaptureForegroundWindowItems();
                        if (captured.Count > 0)
                        {
                            combined = title + " " + string.Join(" ", captured.Select(c => c.English));
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[EnglishUiDetector] 捕获文本失败：{ex.Message}");
                }

                if (!IsMostlyEnglish(combined)) return;
            }

            // 过滤任务岛自身窗口，避免自翻译
            var lowerTitle = title.ToLowerInvariant();
            if (lowerTitle.Contains("task island") || lowerTitle.Contains("aura") || lowerTitle.Contains("任务岛"))
                return;

            // 冷却与去重检查
            lock (_lock)
            {
                if (_ignoredHandles.TryGetValue(hwnd, out var ignoredAt) &&
                    DateTime.Now - ignoredAt < IgnoreCooldown)
                {
                    return;
                }

                // 同一窗口短时间内不重复提示
                if (hwnd == _lastDetectedHwnd && DateTime.Now - _lastPromptTime < IgnoreCooldown)
                    return;
            }

            // 触发事件（到 UI 线程处理弹窗/自动翻译）
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                try
                {
                    OnEnglishUiDetected(hwnd, title, combined);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[EnglishUiDetector] UI 处理异常：{ex.Message}");
                }
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EnglishUiDetector] 检测异常：{ex.Message}");
        }
    }

    /// <summary>判断文本是否包含大量英文</summary>
    private static bool IsMostlyEnglish(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;

        int letterCount = 0;
        int totalCount = 0;

        foreach (char c in text)
        {
            if (char.IsLetter(c))
            {
                totalCount++;
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))
                    letterCount++;
            }
        }

        return letterCount >= MinEnglishChars &&
               totalCount > 0 &&
               (double)letterCount / totalCount > EnglishRatioThreshold;
    }

    /// <summary>获取窗口标题</summary>
    private static string GetWindowTitle(IntPtr hwnd)
    {
        try
        {
            int length = GetWindowTextLength(hwnd);
            if (length <= 0) return string.Empty;

            var buffer = new char[length + 1];
            GetWindowText(hwnd, buffer, buffer.Length);
            return new string(buffer).Trim('\0');
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EnglishUiDetector] 获取窗口标题失败：{ex.Message}");
            return string.Empty;
        }
    }

    /// <summary>英文界面检测到的统一处理（V42 重构）</summary>
    /// <remarks>
    /// 旧逻辑：弹"是否翻译"询问窗或自动翻译整页
    /// 新逻辑：只发 Toast 通知，**不再弹窗**——用户翻译时手动复制即可
    /// 因为剪贴板翻译（V42 ClipboardTranslationService）已经覆盖了"划词翻译"需求，
    /// OCR 整页翻译保留在 Ctrl+Alt+T 快捷键中。
    /// </remarks>
    private void OnEnglishUiDetected(IntPtr hwnd, string title, string sample)
    {
        _lastDetectedHwnd = hwnd;
        _lastPromptTime = DateTime.Now;

        // V42：简化为只发通知，不再弹窗
        // · 用户可通过 Ctrl+Shift+T 翻译剪贴板内容
        // · 用户可通过 Ctrl+Alt+T 唤起全页翻译
        NotificationService.Show(
            "Aura 翻译",
            $"检测到英文界面：{title}\n复制文字后自动翻译，或按 Ctrl+Shift+T 手动触发");

        EnglishUiDetected?.Invoke(hwnd, title, sample);
    }





    /// <summary>
    /// 自动执行翻译并以沉浸式覆盖层显示
    /// · 在原文字下方直接渲染译文，类似浏览器翻译插件
    /// · V41 改为不新建独立翻译窗口
    /// </summary>
    public async Task AutoTranslateAsync()
    {
        try
        {
            // V41 修复：原 CaptureForegroundWindowBlocks 内部用 .GetAwaiter().GetResult()
            // 同步阻塞等待 OCR 的 await，导致在 UI 线程上死锁（OCR 任务需要切回 UI 线程）。
            // 改为直接 await 异步 OCR 接口，从根本上避免死锁。
            var blocks = await TranslateService.Instance.CaptureForegroundWindowBlocksAsync().ConfigureAwait(false);
            if (blocks == null || blocks.Count == 0)
            {
                NotificationService.Show("Aura 翻译", "未识别到可翻译文本");
                return;
            }

            await ImmersiveTranslationOverlay.ShowAsync(blocks).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EnglishUiDetector] 自动翻译失败：{ex.Message}");
            NotificationService.Show("Aura 翻译", $"自动翻译失败：{ex.Message}");
        }
    }

    public void Dispose()
    {
        Stop();
        GC.SuppressFinalize(this);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, char[] lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);
}
