using System;
using System.Runtime.InteropServices;

namespace TaskIslandInstaller;

/// <summary>
/// Windows 原生 API 包装类
/// · V2.0.1：新增 DwmSetWindowAttribute 用于启用 Win11 原生窗口圆角
/// · 仅在 Windows 11 22H2+（build 22621+）有效
/// · V52 P0 修复：增加 RtlGetVersion 用于精确获取 Windows Build（绕过 .NET 6+ 的 compatibility mode 干扰）
///   并增加 SetWindowRoundedCorners 静态方法，自动根据 Build 决定是否调用 DWM
/// </summary>
internal static class NativeMethods
{
    /// <summary>
    /// 设置 DWM 窗口属性
    /// · DWMWA_WINDOW_CORNER_PREFERENCE (33): 窗口圆角偏好
    ///   - DWMWCP_DEFAULT = 1
    ///   - DWMWCP_DONOTROUND = 0
    ///   - DWMWCP_ROUND = 2（标准圆角）
    ///   - DWMWCP_ROUNDSMALL = 3（小圆角）
    /// </summary>
    [DllImport("dwmapi.dll", PreserveSig = true)]
    public static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attribute,
        ref int pvAttribute,
        int cbAttribute);

    /// <summary>
    /// 获取真实 Windows 版本（绕过 application manifest 兼容性映射）
    /// · .NET 6+ 的 Environment.OSVersion 在有 application manifest 声明 Windows 10 兼容时
    ///   会被映射为 Windows 8，导致误判 Win10 为 Win8
    /// · RtlGetVersion 直接向 ntdll 查询真实版本，不受 manifest 影响
    /// </summary>
    [DllImport("ntdll.dll", SetLastError = true)]
    private static extern int RtlGetVersion(ref OSVERSIONINFOEX lpVersionInformation);

    [StructLayout(LayoutKind.Sequential)]
    private struct OSVERSIONINFOEX
    {
        public int dwOSVersionInfoSize;
        public int dwMajorVersion;
        public int dwMinorVersion;
        public int dwBuildNumber;
        public int dwPlatformId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szCSDVersion;
        public ushort wServicePackMajor;
        public ushort wServicePackMinor;
        public ushort wSuiteMask;
        public byte wProductType;
        public byte wReserved;
    }

    /// <summary>
    /// 获取真实的 Windows Build Number
    /// · Win10 1507 = 10240，Win10 22H2 = 19045
    /// · Win11 21H2 = 22000，Win11 22H2 = 22621，Win11 23H2 = 22631
    /// · DWMWA_WINDOW_CORNER_PREFERENCE 在 Win11 22H2+（build 22621+）才支持
    /// </summary>
    public static int GetRealWindowsBuild()
    {
        try
        {
            var osvi = new OSVERSIONINFOEX { dwOSVersionInfoSize = Marshal.SizeOf(typeof(OSVERSIONINFOEX)) };
            if (RtlGetVersion(ref osvi) == 0)
            {
                return osvi.dwBuildNumber;
            }
        }
        catch { }
        // 兜底：使用 .NET 内置（可能被 manifest 映射为 6.2/8.0，但仍能区分 Win10/11）
        return Environment.OSVersion.Version.Build;
    }

    /// <summary>
    /// V52 P0 修复：设置窗口圆角（Win11 22H2+ 用 DWM；其他版本跳过）
    /// · Win10 Build < 22000：跳过（不支持 DWM 圆角，应用 Avalonia 自身 CornerRadius=20 已够用）
    /// · Win11 Build >= 22621：调用 DWMWA_WINDOW_CORNER_PREFERENCE = ROUND
    /// · Build 22000 ~ 22620：跳过（不支持 DWM 圆角属性，调用会失败）
    /// </summary>
    public static void SetWindowRoundedCorners(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        int build = GetRealWindowsBuild();
        // Win11 22H2 (build 22621) 起才支持 DWMWA_WINDOW_CORNER_PREFERENCE
        if (build < 22621) return;

        try
        {
            int preference = 2; // DWMWCP_ROUND
            const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
        }
        catch
        {
            // 静默失败：圆角是装饰性，缺失不影响功能
        }
    }

    /// <summary>
    /// 获取 Avalonia 窗口的 Win32 Handle
    /// · Avalonia 11 的 Window 没有公开 Handle 属性，需要通过 TryGetPlatformHandle 拿
    /// </summary>
    public static IntPtr GetWindowHandle(Avalonia.Controls.Window window)
    {
        try
        {
            if (window.TryGetPlatformHandle() is { } handle)
                return handle.Handle;
        }
        catch { }
        return IntPtr.Zero;
    }
}
