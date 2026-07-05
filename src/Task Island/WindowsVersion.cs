using System;
using System.Runtime.InteropServices;

#if WINDOWS
namespace TaskIsland;

/// <summary>
/// Windows 版本检测辅助类（P0 修复 Win10 兼容）
/// · 区分 Windows 10 / 11（Build 22000 为 Win11 起始版本）
/// · 区分 DWM 能力（Win10 21H2 才有部分 Acrylic，Win11 22H2 才有 DWMWA_SYSTEMBACKDROP_TYPE）
/// · 性能档位：根据 Build 版本推断硬件支持等级，用于降级渲染
/// </summary>
public static class WindowsVersion
{
    /// <summary>当前 Windows 主版本（10 / 11）</summary>
    public static readonly int MajorVersion;

    /// <summary>当前 Windows Build 号（Win10 1903=18362，Win11 21H2=22000）</summary>
    public static readonly int BuildNumber;

    /// <summary>是否支持 DWMWA_SYSTEMBACKDROP_TYPE（Win11 22H2 Build 22621+ 才稳定支持）</summary>
    public static readonly bool SupportsBackdropType;

    /// <summary>是否支持 Mica（Win11 21H2 Build 22000+）</summary>
    public static readonly bool SupportsMica;

    /// <summary>是否支持 Accent Acrylic（Win10 1903+ 全支持）</summary>
    public static readonly bool SupportsAccentAcrylic = true;

    /// <summary>是否为 Windows 11（Build >= 22000）</summary>
    public static readonly bool IsWindows11;

    /// <summary>是否为低性能档位（用于渲染降级）
    /// · Win10 1809 及以下：旧 DWM，强制软渲染
    /// · Win10 1903+：硬件合成但效果较慢
    /// · Win11 22H2+：完整硬件 Acrylic 加速
    /// </summary>
    public static readonly PerformanceTier CurrentTier;

    public enum PerformanceTier
    {
        /// <summary>Win10 早期（1809 以前）：完全软渲染，必须降级</summary>
        Legacy,
        /// <summary>Win10 1903+：部分硬件加速，谨慎使用磨砂</summary>
        Win10Standard,
        /// <summary>Win11 21H2 (Build 22000+)：Mica 支持</summary>
        Win11Mica,
        /// <summary>Win11 22H2+ (Build 22621+)：完整 Acrylic 硬件加速</summary>
        Win11FullAcrylic,
    }

    static WindowsVersion()
    {
        try
        {
            // 通过 RtlGetVersion（比 Environment.OSVersion 更可靠，避免被 manifest 欺骗）
            var version = new RTL_OSVERSIONINFOW();
            version.OSVersionInfoSize = (uint)Marshal.SizeOf<RTL_OSVERSIONINFOW>();
            if (RtlGetVersion(ref version) == 0)
            {
                MajorVersion = (int)version.MajorVersion;
                BuildNumber = (int)version.BuildNumber;
            }
            else
            {
                MajorVersion = Environment.OSVersion.Version.Major;
                BuildNumber = Environment.OSVersion.Version.Build;
            }
        }
        catch
        {
            MajorVersion = Environment.OSVersion.Version.Major;
            BuildNumber = Environment.OSVersion.Version.Build;
        }

        IsWindows11 = BuildNumber >= 22000;
        SupportsMica = BuildNumber >= 22000;
        SupportsBackdropType = BuildNumber >= 22621;

        // 性能档位判定
        if (BuildNumber >= 22621)
            CurrentTier = PerformanceTier.Win11FullAcrylic;
        else if (BuildNumber >= 22000)
            CurrentTier = PerformanceTier.Win11Mica;
        else if (BuildNumber >= 18362)
            CurrentTier = PerformanceTier.Win10Standard;
        else
            CurrentTier = PerformanceTier.Legacy;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RTL_OSVERSIONINFOW
    {
        public uint OSVersionInfoSize;
        public uint MajorVersion;
        public uint MinorVersion;
        public uint BuildNumber;
        public uint PlatformId;
        public uint CSDVersion;
        public uint ServicePackMajor;
        public uint ServicePackMinor;
        public uint SuiteMask;
        public uint ProductType;
        public byte Reserved;
    }

    [DllImport("ntdll.dll", SetLastError = true)]
    private static extern int RtlGetVersion(ref RTL_OSVERSIONINFOW lpVersionInformation);
}
#endif
