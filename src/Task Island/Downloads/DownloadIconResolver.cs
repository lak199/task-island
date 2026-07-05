using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace TaskIsland;

/// <summary>
/// 进程 → 应用图标解析器
/// · 根据进程 ID 获取其 .exe 路径，然后提取 32x32 图标保存到临时目录
/// · 缓存：同一进程只提取一次（避免重复 IO）
/// · 失败时返回 null（UI 层降级为默认图标）
/// </summary>
public static class DownloadIconResolver
{
    /// <summary>进程路径缓存（PID → .exe 路径）</summary>
    private static readonly ConcurrentDictionary<int, string?> _processPathCache = new();

    /// <summary>已保存的图标路径缓存（进程路径 → 临时 PNG 路径）</summary>
    private static readonly ConcurrentDictionary<string, string?> _iconPathCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>默认图标缓存目录（避免污染用户临时目录）</summary>
    private static readonly string IconCacheDir = Path.Combine(
        Path.GetTempPath(),
        "TaskIsland",
        "AppIcons");

    static DownloadIconResolver()
    {
        try
        {
            Directory.CreateDirectory(IconCacheDir);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DownloadIcon] 创建图标缓存目录失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 获取指定进程对应的应用图标路径
    /// · 如果进程已退出或图标提取失败，返回 null
    /// · 返回的路径是 PNG 格式（直接被 Avalonia Image 加载）
    /// </summary>
    public static string? GetIconPathForProcess(int processId)
    {
        try
        {
            // 1) 通过 PID 拿到 .exe 路径
            var exePath = GetProcessPath(processId);
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return null;

            // 2) 检查缓存
            if (_iconPathCache.TryGetValue(exePath, out var cached)) return cached;

            // 3) 提取图标并保存为 PNG
            var pngPath = ExtractIconToPng(exePath);
            _iconPathCache[exePath] = pngPath;
            return pngPath;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DownloadIcon] 解析进程 {processId} 图标失败：{ex.Message}");
            return null;
        }
    }

    /// <summary>获取进程的可执行文件路径（带缓存）</summary>
    private static string? GetProcessPath(int processId)
    {
        if (_processPathCache.TryGetValue(processId, out var cached)) return cached;

        string? path = null;
        try
        {
            using var proc = Process.GetProcessById(processId);
            path = proc.MainModule?.FileName;
        }
        catch
        {
            // 进程已退出或权限不足
            path = null;
        }

        _processPathCache[processId] = path;
        return path;
    }

    /// <summary>
    /// 从 .exe 提取 32x32 图标并保存为 PNG
    /// · 使用 System.Drawing.Icon.ExtractAssociatedIcon（兼容旧 .NET Framework 习惯用法）
    /// · 失败时降级为 null（UI 显示默认占位符）
    /// </summary>
    private static string? ExtractIconToPng(string exePath)
    {
        try
        {
            using var icon = Icon.ExtractAssociatedIcon(exePath);
            if (icon == null) return null;

            // 目标 PNG 路径（基于 exe 路径的 hash，避免冲突）
            using var sha = System.Security.Cryptography.SHA1.Create();
            var hash = BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(exePath)))
                .Replace("-", "").Substring(0, 16);
            var pngPath = Path.Combine(IconCacheDir, $"{hash}.png");

            // 缓存命中
            if (File.Exists(pngPath)) return pngPath;

            // 转换 Icon → Bitmap → PNG
            using var bmp = icon.ToBitmap();
            bmp.Save(pngPath, ImageFormat.Png);
            return pngPath;
        }
        catch (Exception ex)
        {
            // 某些系统 exe（受保护）可能无法提取 → 静默失败
            Console.WriteLine($"[DownloadIcon] 提取图标失败（{Path.GetFileName(exePath)}）：{ex.Message}");
            return null;
        }
    }

    /// <summary>清理图标缓存（应用退出时调用）</summary>
    public static void ClearCache()
    {
        _processPathCache.Clear();
        _iconPathCache.Clear();
        try
        {
            if (Directory.Exists(IconCacheDir))
            {
                foreach (var f in Directory.GetFiles(IconCacheDir))
                {
                    try { File.Delete(f); } catch { }
                }
            }
        }
        catch { }
    }
}
