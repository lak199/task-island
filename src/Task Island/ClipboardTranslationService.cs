using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>简单的文件日志辅助（仅用于诊断 Ctrl+K 问题）</summary>
internal static class DiagLog
{
    private static readonly string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "taskisland_diag.log");
    private static readonly object Lock = new();
    public static void Write(string msg)
    {
        lock (Lock)
        {
            File.AppendAllText(Path, $"{DateTime.Now:HH:mm:ss.fff} {msg}{Environment.NewLine}");
        }
    }
}

/// <summary>
/// 剪贴板翻译服务（V42 重构版）
/// · 监听系统剪贴板变化（Win32 AddClipboardFormatListener）
/// · 监听 Ctrl+Shift+T / Ctrl+Alt+T 全局快捷键
/// · 翻译四级兜底：Windows 翻译 API → MyMemory → AI → 离线词典
/// · 完全异步，绝不在 UI 线程上 .GetResult()（杜绝死锁）
/// </summary>
public class ClipboardTranslationService : IDisposable
{
    // ═══════════════ Win32 常量 ═══════════════
    private const int WM_HOTKEY = 0x0312;
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const int WM_QUIT = 0x0012;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_NOREPEAT = 0x4000;
    private const uint VK_K = 0x4B;          // K
    private const uint VK_T = 0x54;          // T
    private static readonly IntPtr HWND_MESSAGE = new(-3);

    private const int HOTKEY_ID_CtrlK = 9001;
    private const int HOTKEY_ID_CtrlShiftT = 9002;  // 主动翻译当前剪贴板
    private const int HOTKEY_ID_CtrlAltT = 9003;    // 唤起全页翻译（OCR 高级路径）

    // ═══════════════ Win32 P/Invoke ═══════════════

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle, string lpClassName, string lpWindowName,
        uint dwStyle, int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll")]
    private static extern bool IsClipboardFormatAvailable(uint uFormat);

