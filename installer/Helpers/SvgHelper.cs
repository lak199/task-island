using System;
using System.Collections.Concurrent;
using System.IO;
using Avalonia.Media.Imaging;

namespace TaskIslandInstaller;

/// <summary>
/// 应用图标加载辅助类（V52 P0 修复 2026-07-05：移除 SkiaSharp/Svg.Skia 依赖）
/// · 原版用 Svg.Skia 解析 SVG → 触发 SkiaSharp native 调用
/// · self-extract 阶段 libSkiaSharp.dll 加载时 ACCESS_VIOLATION 进程崩溃
/// · 现改为直接加载 app-icon.ico（用户提供的多尺寸 ICO：16/24/32/48/64/128/256）
/// · 完全使用 Avalonia 内置 Bitmap API（基于 libpng + Windows Imaging Component 系统组件）
/// · 不依赖任何第三方 native 库，启动零风险
/// </summary>
internal static class SvgHelper
{
    /// <summary>应用图标文件名（ICO 格式，V52 P0 修复：从 SVG 改为 ICO）</summary>
    private const string AppIconFileName = "app-icon.ico";

    // V52 P0 性能优化：缓存加载后的 ICO 位图（单次加载，多尺寸复用）
    private static Bitmap? _appBitmap;
    private static readonly object _appBitmapLock = new();
    private static string? _appBitmapPath;

    // V52 P0 性能优化：缓存指定尺寸的渲染结果
    private static readonly ConcurrentDictionary<int, Bitmap> _bitmapCache = new();

    /// <summary>
    /// 加载应用图标为位图
    /// V52 P0：直接从 ICO 文件加载，不调用任何第三方 native 库
    /// </summary>
    public static Bitmap? LoadAppIcon(int size)
    {
        // 1. 命中缓存直接返回
        if (_bitmapCache.TryGetValue(size, out var cached) && cached != null)
            return cached;

        // 2. 加载主位图
        var bitmap = LoadOrGetAppBitmap();
        if (bitmap == null)
        {
            // 找不到图标时直接返回 null，由调用方决定如何处理（不显示图标 vs 占位）
            Console.WriteLine("[IcoHelper] 未找到 app-icon.ico，返回 null");
            return null;
        }

        // 3. 缩放到目标尺寸
        try
        {
            // 如果目标尺寸与原图一致，直接返回
            if (bitmap.PixelSize.Width == size && bitmap.PixelSize.Height == size)
            {
                _bitmapCache[size] = bitmap;
                return bitmap;
            }

            // 否则用 Avalonia 内置的 Bitmap.CreateScaled（纯托管实现）
            // 注意：CreateScaled 在 Avalonia 11.1.0 中可用
            var scaled = bitmap.CreateScaledBitmap(new Avalonia.PixelSize(size, size), Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
            if (scaled != null)
            {
                _bitmapCache[size] = scaled;
                return scaled;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[IcoHelper] 缩放图标失败：{ex.Message}");
        }

        // 4. 缩放失败时回退到原图
        _bitmapCache[size] = bitmap;
        return bitmap;
    }

    /// <summary>V52 P0：加载并缓存主位图（线程安全）</summary>
    private static Bitmap? LoadOrGetAppBitmap()
    {
        var path = FindAppIconPath();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return null;

        if (_appBitmap != null && _appBitmapPath == path) return _appBitmap;
        lock (_appBitmapLock)
        {
            if (_appBitmap != null && _appBitmapPath == path) return _appBitmap;
            try
            {
                // V52 P0 关键修复：使用 Avalonia 内置 Bitmap（系统 API，不依赖第三方 native）
                _appBitmap = new Bitmap(path);
                _appBitmapPath = path;
                Console.WriteLine($"[IcoHelper] 已加载图标：{path}，原始尺寸 { _appBitmap.PixelSize.Width}x{_appBitmap.PixelSize.Height}");
                return _appBitmap;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[IcoHelper] 图标加载失败：{ex.Message}");
                return null;
            }
        }
    }

    /// <summary>
    /// 查找应用图标路径：优先执行目录，再回退到项目 Assets 目录
    /// </summary>
    private static string? FindAppIconPath()
    {
        try
        {
            var baseDir = AppContext.BaseDirectory;
            // 1. 优先同目录 app-icon.ico
            var path = Path.Combine(baseDir, AppIconFileName);
            if (File.Exists(path))
                return path;

            // 2. Assets 目录（兼容旧版）
            path = Path.Combine(baseDir, "Assets", AppIconFileName);
            if (File.Exists(path))
                return path;

            // 3. 设计时/开发环境回退
            var projectDir = Path.GetFullPath(Path.Combine(baseDir, "..", "..", ".."));
            path = Path.Combine(projectDir, AppIconFileName);
            if (File.Exists(path))
                return path;

            return null;
        }
        catch
        {
            return null;
        }
    }
}
