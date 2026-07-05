using System;
using System.IO;
using System.Linq;
using System.Text;
using SkiaSharp;
using Svg.Skia;
#if WINDOWS
using System.Drawing;
using System.Runtime.Versioning;
#endif

namespace TaskIsland;

/// <summary>
/// 应用图标加载器
/// · 把用户提供的 SVG 图标渲染为 Windows 多尺寸 ICO / Avalonia 位图
/// · 用于系统托盘图标、窗口图标、文件关联图标
/// </summary>
public static class IconHelper
{
    private const string IconFileName = "app-icon.svg";

    /// <summary>V44：用户提供的多尺寸 ICO 文件名（优先于 SVG，最清晰可靠）</summary>
    private const string IcoFileName = "app-icon.ico";

    /// <summary>加载应用图标为 Avalonia Bitmap（默认 256×256）</summary>
    public static Avalonia.Media.Imaging.Bitmap? LoadAppBitmap(int size = 256)
    {
        // V44：优先从 .ico 文件加载位图（SkiaSharp 支持 ICO 解码）
        var icoPath = FindIcoPath();
        if (!string.IsNullOrEmpty(icoPath))
        {
            try
            {
                using var fs = File.OpenRead(icoPath);
                return new Avalonia.Media.Imaging.Bitmap(fs);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[IconHelper] 从 ICO 加载位图失败，回退 SVG：{ex.Message}");
            }
        }

        // 回退：从 SVG 渲染
        var path = FindIconPath();
        byte[]? png;

        if (!string.IsNullOrEmpty(path))
        {
            png = RenderSvgToPng(path, size);
        }
        else
        {
            // 第一阶段：未找到 SVG，使用默认 TI 字母兜底
            png = RenderFallbackPng(size);
        }

        if (png == null || png.Length == 0) return null;

        var stream = new MemoryStream(png);
        return new Avalonia.Media.Imaging.Bitmap(stream);
    }

    /// <summary>生成包含多尺寸（16~256）的 ICO 流，Windows 会自动选择最清晰的尺寸</summary>
    public static Stream? LoadAppIconStream()
    {
        // V44：优先直接使用用户提供的 .ico 文件（多尺寸，Windows 自动选最清晰尺寸）
        var icoPath = FindIcoPath();
        if (!string.IsNullOrEmpty(icoPath))
        {
            try
            {
                Console.WriteLine($"[IconHelper] 使用 ICO 文件作为图标源：{icoPath}");
                return File.OpenRead(icoPath);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[IconHelper] 读取 ICO 失败，回退 SVG 渲染：{ex.Message}");
            }
        }

        // 回退：从 SVG 渲染生成 ICO（原有逻辑）
        var path = FindIconPath();

        try
        {
            var sizes = new[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
            byte[][] pngs;

            if (!string.IsNullOrEmpty(path))
            {
                // 优先使用 SVG 渲染
                pngs = sizes.Select(s => RenderSvgToPng(path, s)).ToArray()!;
                if (pngs.Any(p => p == null || p.Length == 0))
                {
                    // 任一尺寸失败 → 全部回退到默认 TI 字母图标
                    Console.WriteLine("[IconHelper] SVG 渲染部分失败，使用 TI 字母兜底图标");
                    pngs = sizes.Select(s => RenderFallbackPng(s)).ToArray();
                }
            }
            else
            {
                // 未找到 SVG 文件 → 全部回退到默认 TI 字母图标
                Console.WriteLine("[IconHelper] 使用 TI 字母兜底图标（SVG 缺失）");
                pngs = sizes.Select(s => RenderFallbackPng(s)).ToArray();
            }

            return CreateIcoStream(sizes, pngs);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[IconHelper] 生成 ICO 失败：{ex.Message}");
            return null;
        }
    }

    /// <summary>按优先级搜索图标文件路径（第一阶段：增强日志，失败时回退到默认图标）</summary>
    private static string? FindIconPath()
    {
        var candidates = new[]
        {
            // 发布/输出目录（复制到 Assets）
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", IconFileName),
            // 开发时从项目根目录的 ICONS 文件夹查找新版 logo
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "ICONS", "icons", "logo.svg"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "ICONS", "icons", "logo.svg"),
            // 兼容旧版文件名
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "ICONS", "icons", "页面 1.svg"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "ICONS", "icons", "页面 1.svg"),
        };

        foreach (var candidate in candidates)
        {
            try
            {
                var full = Path.GetFullPath(candidate);
                if (File.Exists(full))
                {
                    Console.WriteLine($"[IconHelper] 找到图标文件：{full}");
                    return full;
                }
            }
            catch { /* 忽略路径解析错误 */ }
        }

