using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using DrawingSize = System.Drawing.Size;

namespace TaskIsland;

/// <summary>
/// Windows 自带 OCR 辅助类（V41）
/// · 使用 Windows.Media.Ocr 识别屏幕截图中的文字
/// · 无需额外安装 Tesseract，依赖系统已安装的语言包
/// · 当前优先识别英文，自动过滤过短/无字母文本
/// · 新增返回文字块屏幕坐标，支持沉浸式原位置翻译
/// </summary>
public static class OcrHelper
{
    /// <summary>
    /// 对当前前台窗口截图并执行 OCR，返回识别到的文本段落列表
    /// </summary>
    public static async Task<List<string>> CaptureForegroundWindowTextAsync()
    {
        var blocks = await CaptureForegroundWindowBlocksAsync();
        return blocks.Select(b => b.Text).ToList();
    }

    /// <summary>
    /// 对当前前台窗口截图并执行 OCR，返回带屏幕坐标的文本块列表（V41 新增）
    /// </summary>
    public static async Task<List<ScreenTextBlock>> CaptureForegroundWindowBlocksAsync()
    {
        var result = new List<ScreenTextBlock>();

        try
        {
            var hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return result;

            // 获取前台窗口矩形
            if (!NativeMethods.GetWindowRect(hwnd, out var rect)) return result;
            int width = rect.Right - rect.Left;
            int height = rect.Bottom - rect.Top;
            if (width <= 0 || height <= 0) return result;

            // 限制最大截图尺寸，避免超大窗口导致内存/性能问题
            const int MaxWidth = 2560;
            const int MaxHeight = 1440;
            if (width > MaxWidth) width = MaxWidth;
            if (height > MaxHeight) height = MaxHeight;

            using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.CopyFromScreen(rect.Left, rect.Top, 0, 0, new DrawingSize(width, height), CopyPixelOperation.SourceCopy);
            }

            var blocks = await RecognizeBlocksAsync(bitmap);
            // 将截图相对坐标转换为屏幕绝对坐标
            foreach (var block in blocks)
            {
                var b = block.Bounds;
                block.Bounds = new Rect(
                    b.X + rect.Left,
                    b.Y + rect.Top,
                    b.Width,
                    b.Height);
                result.Add(block);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[OcrHelper] 截图 OCR 失败：{ex.Message}");
        }

        return result;
    }

    /// <summary>
    /// 对指定 Bitmap 执行 OCR，返回文本列表
    /// </summary>
    public static async Task<List<string>> RecognizeAsync(Bitmap bitmap)
    {
        var blocks = await RecognizeBlocksAsync(bitmap);
        return blocks.Select(b => b.Text).ToList();
    }

    /// <summary>
    /// 对指定 Bitmap 执行 OCR，返回带坐标的文本块列表（V41 新增）
    /// </summary>
    public static async Task<List<ScreenTextBlock>> RecognizeBlocksAsync(Bitmap bitmap)
    {
        var result = new List<ScreenTextBlock>();
        if (bitmap == null) return result;

        try
        {
            using var stream = new MemoryStream();
            bitmap.Save(stream, ImageFormat.Png);
            stream.Position = 0;

            var decoder = await BitmapDecoder.CreateAsync(stream.AsRandomAccessStream());
            var frame = await decoder.GetSoftwareBitmapAsync();
            using var softwareBitmap = SoftwareBitmap.Convert(frame, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);

            // 优先使用英文识别，回退到用户首选语言
            var engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en"))
                ?? OcrEngine.TryCreateFromUserProfileLanguages();

            if (engine == null)
            {
                Console.WriteLine("[OcrHelper] 无法创建 OCR 引擎，请确保系统已安装英文语言包。");
                return result;
            }

            var ocrResult = await engine.RecognizeAsync(softwareBitmap);
            if (ocrResult == null) return result;

            foreach (var line in ocrResult.Lines)
            {
                var text = line.Text?.Trim();
                if (IsValidText(text))
                {
                    var wfRect = GetLineBounds(line);
                    result.Add(new ScreenTextBlock
                    {
                        Text = text!,
                        Bounds = new Rect(wfRect.X, wfRect.Y, wfRect.Width, wfRect.Height),
                    });
                }
            }

            Console.WriteLine($"[OcrHelper] OCR 识别到 {result.Count} 行文本");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[OcrHelper] OCR 识别失败：{ex.Message}");
        }

        return result;
    }

    /// <summary>从 OcrLine 的所有 Word 边界框合并得到整行边界框</summary>
    private static Windows.Foundation.Rect GetLineBounds(OcrLine line)
    {
        if (line == null || line.Words == null || line.Words.Count == 0)
            return new Windows.Foundation.Rect(0, 0, 0, 0);

        double minX = double.MaxValue;
        double minY = double.MaxValue;
        double maxX = double.MinValue;
        double maxY = double.MinValue;

        foreach (var word in line.Words)
        {
            var r = word.BoundingRect;
            if (r.X < minX) minX = r.X;
            if (r.Y < minY) minY = r.Y;
            if (r.X + r.Width > maxX) maxX = r.X + r.Width;
            if (r.Y + r.Height > maxY) maxY = r.Y + r.Height;
        }

        return new Windows.Foundation.Rect(minX, minY, maxX - minX, maxY - minY);
    }

    /// <summary>过滤无意义文本</summary>
    private static bool IsValidText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length < 2) return false;
        return text.Any(char.IsLetter);
    }

    private static class NativeMethods
    {
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }
    }
}
