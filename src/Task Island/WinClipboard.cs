using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace TaskIsland;

/// <summary>
/// 轻量级 Win32 剪贴板封装（V42）
/// · 不依赖 System.Windows.Forms，避免引入 Forms 依赖
/// · 专为设置/读取纯文本设计（CF_UNICODETEXT）
/// · 调用方必须确保在 STA 线程上运行
/// </summary>
public static class WinClipboard
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr hMem);

    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;

    /// <summary>将纯文本写入剪贴板（调用方须在 STA 线程）</summary>
    public static bool SetText(string text)
    {
        if (text == null) return false;

        try
        {
            if (!OpenClipboard(IntPtr.Zero)) return false;
            try
            {
                EmptyClipboard();

                // 字符串字节数（含 \0 终止符的 UTF-16 LE 字节数）
                int bytes = (text.Length + 1) * 2;
                var hGlobal = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)(uint)bytes);
                if (hGlobal == IntPtr.Zero) return false;

                var ptr = GlobalLock(hGlobal);
                if (ptr == IntPtr.Zero)
                {
                    GlobalFree(hGlobal);
                    return false;
                }

                try
                {
                    Marshal.Copy(System.Text.Encoding.Unicode.GetBytes(text + "\0"), 0, ptr, bytes);
                }
                finally
                {
                    GlobalUnlock(hGlobal);
                }

                if (SetClipboardData(CF_UNICODETEXT, hGlobal) == IntPtr.Zero)
                {
                    GlobalFree(hGlobal);
                    return false;
                }

                return true;
            }
            finally
            {
                CloseClipboard();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WinClipboard] SetText 失败：{ex.Message}");
            return false;
        }
    }

    /// <summary>从剪贴板读取纯文本（调用方须在 STA 线程）</summary>
    public static string? GetText()
    {
        try
        {
            if (!OpenClipboard(IntPtr.Zero)) return null;
            try
            {
                // 通过更稳定的 Win32 方式（不走 GlobalLock）—— 直接用 GetClipboardData
                var hGlobal = ClipboardNativeMethods.GetClipboardData(CF_UNICODETEXT);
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
        catch (Exception ex)
        {
            Console.WriteLine($"[WinClipboard] GetText 失败：{ex.Message}");
            return null;
        }
    }

    private static class ClipboardNativeMethods
    {
        [DllImport("user32.dll")]
        public static extern IntPtr GetClipboardData(uint uFormat);
    }
}
