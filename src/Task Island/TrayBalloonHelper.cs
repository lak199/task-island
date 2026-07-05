using System;
using System.Runtime.InteropServices;

namespace TaskIsland;

/// <summary>
/// Windows 系统托盘气泡通知辅助类
/// · 作为 Avalonia 自定义通知窗口的兜底方案
/// · 即使自定义窗口被遮挡或定位失败，托盘气泡也能提示用户
/// </summary>
#if WINDOWS
internal static class TrayBalloonHelper
{
    // Win32 API 常量
    private const int NIM_ADD = 0x00000000;
    private const int NIM_MODIFY = 0x00000001;
    private const int NIM_DELETE = 0x00000002;
    private const int NIF_MESSAGE = 0x00000001;
    private const int NIF_ICON = 0x00000002;
    private const int NIF_TIP = 0x00000004;
    private const int NIF_INFO = 0x00000010;
    private const int NIIF_WARNING = 0x00000002;
    private const int NIIF_ERROR = 0x00000003;

    /// <summary>托盘通知数据结构</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public int dwInfoFlags;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        int dwExStyle,
        string lpClassName,
        string lpWindowName,
        int dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    /// <summary>
    /// 显示系统托盘气泡通知
    /// </summary>
    /// <param name="title">标题</param>
    /// <param name="message">正文</param>
    /// <param name="isError">是否为错误/危险级别（红色图标）</param>
    public static void Show(string title, string message, bool isError = true)
    {
        try
        {
            // 创建一个不可见的消息窗口作为托盘图标的宿主
            IntPtr hWnd = CreateWindowEx(
                0, "STATIC", "TaskIslandTrayHost",
                unchecked((int)0x80000000), // WS_POPUP
                0, 0, 0, 0,
                IntPtr.Zero, IntPtr.Zero,
                GetModuleHandle(string.Empty),
                IntPtr.Zero);

            if (hWnd == IntPtr.Zero)
            {
                Console.WriteLine("[TrayBalloon] 创建宿主窗口失败");
                return;
            }

            var nid = new NOTIFYICONDATA
            {
                cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATA)),
                hWnd = hWnd,
                uID = 0x1,
                uFlags = NIF_INFO | NIF_TIP | NIF_ICON,
                hIcon = IntPtr.Zero,
                szTip = "Task Island",
                szInfo = message.Length > 255 ? message[..255] : message,
                szInfoTitle = title.Length > 63 ? title[..63] : title,
                dwInfoFlags = isError ? NIIF_ERROR : NIIF_WARNING,
                uTimeoutOrVersion = 15000 // 15 秒
            };

            // 添加并显示气泡
            if (Shell_NotifyIcon(NIM_ADD, ref nid))
            {
                Shell_NotifyIcon(NIM_MODIFY, ref nid);
                Console.WriteLine("[TrayBalloon] 托盘气泡通知已显示");
            }
            else
            {
                Console.WriteLine("[TrayBalloon] 添加托盘图标失败");
            }

            // 清理：延迟移除图标并销毁宿主窗口
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                System.Threading.Thread.Sleep(16000);
                Shell_NotifyIcon(NIM_DELETE, ref nid);
                DestroyWindow(hWnd);
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[TrayBalloon] 显示托盘气泡失败：{ex.Message}");
        }
    }
}
#else
internal static class TrayBalloonHelper
{
    public static void Show(string title, string message, bool isError = true)
    {
        // 非 Windows 平台不执行
    }
}
#endif
