using System.IO;
using System.Linq;
using System.Text;
using SkiaSharp;
using Svg.Skia;

// 单文件程序:把 SVG 图标渲染为多尺寸 ICO 文件,供 Inno Setup 安装程序使用
// 用法: dotnet run --project installer\GenerateIcon -- <svgPath> <icoPath>

if (args.Length < 2)
{
    Console.Error.WriteLine("用法: GenerateIcon <input.svg> <output.ico>");
    return 1;
}

string svgPath = args[0];
string icoPath = args[1];

if (!File.Exists(svgPath))
{
    Console.Error.WriteLine($"SVG 文件不存在: {svgPath}");
    return 2;
}

// 确保输出目录存在
var outDir = Path.GetDirectoryName(icoPath);
if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
    Directory.CreateDirectory(outDir);

// 加载 SVG
var svg = new SKSvg();
var picture = svg.Load(svgPath);
if (picture == null)
{
    Console.Error.WriteLine("SVG 解析失败");
    return 3;
}

var rect = svg.Picture?.CullRect ?? picture.CullRect;
if (rect.Width <= 0 || rect.Height <= 0)
{
    Console.Error.WriteLine("SVG 尺寸无效");
    return 4;
}

// 生成多尺寸 PNG(16~256),与项目记忆中 IconHelper 的尺寸集合保持一致
int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
var pngs = sizes.Select(s => RenderSvgToPng(picture, rect, s)).ToArray();

if (pngs.Any(p => p == null))
{
    Console.Error.WriteLine("渲染 PNG 失败");
    return 5;
}

// 打包为 ICO
using var fs = File.Create(icoPath);
WriteIco(fs, sizes, pngs!);

Console.WriteLine($"已生成 ICO: {icoPath}");
Console.WriteLine($"  尺寸集合: {string.Join(", ", sizes)}");
return 0;

// ============== 辅助方法 ==============

// 把 SVG 渲染为指定尺寸的 PNG 字节
static byte[] RenderSvgToPng(SKPicture picture, SKRect rect, int size)
{
    using var bitmap = new SKBitmap(size, size);
    using (var canvas = new SKCanvas(bitmap))
    {
        canvas.Clear(SKColors.Transparent);

        // 居中、等比缩放
        float scale = Math.Min(size / rect.Width, size / rect.Height);
        float dx = (size - rect.Width * scale) / 2f;
        float dy = (size - rect.Height * scale) / 2f;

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

    using var image = SKImage.FromBitmap(bitmap);
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    return data.ToArray();
}

// 写入 Windows ICO 文件格式
static void WriteIco(Stream stream, int[] sizes, byte[][] pngs)
{
    using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);

    // ICONDIR 头
    writer.Write((short)0);              // Reserved
    writer.Write((short)1);             // Type: Icon
    writer.Write((short)sizes.Length);  // Count

    int offset = 6 + 16 * sizes.Length;

    // ICONDIRENTRY 数组
    for (int i = 0; i < sizes.Length; i++)
    {
        byte dim = sizes[i] >= 256 ? (byte)0 : (byte)sizes[i];
        writer.Write(dim);              // Width
        writer.Write(dim);              // Height
        writer.Write((byte)0);           // Colors
        writer.Write((byte)0);           // Reserved
        writer.Write((short)1);         // Planes
        writer.Write((short)32);         // Bit count
        writer.Write(pngs[i].Length);    // Size in bytes
        writer.Write(offset);            // Offset
        offset += pngs[i].Length;
    }

    // 图像数据
    foreach (var png in pngs)
        writer.Write(png);

    writer.Flush();
}
