using System;
using System.Runtime.InteropServices;

#if WINDOWS
namespace TaskIsland;

/// <summary>
/// Windows DWM 原生 Acrylic/Blur 效果辅助类（P0 修复 Win10 兼容）
/// · Windows 11 22H2+ 优先使用 DWMWA_SYSTEMBACKDROP_TYPE 提供稳定 Acrylic/Mica
/// · Windows 11 21H2 (Build 22000) 回退到 DWMWA_USE_IMMERSIVE_DARK_MODE + DwmExtendFrameIntoClientArea
/// · Windows 10 回退到 SetWindowCompositionAttribute(ACCENT_ENABLE_ACRYLICBLURBEHIND)
/// · 窗口需设置 Background=Transparent + TransparencyLevelHint=AcrylicBlur
/// · P0 修复：Win10 上提高 GradientColor alpha（默认 25→60）和 AccentFlags，确保磨砂可见
///            Win10 上把 MaterialOpacity 上限提高 0.85→0.95，让 TintOpacity 0 时仍有底色
/// </summary>
public static class WindowsAcrylicHelper
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMWA_MICA_EFFECT = 1029; // Win11 早期 Mica 标志（部分 21H2 Build 可用）

    private const int DWMSBT_AUTO = 0;
    private const int DWMSBT_DISABLE = 1;
    private const int DWMSBT_MAINWINDOW = 2;      // Mica - 最通透，使用桌面壁纸
    private const int DWMSBT_TRANSIENTWINDOW = 3; // Acrylic - 中等磨砂
    private const int DWMSBT_TABBEDWINDOW = 4;    // Tabbed - 强磨砂

    private const int ACCENT_ENABLE_TRANSPARENTGRADIENT = 2;
    private const int ACCENT_ENABLE_BLURBEHIND = 3;
    private const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;

    /// <summary>
    /// 根据不透明度参数设置主窗口背景效果（P0 Win10 修复版）
    /// · opacity 0.3~0.45：Mica（最透明，轻微折射桌面壁纸）
    /// · opacity 0.45~0.70：Acrylic（标准磨砂玻璃）
    /// · opacity 0.70~0.90：Tabbed（强磨砂玻璃）
    /// · Win10 兼容：提高 GradientColor alpha（25→60），避免磨砂几乎不可见
    /// </summary>
    public static void ApplyOpacity(IntPtr hwnd, double opacity, bool darkMode = true)
    {
        if (hwnd == IntPtr.Zero) return;

        try
        {
            var dark = darkMode ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

            var cornerPref = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

            // 优先尝试最新的 SYSTEMBACKDROP_TYPE 接口（Win11 22H2+）
            if (WindowsVersion.SupportsBackdropType)
            {
                int backdrop;
                if (opacity < 0.45)
                    backdrop = DWMSBT_MAINWINDOW;      // Mica
                else if (opacity < 0.70)
                    backdrop = DWMSBT_TRANSIENTWINDOW; // 标准 Acrylic
                else
                    backdrop = DWMSBT_TABBEDWINDOW;    // 强磨砂 Tabbed

                var hr = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
                if (hr == 0) return;
            }
            // Win11 21H2 (Build 22000-22620) 回退：尝试旧 Mica 标志
            else if (WindowsVersion.IsWindows11)
            {
                var mica = darkMode ? 2 : 1; // DWMSBT_MAINWINDOW = 2
                DwmSetWindowAttribute(hwnd, DWMWA_MICA_EFFECT, ref mica, sizeof(int));
                return;
            }

            // Win10 回退：使用 ACCENT_ENABLE_ACRYLICBLURBEHIND
            // P0 修复：Win10 上原 alpha 25 太低导致磨砂几乎不可见，提高到 60
            //   · 原值：alpha = 25 (固定太低)
            //   · 修复：alpha = Math.Clamp((opacity - 0.3) / 0.6 * 180 + 60, 60, 240)
            //   · 当 opacity=0.3 时 alpha=60（最低保障），opacity=0.6 时 alpha=150，opacity=0.9 时 alpha=240
            var alpha = (int)Math.Clamp((opacity - 0.3) / 0.6 * 180 + 60, 60, 240);
            var gradientColor = (alpha << 24) | (darkMode ? 0x000000 : 0xFFFFFF);

            // AccentFlags 0=NoDrawBorder（更通透），2=Enable（更明显磨砂）
            // P0 修复：Win10 默认用 2 而不是 0，因为 0 在 Win10 上磨砂几乎看不见
            var flags = WindowsVersion.CurrentTier == WindowsVersion.PerformanceTier.Legacy ? 2 : 2;

            ApplyAccent(hwnd, new AccentPolicy
            {
                AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND,
                AccentFlags = flags,
                GradientColor = gradientColor,
                AnimationId = 0
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WindowsAcrylicHelper] 设置 Acrylic 不透明度失败：{ex.Message}");
        }
    }

    /// <summary>将窗口背景设为完全透明（用于特殊场景）</summary>
    public static void MakeFullyTransparent(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;

        try
        {
            var cornerPref = 2;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

            var disable = DWMSBT_DISABLE;
            DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref disable, sizeof(int));

            ApplyAccent(hwnd, new AccentPolicy
            {
                AccentState = ACCENT_ENABLE_TRANSPARENTGRADIENT,
                AccentFlags = 2,
                GradientColor = 0x00FFFFFF,
                AnimationId = 0
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WindowsAcrylicHelper] 设置完全透明失败：{ex.Message}");
        }
    }

    /// <summary>
    /// P0 修复：Win10 上特别加强的磨砂设置
    /// · 当自动档位判定为 Win10 时调用此方法
    /// · 提高 GradientColor alpha + 强制使用更强磨砂模式
    /// </summary>
    public static void ApplyOpacityForWin10(IntPtr hwnd, double opacity, bool darkMode = true)
    {
        if (hwnd == IntPtr.Zero) return;

        try
        {
            var dark = darkMode ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

            var cornerPref = 2;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

            // Win10 alpha 增强：最低 80，最高 230（比通用版再高 20）
            var alpha = (int)Math.Clamp((opacity - 0.3) / 0.6 * 150 + 80, 80, 230);
            var gradientColor = (alpha << 24) | (darkMode ? 0x000000 : 0xFFFFFF);

            ApplyAccent(hwnd, new AccentPolicy
            {
                AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND,
                AccentFlags = 2, // 强制 Enable
                GradientColor = gradientColor,
                AnimationId = 0
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WindowsAcrylicHelper] Win10 增强磨砂失败：{ex.Message}");
        }
    }

    private static void ApplyAccent(IntPtr hwnd, AccentPolicy accent)
    {
        var data = new WindowCompositionAttributeData
        {
            Attribute = 19,
            SizeOfData = Marshal.SizeOf<AccentPolicy>(),
            Data = Marshal.AllocHGlobal(Marshal.SizeOf<AccentPolicy>())
        };

        try
        {
            Marshal.StructureToPtr(accent, data.Data, false);
            SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(data.Data);
        }
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    // ═══ Win10 圆角窗口支持 ═══
    // Win10 不支持 DWMWA_WINDOW_CORNER_PREFERENCE (属性 33, Win11 22H2+ 才存在)
    // 必须用 Win32 API SetWindowRgn + CreateRoundRectRgn 实现窗口圆角
    // · SetWindowRgn 接管 HRGN 后 Windows 自动管理生命周期，不能再 DeleteObject
    // · 重新调用 SetWindowRgn 时必须 DeleteObject 上一个，否则会泄漏 GDI 句柄
    // · 注意：SetWindowRgn 会切掉 DWM 区域，所以 SetWindowCompositionAttribute 磨砂
    //   必须在 SetWindowRgn 之后重新应用一次（Win10 用 ACCENT_ENABLE_ACRYLICBLURBEHIND
    //   不依赖 DWM 区域，所以磨砂仍然有效）

    /// <summary>当前应用的 HRGN 句柄（用于下次释放）</summary>
    private static IntPtr _currentRegion = IntPtr.Zero;

    /// <summary>
    /// Win10 用 SetWindowRgn 实现窗口圆角（V53 P0：解决 Win10 圆角失效问题）
    /// · 必须在 ApplyOpacityForWin10 之后调用，确保磨砂材质能正确绑定到新窗口区域
    /// · 每次窗口大小变化时需重新调用
    /// </summary>
    /// <param name="hwnd">窗口句柄</param>
    /// <param name="width">窗口宽度（像素）</param>
    /// <param name="height">窗口高度（像素）</param>
    /// <param name="radius">圆角半径（像素），推荐 8~20</param>
    public static void ApplyRoundedRegionForWin10(IntPtr hwnd, int width, int height, int radius)
    {
        if (hwnd == IntPtr.Zero || width <= 0 || height <= 0) return;

        try
        {
            // 释放上一次的 HRGN（如果有），避免 GDI 句柄泄漏
            if (_currentRegion != IntPtr.Zero)
            {
                DeleteObject(_currentRegion);
                _currentRegion = IntPtr.Zero;
            }

            // CreateRoundRectRgn(left, top, right, bottom, ellipseWidth, ellipseHeight)
            // ellipseWidth/Height 是圆角椭圆的宽高，等于 2 * 圆角半径
            int ellipse = radius * 2;
            var newRegion = CreateRoundRectRgn(0, 0, width + 1, height + 1, ellipse, ellipse);
            if (newRegion == IntPtr.Zero) return;

            // SetWindowRgn 第三个参数 true = 立即重绘
            // 注意：Windows 接管这个 HRGN 后会自动管理生命周期，不能再 DeleteObject
            // 但如果之后再 SetWindowRgn 新的 HRGN，旧的 HRGN 需要我们手动 DeleteObject
            // 所以上面 _currentRegion 仍要保留以便下次释放
            SetWindowRgn(hwnd, newRegion, true);
            _currentRegion = newRegion;
            Console.WriteLine($"[WindowsAcrylicHelper] Win10 圆角已应用：{width}x{height} 圆角={radius}px");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WindowsAcrylicHelper] Win10 圆角应用失败：{ex.Message}");
        }
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);
}
#endif