        Console.WriteLine($"[IconHelper] ✗ 未找到任何应用图标文件（搜索了 {candidates.Length} 个候选路径）");
        return null;
    }

    /// <summary>V44：查找用户提供的 .ico 文件路径（优先于 SVG）</summary>
    /// <remarks>ICO 文件由 csproj 的 Content 项复制到输出目录的 Assets/Icons/ 下</remarks>
    private static string? FindIcoPath()
    {
        var candidates = new[]
        {
            // 输出目录（Content 复制到 Assets/Icons/）
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "Icons", IcoFileName),
            // 输出目录根（兼容直接放置）
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, IcoFileName),
            // 开发时项目目录
            Path.Combine(AppContext.BaseDirectory, "Assets", "Icons", IcoFileName),
        };

        foreach (var candidate in candidates)
        {
            try
            {
                var full = Path.GetFullPath(candidate);
                if (File.Exists(full))
                {
                    Console.WriteLine($"[IconHelper] 找到 ICO 文件：{full}");
                    return full;
                }
            }
            catch { /* 忽略路径解析错误 */ }
        }
        return null;
    }

    /// <summary>使用 Skia + Svg.Skia 把 SVG 渲染为高质量 PNG 字节</summary>
    /// <remarks>
    /// V41 修复：很多设计稿导出的 SVG 包含大量空白 viewBox，直接等比缩放会导致有效内容
    /// 在 16×16/32×32 小图标里只剩几个像素。这里先渲染到中间位图并自动裁剪到非透明内容边界，
    /// 再缩放到目标尺寸，确保托盘/窗口图标在任何尺寸下都清晰可辨。
    /// </remarks>
    private static byte[]? RenderSvgToPng(string path, int size)
    {
        try
        {
            var svg = new SKSvg();
            var picture = svg.Load(path);
            if (picture == null)
            {
                Console.WriteLine("[IconHelper] SVG 解析失败");
                return null;
            }

            var rect = svg.Picture?.CullRect ?? picture.CullRect;
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                Console.WriteLine("[IconHelper] SVG 尺寸无效");
                return null;
            }

            // ═══ V41 关键修复：裁剪到实际非透明内容边界 ═══
            // 先按原始 viewBox 比例渲染到足够大的中间位图，保证精度
            const int canvasSize = 512;
            SKRect contentBounds;
            using (var tempBitmap = new SKBitmap(canvasSize, canvasSize))
            {
                using (var canvas = new SKCanvas(tempBitmap))
                {
                    canvas.Clear(SKColors.Transparent);

                    float scale = Math.Min(canvasSize / rect.Width, canvasSize / rect.Height);
                    float dx = (canvasSize - rect.Width * scale) / 2f;
                    float dy = (canvasSize - rect.Height * scale) / 2f;

                    canvas.Translate(dx, dy);
                    canvas.Scale(scale);

                    using var paint = new SKPaint
                    {
                        IsAntialias = true,
                        FilterQuality = SKFilterQuality.High,
                    };
                    canvas.DrawPicture(picture, paint);
                    canvas.Flush();
                }

                contentBounds = ComputeContentBounds(tempBitmap);
                if (contentBounds.Width <= 0 || contentBounds.Height <= 0)
                {
                    Console.WriteLine("[IconHelper] SVG 内容全透明，回退到完整 viewBox");
                    contentBounds = new SKRect(0, 0, canvasSize, canvasSize);
                }
            }

            // 最终目标位图：先裁剪到内容，再居中、等比缩放到目标尺寸
            using var finalBitmap = new SKBitmap(size, size);
            using (var canvas = new SKCanvas(finalBitmap))
            {
                canvas.Clear(SKColors.Transparent);

                // 内容边界框在 canvasSize 坐标系中的尺寸
                float contentW = contentBounds.Width;
                float contentH = contentBounds.Height;

                // 计算把内容框完整塞进 size×size 的缩放比例
                float targetScale = Math.Min(size / contentW, size / contentH);

                // 以内容中心为锚点，缩放后居中绘制
                float scaledW = contentW * targetScale;
                float scaledH = contentH * targetScale;
                float dx = (size - scaledW) / 2f;
                float dy = (size - scaledH) / 2f;

                // 从原始渲染坐标系到目标坐标系的变换：
                // 1) 平移使内容边界左上角到原点
                // 2) 缩放到目标尺寸
                // 3) 平移到目标中心
                canvas.Translate(dx, dy);
                canvas.Scale(targetScale);
                canvas.Translate(-contentBounds.Left, -contentBounds.Top);

                // 重新绘制原始 SVG（高品质缩放）
                float previewScale = Math.Min(canvasSize / rect.Width, canvasSize / rect.Height);
                float previewDx = (canvasSize - rect.Width * previewScale) / 2f;
                float previewDy = (canvasSize - rect.Height * previewScale) / 2f;
                canvas.Translate(previewDx, previewDy);
                canvas.Scale(previewScale);

                using var paint = new SKPaint
                {
                    IsAntialias = true,
                    FilterQuality = SKFilterQuality.High,
                };
                canvas.DrawPicture(picture, paint);
                canvas.Flush();
            }

            using var image = SKImage.FromBitmap(finalBitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            if (data == null)
            {
                Console.WriteLine("[IconHelper] PNG 编码失败");
                return null;
            }

            return data.ToArray();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[IconHelper] 渲染 SVG 图标失败：{ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 计算位图中非透明像素的边界框（V41）
    /// · 用于自动裁剪 SVG 空白边缘，确保图标内容最大化利用目标尺寸
    /// </summary>
    private static SKRect ComputeContentBounds(SKBitmap bitmap)
    {
        int minX = bitmap.Width, minY = bitmap.Height, maxX = 0, maxY = 0;
        bool found = false;

        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Alpha > 10) // 忽略几乎透明的像素，抗锯齿边缘允许少量透明
                {
                    if (x < minX) minX = x;
                    if (y < minY) minY = y;
                    if (x > maxX) maxX = x;
                    if (y > maxY) maxY = y;
                    found = true;
                }
            }
        }

        if (!found) return SKRect.Empty;

        // 留出 2% 边距，避免贴边裁剪导致边缘被切掉
        int margin = Math.Max(2, (int)(Math.Max(bitmap.Width, bitmap.Height) * 0.02));
        minX = Math.Max(0, minX - margin);
        minY = Math.Max(0, minY - margin);
        maxX = Math.Min(bitmap.Width - 1, maxX + margin);
        maxY = Math.Min(bitmap.Height - 1, maxY + margin);

        return new SKRect(minX, minY, maxX + 1, maxY + 1);
    }

    /// <summary>把多组 PNG 数据打包成 Windows ICO 格式</summary>
    private static Stream CreateIcoStream(int[] sizes, byte[][] pngs)
    {
        var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);

        // ICONDIR
        writer.Write((short)0);          // Reserved
        writer.Write((short)1);          // Type: Icon
        writer.Write((short)sizes.Length); // Count

        int offset = 6 + 16 * sizes.Length;

        // ICONDIRENTRY
        for (int i = 0; i < sizes.Length; i++)
        {
            byte dim = sizes[i] >= 256 ? (byte)0 : (byte)sizes[i];
            writer.Write(dim);           // Width
            writer.Write(dim);           // Height
            writer.Write((byte)0);       // Colors
            writer.Write((byte)0);       // Reserved
            writer.Write((short)1);      // Planes
            writer.Write((short)32);     // Bit count
            writer.Write(pngs[i].Length);// Size in bytes
            writer.Write(offset);        // Offset
            offset += pngs[i].Length;
        }

        // Image data
        foreach (var png in pngs)
            writer.Write(png);

        writer.Flush();
        ms.Position = 0;
        return ms;
    }

    /// <summary>
    /// 兜底：使用 Skia 绘制"TI"字母默认图标（紫色渐变圆角矩形 + 白色"TI"文字）
    /// · 当用户提供的 SVG 图标缺失或加载失败时，保证至少显示一个可识别的图标
    /// </summary>
    private static byte[] RenderFallbackPng(int size)
    {
        using var bitmap = new SKBitmap(size, size);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);

            // 圆角矩形背景（紫色渐变：#6A5AE0 → #00D4FF）
            using (var rectPaint = new SKPaint
            {
                IsAntialias = true,
                Shader = SKShader.CreateLinearGradient(
                    new SKPoint(0, 0),
                    new SKPoint(size, size),
                    new[] { SKColor.Parse("#6A5AE0"), SKColor.Parse("#00D4FF") },
                    new[] { 0f, 1f },
                    SKShaderTileMode.Clamp)
            })
            {
                float r = size * 0.22f;
                var rect = new SKRoundRect(new SKRect(0, 0, size, size), r);
                canvas.DrawRoundRect(rect, rectPaint);
            }

            // 绘制"TI"字母（白色 + 字体粗细）
            using (var textPaint = new SKPaint
            {
                IsAntialias = true,
                Color = SKColors.White,
                TextSize = size * 0.55f,
                TextAlign = SKTextAlign.Center,
                Typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold),
                FilterQuality = SKFilterQuality.High
            })
            {
                // 垂直居中（SKPaint.FontMetrics 计算基线）
                var metrics = textPaint.FontMetrics;
                float textY = size / 2f - (metrics.Ascent + metrics.Descent) / 2f;
                canvas.DrawText("TI", size / 2f, textY, textPaint);
            }

            canvas.Flush();
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data?.ToArray() ?? Array.Empty<byte>();
    }

#if WINDOWS
    /// <summary>提取 Windows 文件关联图标并转为 Avalonia Bitmap</summary>
    [SupportedOSPlatform("windows")]
    public static Avalonia.Media.Imaging.Bitmap? ExtractIcon(string filePath, int size = 32)
    {
        try
        {
            if (!File.Exists(filePath))
                return null;

            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(filePath);
            if (icon == null)
                return null;

            using var bitmap = icon.ToBitmap();
            using var ms = new MemoryStream();
            bitmap.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            ms.Position = 0;
            return new Avalonia.Media.Imaging.Bitmap(ms);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[IconHelper] 提取文件图标失败：{ex.Message}");
            return null;
        }
    }
#endif

    /// <summary>文件无图标时，返回扩展名/文件名首字母作为回退显示</summary>
    public static string GetInitial(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "?";

        try
        {
            var ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
            if (!string.IsNullOrEmpty(ext))
                return ext[..Math.Min(2, ext.Length)];

            var name = Path.GetFileNameWithoutExtension(path);
            if (!string.IsNullOrEmpty(name))
                return name[..1].ToUpperInvariant();
        }
        catch { }

        return "?";
    }
}
