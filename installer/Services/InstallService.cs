using System;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TaskIslandInstaller.Services;

/// <summary>
/// 安装服务：负责下载/解压主程序、创建快捷方式、写注册表、生成卸载程序
/// V53 P0：仅支持从 GitHub Releases 下载主程序的在线安装模式
/// </summary>
public class InstallService
{
    /// <summary>当前进度回调（0-100）</summary>
    public event Action<int>? ProgressChanged;

    /// <summary>状态文本回调</summary>
    public event Action<string>? StatusChanged;

    /// <summary>是否允许取消</summary>
    private CancellationTokenSource? _cts;

    /// <summary>当前安装上下文</summary>
    private InstallContext? _context;

    /// <summary>执行安装</summary>
    public async Task<bool> InstallAsync(InstallContext context)
    {
        _cts = new CancellationTokenSource();
        _context = context;
        var token = _cts.Token;

        try
        {
            ReportStatus("正在准备安装...");
            ReportProgress(0);

            // 1. 清理旧目录（P2-20 修复：用户确认后删除，避免选错路径导致数据丢失）
            if (Directory.Exists(context.InstallPath))
            {
                // 检查旧安装残留（运行中的进程）
                var runningProcs = System.Diagnostics.Process.GetProcessesByName("TaskIsland");
                if (runningProcs.Length > 0)
                {
                    foreach (var proc in runningProcs)
                    {
                        try { proc.Kill(); proc.WaitForExit(2000); } catch { }
                    }
                }

                ReportStatus("正在清理旧版本...");
                Directory.Delete(context.InstallPath, recursive: true);
            }
            Directory.CreateDirectory(context.InstallPath);
            ReportProgress(5);

            // 2. 获取安装包（V53 P0：唯一安装方式 = 网络下载）
            var zipPath = Path.Combine(Path.GetTempPath(), $"TaskIsland-Release-{Guid.NewGuid()}.zip");
            await ResolvePackageSourceAsync(zipPath, token);
            ReportStatus("安装包下载完成");
            ReportProgress(35);

            // 3. 解压（P2-21 修复：解压进度从 35% 平滑过渡到 70%）
            ReportStatus("正在解压文件...");
            // 简单实现：解压过程中分阶段报告（zip 解压是 IO 密集型，无法精确计算百分比）
            ReportProgress(40);
            await Task.Run(() => ZipFile.ExtractToDirectory(zipPath, context.InstallPath, overwriteFiles: true), token);
            ReportProgress(70);

            // 4. 删除临时 zip
            try { File.Delete(zipPath); } catch { }

            // 5. 创建卸载程序
            ReportStatus("正在创建卸载程序...");
            await CreateUninstallerAsync(context.InstallPath);
            ReportProgress(80);

            // 6. 写注册表（卸载信息）
            ReportStatus("正在注册卸载信息...");
            RegistryHelper.RegisterUninstall(context);
            ReportProgress(85);

            // 7. 写入初始设置
            ReportStatus("正在保存初始设置...");
            WriteSettingsJson(context);
            ReportProgress(88);

            // 8. 创建快捷方式
            if (context.CreateDesktopShortcut)
            {
                ReportStatus("正在创建桌面快捷方式...");
                ShortcutHelper.CreateDesktopShortcut(context.InstallPath);
            }
            if (context.CreateStartMenuShortcut)
            {
                ReportStatus("正在创建开始菜单快捷方式...");
                ShortcutHelper.CreateStartMenuShortcut(context.InstallPath);
            }
            ReportProgress(93);

            // 9. 根据用户选择设置开机自启动
            ReportStatus("正在应用系统设置...");
            RegistryHelper.SetAutoStart(context.InitialSettings.AutoStart, context.InstallPath);
            ReportProgress(95);

            // 10. 完成
            ReportStatus("安装完成");
            ReportProgress(100);
            context.InstallSucceeded = true;
            return true;
        }
        catch (OperationCanceledException)
        {
            context.InstallMessage = "安装已取消";
            context.InstallSucceeded = false;
            return false;
        }
        catch (Exception ex)
        {
            context.InstallMessage = $"安装失败：{ex.Message}";
            context.InstallSucceeded = false;
            ReportStatus(context.InstallMessage);
            return false;
        }
    }

    /// <summary>取消安装</summary>
    public void Cancel()
    {
        _cts?.Cancel();
    }

