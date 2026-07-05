using System;
using System.Runtime.InteropServices;

namespace TaskIslandInstaller;

/// <summary>
/// 原生 Windows MessageBox 封装
/// · 不依赖 WPF / WinForms
/// </summary>
public static class NativeMessageBox
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    /// <summary>显示消息框（不关心返回值）</summary>
    public static void Show(string text, string caption, uint type = 0)
    {
        MessageBoxW(IntPtr.Zero, text, caption, type);
    }

    /// <summary>显示消息框并返回用户选择（IDYES=6, IDNO=7, IDCANCEL=2, IDOK=1）</summary>
    public static int ShowWithResult(string text, string caption, uint type = 0)
    {
        return MessageBoxW(IntPtr.Zero, text, caption, type);
    }
}