    [DllImport("user32.dll")]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll")]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll")]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("user32.dll")]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalFree(IntPtr hMem);

    private const uint CF_UNICODETEXT = 13;

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int pt_x;
        public int pt_y;
    }

    // ═══════════════ 实例 ═══════════════

    private static ClipboardTranslationService? _instance;
    public static ClipboardTranslationService Instance => _instance ??= new ClipboardTranslationService();

    private Thread? _messageThread;
    private IntPtr _hwnd = IntPtr.Zero;
    private volatile bool _running;

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(8) };

    // 去抖：800ms 内相同文本不重复翻译
    private string _lastTranslatedText = "";
    private long _lastTranslatedTicks;
    private const long DebounceTicks = 800 * 10_000L; // 800ms in 100ns units

    // 共享的剪贴板文本（由 Win32 抓取后缓存，避免在 UI 线程上重复抓取）
    private string _lastClipboardText = "";
    private readonly object _clipboardLock = new();

    // ═══════════════ 事件 ═══════════════

    /// <summary>Ctrl+K 唤醒（已派发到 UI 线程）</summary>
    public event Action? CtrlKPressed;

    /// <summary>请求翻译指定文本（已派发到 UI 线程；text 为空时表示主动唤起全页翻译）</summary>
    public event Action<string>? TranslationRequested;

    /// <summary>请求唤起全页翻译（OCR 高级路径）</summary>
    public event Action? FullPageTranslateRequested;

    // ═══════════════ 公共方法 ═══════════════

    /// <summary>注册全局热键 + 剪贴板监听（启动后台消息循环）</summary>
    public void Register()
    {
        if (_running) return;
        _running = true;

        _messageThread = new Thread(MessageLoop)
        {
            IsBackground = true,
            Name = "ClipboardTranslation_MessageLoop"
        };
        _messageThread.Start();
    }

    /// <summary>主动请求翻译（供程序内部调用，已派发到 UI 线程）</summary>
    public void RequestTranslation(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        Dispatcher.UIThread.Post(() => TranslationRequested?.Invoke(text));
    }

    /// <summary>主动唤起全页翻译</summary>
    public void RequestFullPageTranslate()
    {
        Dispatcher.UIThread.Post(() => FullPageTranslateRequested?.Invoke());
    }

    // ═══════════════ 后台消息循环 ═══════════════

    private void MessageLoop()
    {
        try
        {
            // 必须注册自定义窗口类以接收 WndProc
            var className = "TaskIslandClipboardWindow";
            RegisterWindowClass(className);

            _hwnd = CreateWindowExW(0, className, "TaskIslandClipboard", 0, 0, 0, 0, 0,
                HWND_MESSAGE, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

            if (_hwnd == IntPtr.Zero)
            {
                DiagLog.Write("[ClipboardTranslation] 创建消息窗口失败");
                return;
            }

            // 注册剪贴板监听
            if (!AddClipboardFormatListener(_hwnd))
            {
                DiagLog.Write($"[ClipboardTranslation] AddClipboardFormatListener 失败：{Marshal.GetLastWin32Error()}");
            }



            var ctrlKOk = RegisterHotKey(_hwnd, HOTKEY_ID_CtrlK, MOD_CONTROL | MOD_NOREPEAT, VK_K);
            DiagLog.Write($"[ClipboardTranslation] Ctrl+K 注册结果：{ctrlKOk}，错误码：{(ctrlKOk ? 0 : Marshal.GetLastWin32Error())}");
            if (!ctrlKOk)
                DiagLog.Write("[ClipboardTranslation] Ctrl+K 注册失败，可能被其他程序占用");

            var ctrlShiftTOk = RegisterHotKey(_hwnd, HOTKEY_ID_CtrlShiftT, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_T);
            if (!ctrlShiftTOk)
                DiagLog.Write("[ClipboardTranslation] Ctrl+Shift+T 注册失败");

            var ctrlAltTOk = RegisterHotKey(_hwnd, HOTKEY_ID_CtrlAltT, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_T);
            if (!ctrlAltTOk)
                DiagLog.Write("[ClipboardTranslation] Ctrl+Alt+T 注册失败");

            DiagLog.Write("[ClipboardTranslation] 已启动剪贴板监听 + 全局热键");

            while (_running)
            {
                int ret = GetMessage(out MSG msg, _hwnd, 0, 0);
                if (ret <= 0) break;

                if (msg.message == WM_CLIPBOARDUPDATE)
                {
                    HandleClipboardUpdate();
                }
                else if (msg.message == WM_HOTKEY)
                {
                    int id = msg.wParam.ToInt32();
                    DiagLog.Write($"[ClipboardTranslation] 收到 WM_HOTKEY，ID={id}");
                    if (id == HOTKEY_ID_CtrlK)
                    {
                        DiagLog.Write("[ClipboardTranslation] Ctrl+K 被按下，准备派发到 UI 线程");
                        Dispatcher.UIThread.Post(() =>
                        {
                            DiagLog.Write("[ClipboardTranslation] Ctrl+K 已派发到 UI 线程，触发事件");
                            CtrlKPressed?.Invoke();
                        });
                    }
                    else if (id == HOTKEY_ID_CtrlShiftT)
                    {
                        // 主动翻译当前剪贴板
                        var text = SafeGetClipboardText();
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            Dispatcher.UIThread.Post(() => TranslationRequested?.Invoke(text));
                        }
                    }
                    else if (id == HOTKEY_ID_CtrlAltT)
                    {
                        // 全页翻译
                        Dispatcher.UIThread.Post(() => FullPageTranslateRequested?.Invoke());
                    }
                }

                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[ClipboardTranslation] 消息循环异常：{ex.Message}");
        }
        finally
        {
            try
            {
                if (_hwnd != IntPtr.Zero)
                {
                    RemoveClipboardFormatListener(_hwnd);
                    UnregisterHotKey(_hwnd, HOTKEY_ID_CtrlK);
                    UnregisterHotKey(_hwnd, HOTKEY_ID_CtrlShiftT);
                    UnregisterHotKey(_hwnd, HOTKEY_ID_CtrlAltT);
                    DestroyWindow(_hwnd);
                }
            }
            catch { }
            _hwnd = IntPtr.Zero;
        }
    }

    // ═══════════════ 窗口类注册 ═══════════════

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASS
    {
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
    }

    private const uint CS_HREDRAW = 0x0002;
    private const uint CS_VREDRAW = 0x0001;
    private const uint COLOR_WINDOW = 5;

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassW(ref WNDCLASS lpWndClass);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr hInstance, int lpCursorName);

    private static readonly WndProcDelegate _wndProcDelegate = WndProc;

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private bool _classRegistered;

    private void RegisterWindowClass(string className)
    {
        if (_classRegistered) return;
        var wc = new WNDCLASS
        {
            style = CS_HREDRAW | CS_VREDRAW,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
            cbClsExtra = 0,
            cbWndExtra = 0,
            hInstance = IntPtr.Zero,
            hIcon = IntPtr.Zero,
            hCursor = LoadCursor(IntPtr.Zero, 32512), // IDC_ARROW
            hbrBackground = IntPtr.Zero,
            lpszMenuName = null,
            lpszClassName = className,
        };
        var atom = RegisterClassW(ref wc);
        if (atom == 0)
        {
            DiagLog.Write($"[ClipboardTranslation] RegisterClassW 失败：{Marshal.GetLastWin32Error()}");
        }
        _classRegistered = true;
    }

    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    // ═══════════════ 剪贴板读取 ═══════════════

    private void HandleClipboardUpdate()
    {
        try
        {
            var text = SafeGetClipboardText();
            if (string.IsNullOrWhiteSpace(text)) return;

            var settings = SettingsService.Instance.Settings;
            if (!settings.ClipboardTranslateEnabled) return;

            var trimmed = text.Trim();
            if (trimmed.Length < settings.ClipboardTranslateMinLength) return;
            if (trimmed.Length > settings.ClipboardTranslateMaxLength) return;

            // 去抖：800ms 内相同文本不重复触发
            long now = DateTime.UtcNow.Ticks;
            if (trimmed == _lastTranslatedText && now - _lastTranslatedTicks < DebounceTicks) return;
            _lastTranslatedText = trimmed;
            _lastTranslatedTicks = now;

            // 过滤纯数字/纯符号/纯路径
            if (!LooksLikeTranslatableText(trimmed)) return;

            // 派发到 UI 线程显示气泡
            Dispatcher.UIThread.Post(() => TranslationRequested?.Invoke(trimmed));
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[ClipboardTranslation] 剪贴板更新处理异常：{ex.Message}");
        }
    }

    /// <summary>线程安全地读取剪贴板 Unicode 文本</summary>
    private static string? SafeGetClipboardText()
    {
        try
        {
            if (!IsClipboardFormatAvailable(CF_UNICODETEXT)) return null;

            if (!OpenClipboard(IntPtr.Zero)) return null;
            try
            {
                var hGlobal = GetClipboardData(CF_UNICODETEXT);
                if (hGlobal == IntPtr.Zero) return null;

                var ptr = GlobalLock(hGlobal);
                if (ptr == IntPtr.Zero) return null;
                try
                {
                    return Marshal.PtrToStringUni(ptr);
                }
                finally
                {
                    GlobalUnlock(hGlobal);
                }
            }
            finally
            {
                CloseClipboard();
            }
        }
        catch
        {
            return null;
        }
    }

    /// <summary>判断文本是否值得翻译（过滤纯数字、纯路径、纯代码等）</summary>
    private static bool LooksLikeTranslatableText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (text.Length < 2) return false;

        int letterCount = 0;
        int digitCount = 0;
        int symbolCount = 0;
        int spaceCount = 0;
        int letterTotal = 0;

        foreach (var c in text)
        {
            if (char.IsLetter(c))
            {
                letterTotal++;
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) letterCount++;
            }
            else if (char.IsDigit(c)) digitCount++;
            else if (char.IsWhiteSpace(c)) spaceCount++;
            else symbolCount++;
        }

        // 包含 ASCII 字母（可能是英文/拼音等）
        if (letterCount >= 3) return true;
        // 中文字符（任何 CJK Unified Ideograph）
        foreach (var c in text)
        {
            if (c >= 0x4E00 && c <= 0x9FFF) return true;
        }
        return false;
    }

    // ═══════════════ 翻译四级兜底（异步，绝不阻塞 UI） ═══════════════

    /// <summary>
    /// 异步翻译（V42 重构版）：
    /// Windows 翻译 API → MyMemory → AI → 离线词典
    /// </summary>
    public async Task<string> TranslateAsync(string text, string sourceCode = "auto", string targetCode = "zh-CN", CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";

        // 1) Windows 翻译 API（离线最快，依赖系统语言包）
        try
        {
            var winResult = await WindowsTranslationService.TranslateAsync(text, sourceCode, targetCode, ct);
            if (!string.IsNullOrWhiteSpace(winResult) && !winResult.StartsWith("["))
                return winResult.Trim();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Translate] Windows API 失败：{ex.Message}");
        }

        // 2) MyMemory 在线 API（免费，无需 Key）
        try
        {
            var url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair={(sourceCode == "auto" ? "en" : sourceCode)}|{targetCode}";
            var response = await _http.GetStringAsync(url, ct);
            using var doc = JsonDocument.Parse(response);
            if (doc.RootElement.TryGetProperty("responseData", out var rd) &&
                rd.TryGetProperty("translatedText", out var tt))
            {
                var result = tt.GetString();
                if (!string.IsNullOrWhiteSpace(result) && !result.StartsWith("["))
                    return result.Trim();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Translate] MyMemory 失败：{ex.Message}");
        }

        // 3) AI 兜底已移除（AiAssistantService 已下线），直接进入离线词典
        return TranslatorService.TranslateOffline(text, sourceCode == "auto" ? "en" : sourceCode, targetCode);
    }

    public void Dispose()
    {
        _running = false;
        if (_hwnd != IntPtr.Zero)
        {
            PostMessage(_hwnd, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }
        _http.Dispose();
        GC.SuppressFinalize(this);
    }
}
