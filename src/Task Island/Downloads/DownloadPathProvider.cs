using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace TaskIsland;

/// <summary>
/// 下载目录提供者
/// · 负责获取所有需要监控的下载目录
/// · 默认包含系统 Downloads（通过 SHGetKnownFolderPath FOLDERID_Downloads）
/// · 用户可在设置中添加自定义目录
/// </summary>
public static class DownloadPathProvider
{
#if WINDOWS
    /// <summary>FOLDERID_Downloads 的 GUID（{374DE290-123F-4565-9164-39C4925E467B}）</summary>
    private static readonly Guid FOLDERID_Downloads = new("374DE290-123F-4565-9164-39C4925E467B");

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(
        [MarshalAs(UnmanagedType.LPStruct)] Guid rfid,
        uint dwFlags,
        IntPtr hToken,
        out IntPtr ppszPath);

    [DllImport("ole32.dll")]
    private static extern void CoTaskMemFree(IntPtr pv);
#endif

    /// <summary>获取系统 Downloads 目录（通过 SHGetKnownFolderPath）</summary>
    public static string GetSystemDownloadsPath()
    {
#if WINDOWS
        try
        {
            int hr = SHGetKnownFolderPath(FOLDERID_Downloads, 0, IntPtr.Zero, out IntPtr ppszPath);
            if (hr == 0 && ppszPath != IntPtr.Zero)
            {
                var path = Marshal.PtrToStringUni(ppszPath) ?? "";
                CoTaskMemFree(ppszPath);
                if (!string.IsNullOrEmpty(path)) return path;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DownloadPath] SHGetKnownFolderPath 失败：{ex.Message}");
        }
#endif
        // Fallback：使用 Environment.SpecialFolder.UserProfile + Downloads
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var fallback = Path.Combine(profile, "Downloads");
        return Directory.Exists(fallback) ? fallback : profile;
    }

    /// <summary>获取所有需要监控的下载目录（系统默认 + 用户自定义）</summary>
    /// <param name="userCustomPaths">用户在设置中添加的自定义目录</param>
    /// <returns>去重后的目录列表</returns>
    public static IReadOnlyList<string> GetWatchDirectories(IList<string>? userCustomPaths = null)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sysPath = GetSystemDownloadsPath();
        if (!string.IsNullOrEmpty(sysPath)) result.Add(sysPath);

        // 桌面目录（部分用户默认下载到桌面）
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        if (!string.IsNullOrEmpty(desktop)) result.Add(desktop);

        if (userCustomPaths != null)
        {
            foreach (var p in userCustomPaths)
            {
                if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p))
                    result.Add(p);
            }
        }

        return new List<string>(result);
    }
}
