using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace TaskIsland;

/// <summary>
/// 清理扫描结果（V36）
/// · 表示一个 CleanupCategory 在扫描后的实际大小和文件数
/// </summary>
public class CleanupScanResult
{
    public string CategoryKey { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Description { get; set; } = "";
    public string RiskLevel { get; set; } = "safe";
    public long TotalSize { get; set; }
    public int FileCount { get; set; }
    public List<string> Paths { get; set; } = new();

    /// <summary>人类可读的大小（"123.4 MB"）</summary>
    public string SizeText => DownloadItem.FormatBytes(TotalSize);
}

/// <summary>
/// 磁盘清理服务（V36）
/// · 异步扫描所有 CleanupCategory 的实际大小和文件数
/// · 异步清理选中的分类（走回收站，可恢复）
/// · 严格白名单：禁止扫描/清理 Windows、Program Files 等关键目录
/// · 长时间操作通过 CancellationToken 支持取消
/// </summary>
public class DiskCleanupService
{
    /// <summary>单例实例</summary>
    public static DiskCleanupService Instance { get; } = new();

    /// <summary>严禁扫描/清理的关键目录（前缀匹配）</summary>
    private static readonly string[] ForbiddenPaths = new[]
    {
        @"C:\Windows",
        @"C:\Program Files",
        @"C:\Program Files (x86)",
        @"C:\ProgramData",
        @"C:\System32",
        @"C:\Boot",
        @"C:\Recovery",
    };

    private DiskCleanupService() { }

    /// <summary>异步扫描所有分类
    /// · 支持真实进度报告：每完成一个分类报告一次（0~100）
    /// · 进度 = 已完成分类数 / 总分类数 * 100</summary>
    /// <param name="ct">取消令牌</param>
    /// <param name="progress">进度回调（0~100 百分比）</param>
    /// <returns>Key=CategoryKey, Value=CleanupScanResult</returns>
    public async Task<Dictionary<string, CleanupScanResult>> ScanAsync(CancellationToken ct, IProgress<int>? progress = null)
    {
        var results = new Dictionary<string, CleanupScanResult>();
        var categories = CleanupCategoryPresets.GetAll();
        int total = categories.Count;
        int done = 0;

        foreach (var cat in categories)
        {
            if (ct.IsCancellationRequested) break;

            try
            {
                var result = await ScanCategoryAsync(cat, ct);
                if (result != null)
                {
                    results[cat.Key] = result;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DiskCleanup] 扫描 {cat.Key} 失败：{ex.Message}");
            }

            done++;
            // 真实进度：按已完成分类数计算（留 5% 给最终汇总，避免过早到 100%）
            int pct = (int)(done * 95.0 / Math.Max(1, total));
            progress?.Report(pct);
        }

        progress?.Report(100);
        return results;
    }

