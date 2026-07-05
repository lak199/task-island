using System;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// 全局热键服务（Ctrl+K）
/// · 使用 Win32 RegisterHotKey API 实现全局快捷键
/// · 创建消息专用窗口接收 WM_HOTKEY，不依赖窗口焦点
/// · 在独立线程上运行消息循环，全局生效
/// </summary>
public class GlobalHotKeyService : IDisposable
{
    // ═══════════════ Win32 常量 ═══════════════

    private const int WM_HOTKEY = 0x0312;
    private const int WM_QUIT = 0x0012;

    // 热键修饰符
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_NOREPEAT = 0x4000;

    // 虚拟键码：K = 0x4B
    private const uint VK_K = 0x4B;

    // 热键 ID
    private const int HOTKEY_ID_CtrlK = 9001;

    // HWND_MESSAGE：消息专用窗口的父窗口句柄
    private static readonly IntPtr HWND_MESSAGE = new(-3);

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
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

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

    // ═══════════════ 实例成员 ═══════════════

    private static GlobalHotKeyService? _instance;
    /// <summary>单例实例</summary>
    public static GlobalHotKeyService Instance => _instance ??= new GlobalHotKeyService();

    private Thread? _messageThread;
    private IntPtr _hwnd = IntPtr.Zero;
    private volatile bool _running;

    /// <summary>热键触发事件（已在 UI 线程上回调）</summary>
    public event Action? CtrlKPressed;

    private GlobalHotKeyService() { }

    /// <summary>注册全局热键 Ctrl+K（启动后台消息循环）</summary>
    public void Register()
    {
        if (_running) return;
        _running = true;

        _messageThread = new Thread(MessageLoop)
        {
            IsBackground = true,
            Name = "GlobalHotKey_MessageLoop"
        };
        _messageThread.Start();
    }

    /// <summary>后台消息循环线程：创建消息窗口 → 注册热键 → 循环接收</summary>
    private void MessageLoop()
    {
        try
        {
            // 创建消息专用窗口（不可见，仅用于接收 WM_HOTKEY）
            _hwnd = CreateWindowExW(0, "Static", "TaskIslandHotKey", 0, 0, 0, 0, 0,
                HWND_MESSAGE, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

            if (_hwnd == IntPtr.Zero)
            {
                Console.WriteLine("[GlobalHotKey] 创建消息窗口失败");
                return;
            }

            // 注册 Ctrl+K 全局热键
            bool ok = RegisterHotKey(_hwnd, HOTKEY_ID_CtrlK, MOD_CONTROL | MOD_NOREPEAT, VK_K);
            if (!ok)
            {
                Console.WriteLine("[GlobalHotKey] RegisterHotKey 失败，可能已被其他程序占用");
            }

            // 消息循环
            while (_running)
            {
                int ret = GetMessage(out MSG msg, _hwnd, 0, 0);
                if (ret <= 0) break; // WM_QUIT 或错误

                // 处理热键消息
                if (msg.message == WM_HOTKEY && msg.wParam.ToInt32() == HOTKEY_ID_CtrlK)
                {
                    // 转发到 UI 线程
                    Dispatcher.UIThread.Post(() => CtrlKPressed?.Invoke());
                }

                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[GlobalHotKey] 消息循环异常：{ex.Message}");
        }
        finally
        {
            // 清理
            try { UnregisterHotKey(_hwnd, HOTKEY_ID_CtrlK); } catch { }
            try { DestroyWindow(_hwnd); } catch { }
            _hwnd = IntPtr.Zero;
        }
    }

    /// <summary>注销热键并停止消息循环</summary>
    public void Dispose()
    {
        _running = false;
        // 向消息窗口发送 WM_QUIT 以退出 GetMessage 阻塞
        if (_hwnd != IntPtr.Zero)
        {
            PostMessage(_hwnd, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }
        GC.SuppressFinalize(this);
    }
}
