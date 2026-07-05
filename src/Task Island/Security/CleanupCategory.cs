using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TaskIsland;

/// <summary>
/// 清理分类（V36）
/// · 表示一类可清理的文件（如"用户临时文件"、"浏览器缓存"）
/// · 包含通俗显示名、通俗描述、风险等级
/// · 路径采集器：在扫描时返回此类对应的所有安全路径
/// </summary>
public class CleanupCategory
{
    /// <summary>唯一标识（用于内部查找）</summary>
    public string Key { get; set; } = "";

    /// <summary>通俗显示名（带 emoji 前缀）</summary>
    public string DisplayName { get; set; } = "";

    /// <summary>通俗描述 + 清理后果说明（适合非专业用户阅读）</summary>
    public string Description { get; set; } = "";

    /// <summary>风险等级："safe" = 安全 / "caution" = 谨慎</summary>
    public string RiskLevel { get; set; } = "safe";

    /// <summary>路径采集器（扫描时调用，返回此类对应的所有路径）</summary>
    public Func<List<string>> PathCollector { get; set; } = () => new List<string>();
}

/// <summary>
/// 浏览器缓存目录查找器（V36）
/// · 自动检测 Chrome / Edge / Firefox / Brave 等浏览器的缓存目录
/// · 路径可能不存在（用户未安装），返回前已过滤
/// </summary>
public static class BrowserCacheHelper
{
    /// <summary>获取所有已安装浏览器的缓存目录</summary>
    public static List<string> GetAllBrowserCacheDirs()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        var candidates = new List<string>
        {
            // Chrome
            Path.Combine(localAppData, @"Google\Chrome\User Data\Default\Cache"),
            Path.Combine(localAppData, @"Google\Chrome\User Data\Default\Code Cache"),
            // Edge
            Path.Combine(localAppData, @"Microsoft\Edge\User Data\Default\Cache"),
            Path.Combine(localAppData, @"Microsoft\Edge\User Data\Default\Code Cache"),
            // Firefox（profile 路径复杂，使用 Cache 通用名）
            Path.Combine(roaming, @"Mozilla\Firefox\Profiles"),
            // Brave
            Path.Combine(localAppData, @"BraveSoftware\Brave-Browser\User Data\Default\Cache"),
            Path.Combine(localAppData, @"BraveSoftware\Brave-Browser\User Data\Default\Code Cache"),
        };

        return candidates.Where(Directory.Exists).ToList();
    }
}

/// <summary>
/// 预置的清理分类集合（V36）
/// · 6 个核心分类，覆盖日常清理需求的 80%
/// · 全部使用通俗语言描述，适合非专业用户
/// </summary>
public static class CleanupCategoryPresets
{
    /// <summary>获取所有预置分类</summary>
    public static List<CleanupCategory> GetAll() => new()
    {
        new CleanupCategory
        {
            Key = "user_temp",
            DisplayName = "🗑 用户临时文件",
            Description = "系统和软件用完会丢掉的草稿文件，删了会重新生成。一般可以放心清理。",
            RiskLevel = "safe",
            PathCollector = () => SafeGetPaths(new[]
            {
                Path.GetTempPath(),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp"),
            }),
        },
        new CleanupCategory
        {
            Key = "browser_cache",
            DisplayName = "🌐 浏览器缓存",
            Description = "浏览器为了加速访问保存的图片/脚本副本。删了后访问网页会重新下载，可能短暂变慢。",
            RiskLevel = "safe",
            PathCollector = () => SafeGetPaths(BrowserCacheHelper.GetAllBrowserCacheDirs()),
        },
        new CleanupCategory
        {
            Key = "thumbnail_cache",
            DisplayName = "🖼 缩略图缓存",
            Description = "资源管理器为图片/视频自动生成的预览图，删了会重新生成，不影响原文件。",
            RiskLevel = "safe",
            PathCollector = () => SafeGetPaths(new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Microsoft", "Windows", "Explorer"),
            }),
        },
        new CleanupCategory
        {
            Key = "system_logs",
            DisplayName = "📋 系统日志",
            Description = "Windows 记录诊断信息的文件，普通用户基本不需要。删除不影响日常使用。",
            RiskLevel = "safe",
            PathCollector = () => SafeGetPaths(new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Microsoft", "Windows", "WER"),
            }),
        },
        new CleanupCategory
        {
            Key = "recycle_bin",
            DisplayName = "♻️ 回收站",
            Description = "回收站里的所有文件（不区分来源）。清空后无法从回收站恢复，请确认无重要文件。",
            RiskLevel = "caution",
            // 回收站是特殊处理：PathCollector 返回空列表，由 DiskCleanupService 特殊处理
            PathCollector = () => new List<string>(),
        },
        new CleanupCategory
        {
            Key = "recent_files",
            DisplayName = "📌 最近访问记录",
            Description = "资源管理器「快速访问」里记录的最近打开文件位置，删除后只是历史消失，文件不受影响。",
            RiskLevel = "safe",
            PathCollector = () => SafeGetPaths(new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Microsoft", "Windows", "Recent"),
            }),
        },
    };

    /// <summary>过滤出真实存在的目录（V36：接受 IEnumerable<string>，兼容 List 和数组）</summary>
    private static List<string> SafeGetPaths(IEnumerable<string> candidates)
        => candidates.Where(Directory.Exists).ToList();
}