    /// <summary>
    /// 异步扫描指定盘符下的可清理垃圾总大小（V40）
    /// · 仅统计路径位于目标盘符的分类文件
    /// · 返回总字节数
    /// </summary>
    public async Task<long> ScanDriveSizeAsync(string driveLetter, CancellationToken ct = default)
    {
        long total = 0;
        var driveRoot = $"{driveLetter.Trim().TrimEnd(':', '\\', '/')}:\\";

        foreach (var cat in CleanupCategoryPresets.GetAll())
        {
            if (ct.IsCancellationRequested) break;

            try
            {
                var rawPaths = cat.PathCollector();
                var safePaths = rawPaths
                    .Where(p => !IsForbidden(p))
                    .Where(p => IsPathOnDrive(p, driveRoot))
                    .ToList();

                if (safePaths.Count == 0) continue;

                foreach (var path in safePaths)
                {
                    if (ct.IsCancellationRequested) break;
                    try
                    {
                        var (sz, _) = CalcDirSize(path, ct);
                        total += sz;
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[DiskCleanup] 扫描 {path} 失败：{ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DiskCleanup] 扫描分类 {cat.Key} 失败：{ex.Message}");
            }
        }

        return total;
    }

    /// <summary>判断路径是否位于指定盘符下</summary>
    private static bool IsPathOnDrive(string path, string driveRoot)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            return fullPath.StartsWith(driveRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>扫描单个分类</summary>
    private Task<CleanupScanResult?> ScanCategoryAsync(CleanupCategory cat, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            // 回收站特殊处理
            if (cat.Key == "recycle_bin")
            {
                return new CleanupScanResult
                {
                    CategoryKey = cat.Key,
                    DisplayName = cat.DisplayName,
                    Description = cat.Description,
                    RiskLevel = cat.RiskLevel,
                    TotalSize = RecycleBinHelper.GetRecycleBinSize(),
                    FileCount = -1,  // 不统计文件数（性能考虑）
                    Paths = new List<string>(),
                };
            }

            // 收集所有路径并过滤
            var rawPaths = cat.PathCollector();
            var safePaths = rawPaths.Where(p => !IsForbidden(p)).ToList();
            if (safePaths.Count == 0)
            {
                return new CleanupScanResult
                {
                    CategoryKey = cat.Key,
                    DisplayName = cat.DisplayName,
                    Description = cat.Description,
                    RiskLevel = cat.RiskLevel,
                    TotalSize = 0,
                    FileCount = 0,
                    Paths = new List<string>(),
                };
            }

            long totalSize = 0;
            int fileCount = 0;
            foreach (var path in safePaths)
            {
                if (ct.IsCancellationRequested) break;
                try
                {
                    var (sz, cnt) = CalcDirSize(path, ct);
                    totalSize += sz;
                    fileCount += cnt;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[DiskCleanup] 扫描路径 {path} 失败：{ex.Message}");
                }
            }

            return new CleanupScanResult
            {
                CategoryKey = cat.Key,
                DisplayName = cat.DisplayName,
                Description = cat.Description,
                RiskLevel = cat.RiskLevel,
                TotalSize = totalSize,
                FileCount = fileCount,
                Paths = safePaths,
            };
        }, ct);
    }

    /// <summary>异步清理选中的分类</summary>
    /// <param name="categoryKey">要清理的分类 Key</param>
    /// <param name="progress">进度回调（已删除的文件数）</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>实际删除/移入回收站的文件数</returns>
    public async Task<int> CleanupAsync(string categoryKey, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var cat = CleanupCategoryPresets.GetAll().FirstOrDefault(c => c.Key == categoryKey);
        if (cat == null) return 0;

        // 回收站特殊处理
        if (categoryKey == "recycle_bin")
        {
            return await Task.Run(() => RecycleBinHelper.EmptyRecycleBin(), ct);
        }

        var paths = cat.PathCollector().Where(p => !IsForbidden(p)).ToList();
        int cleaned = 0;

        foreach (var path in paths)
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                var n = await Task.Run(() => SafeDeleteDir(path, ct), ct);
                cleaned += n;
                progress?.Report(cleaned);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DiskCleanup] 清理 {path} 失败：{ex.Message}");
            }
        }

        return cleaned;
    }

    /// <summary>检查路径是否在禁止名单内（前缀匹配）</summary>
    private static bool IsForbidden(string path)
    {
        try
        {
            var full = Path.GetFullPath(path).TrimEnd('\\').ToLowerInvariant();
            return ForbiddenPaths.Any(f =>
                full.StartsWith(f.TrimEnd('\\').ToLowerInvariant(), StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return true;  // 解析失败 → 拒绝
        }
    }

    /// <summary>递归计算目录大小和文件数</summary>
    private static (long size, int count) CalcDirSize(string dir, CancellationToken ct)
    {
        long size = 0;
        int count = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (ct.IsCancellationRequested) break;
                try
                {
                    size += new FileInfo(f).Length;
                    count++;
                }
                catch { }
            }
        }
        catch { }
        return (size, count);
    }

    /// <summary>递归删除目录下所有文件（走回收站）</summary>
    private static int SafeDeleteDir(string dir, CancellationToken ct)
    {
        int n = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (ct.IsCancellationRequested) break;
                try
                {
                    if (RecycleBinHelper.MoveToRecycleBin(f))
                    {
                        n++;
                    }
                }
                catch { }
            }
        }
        catch { }
        return n;
    }
}