    /// <summary>
    /// 解析安装包来源（V53 网络模式 - 用户要求只允许网络下载安装）
    /// · 唯一安装方式：从 GitHub Releases 下载主程序 zip
    /// · 不再使用内嵌资源或同目录 zip 离线安装
    /// </summary>
    private async Task ResolvePackageSourceAsync(string zipPath, CancellationToken token)
    {
        // V53：唯一安装方式 = 网络下载
        // · 不再读取内嵌资源（TryExtractEmbeddedPackage 已删除）
        // · 不再读取同目录 TaskIsland-Release.zip（TryFindLocalPackage 已删除）
        // · 必须从 GitHub Releases API 下载最新版本
        ReportStatus("正在从网络下载主程序包...");
        await DownloadPackageAsync(zipPath, token);
    }

    /// <summary>从网络下载安装包（V53 网络模式 - 唯一安装方式）</summary>
    private async Task DownloadPackageAsync(string outputPath, CancellationToken token)
    {
        const string releasesApi = "https://api.github.com/repos/liaoplus/TaskIsland/releases/latest";

        // 1) 解析代理设置
        string? proxy = ResolveProxy();

        using var client = DownloadHelper.CreateHttpClient(proxy, TimeSpan.FromMinutes(5));
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TaskIslandInstaller/1.0");

        // 2) 读取 GitHub Releases API 获取最新版本下载链接
        var apiJson = await client.GetStringAsync(releasesApi, token);

        // 简单 JSON 解析：用正则匹配 browser_download_url
        // · 找 "browser_download_url": "..." 后的 URL
        // · 找包含 TaskIsland-Release.zip 的 URL
        var downloadUrl = ExtractDownloadUrlFromReleasesJson(apiJson);
        if (string.IsNullOrEmpty(downloadUrl))
        {
            throw new InvalidOperationException("未在 GitHub Releases 中找到 TaskIsland-Release.zip 下载链接，请检查网络。");
        }
        ReportStatus($"正在下载 {downloadUrl}...");

        // 3) 下载 zip
        using var response = await client.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength ?? 0;
        await using var contentStream = await response.Content.ReadAsStreamAsync(token);
        await using var fileStream = File.Create(outputPath);

        var buffer = new byte[8192];
        long downloaded = 0;
        int read;
        int lastPercent = -1;
        while ((read = await contentStream.ReadAsync(buffer, token)) > 0)
        {
            await fileStream.WriteAsync(buffer.AsMemory(0, read), token);
            downloaded += read;
            if (totalBytes > 0)
            {
                int percent = (int)(downloaded * 100 / totalBytes);
                if (percent != lastPercent)
                {
                    lastPercent = percent;
                    ReportProgress(percent);
                }
            }
        }
        ReportProgress(100);
    }

    /// <summary>从 GitHub Releases JSON 中提取主程序 zip 的下载 URL</summary>
    private static string? ExtractDownloadUrlFromReleasesJson(string json)
    {
        // 找 "browser_download_url": "..." 字段，按顺序匹配第一个含 TaskIsland-Release.zip 的 URL
        var pattern = "\"browser_download_url\"\\s*:\\s*\"([^\"]+)\"";
        var matches = System.Text.RegularExpressions.Regex.Matches(json, pattern);
        foreach (System.Text.RegularExpressions.Match m in matches)
        {
            var url = m.Groups[1].Value;
            if (url.Contains("TaskIsland-Release.zip", StringComparison.OrdinalIgnoreCase))
                return url;
        }
        return null;
    }

    /// <summary>解析代理设置（用户可通过环境变量 HTTP_PROXY 自定义）</summary>
    private string? ResolveProxy()
    {
        var proxy = Environment.GetEnvironmentVariable("HTTP_PROXY")
                    ?? Environment.GetEnvironmentVariable("http_proxy");
        return string.IsNullOrWhiteSpace(proxy) ? null : proxy;
    }

    /// <summary>创建卸载程序（复制自身并改名）</summary>
    private async Task CreateUninstallerAsync(string installPath)
    {
        await Task.Run(() =>
        {
            var uninstallerPath = Path.Combine(installPath, "Uninstall.exe");
            var currentExe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(currentExe) || !File.Exists(currentExe))
            {
                currentExe = Path.Combine(AppContext.BaseDirectory, "TaskIslandInstaller.exe");
            }
            if (File.Exists(currentExe))
            {
                File.Copy(currentExe, uninstallerPath, overwrite: true);
            }
        });
    }

    /// <summary>将用户在安装向导中的初始设置写入安装目录 settings.json</summary>
    private void WriteSettingsJson(InstallContext context)
    {
        try
        {
            var settingsPath = Path.Combine(context.InstallPath, "settings.json");
            var json = JsonSerializer.Serialize(context.InitialSettings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(settingsPath, json);
        }
        catch (Exception ex)
        {
            ReportStatus($"写入设置文件失败：{ex.Message}");
        }
    }

    private void ReportStatus(string message) => StatusChanged?.Invoke(message);
    private void ReportProgress(int progress) => ProgressChanged?.Invoke(progress);
}
