using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using TaskIslandInstaller;

namespace TaskIslandInstaller.Services;

/// <summary>
/// 运行环境服务：检测并确保 .NET 10 Desktop Runtime 已安装
/// · 安装器本身为 Self-Contained，因此此服务是为被安装的主应用准备的
/// </summary>
public class RuntimeService
{
    /// <summary>.NET 10 Desktop Runtime 下载地址（x64），实施时替换为当前最新稳定补丁版</summary>
    public const string DesktopRuntimeDownloadUrl = "https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/10.0.9/windowsdesktop-runtime-10.0.9-win-x64.exe";

    /// <summary>运行时安装包文件名</summary>
    public const string InstallerFileName = "windowsdesktop-runtime-10.0.9-win-x64.exe";

    /// <summary>进度回调：0~100</summary>
    public event Action<int>? ProgressChanged;

    /// <summary>状态文本回调</summary>
    public event Action<string>? StatusChanged;

    /// <summary>
    /// 检测 .NET 10 Desktop Runtime 是否已安装
    /// </summary>
    public bool IsRuntimeInstalled()
    {
        // 优先检查 dotnet 共享运行时目录
        if (CheckSharedRuntimeDirectory())
            return true;

        // 回退：注册表卸载项检测
        if (CheckRegistryUninstall())
            return true;

        return false;
    }

    /// <summary>
    /// 确保 .NET 10 Desktop Runtime 已安装
    /// · 已安装直接返回成功
    /// · 未安装则下载并静默安装
    /// </summary>
    /// <param name="progress">下载进度报告器</param>
    /// <param name="token">取消令牌</param>
    /// <param name="proxy">可选下载代理</param>
    /// <returns>0=成功；1638=已存在更新版本；3010=成功但需重启；其他=失败</returns>
    public async Task<int> EnsureRuntimeInstalledAsync(IProgress<int>? progress = null, CancellationToken token = default, string? proxy = null)
    {
        if (IsRuntimeInstalled())
        {
            ReportStatus("运行环境已就绪");
            ReportProgress(100);
            return 0;
        }

        ReportStatus("正在下载 .NET 10 Desktop Runtime...");
        var installerPath = Path.Combine(Path.GetTempPath(), $"ti_runtime_{Guid.NewGuid():N}.exe");

        try
        {
            await DownloadRuntimeAsync(installerPath, progress, token, proxy);
            ReportStatus("正在安装 .NET 10 Desktop Runtime...");
            return await InstallRuntimeAsync(installerPath, token);
        }
        finally
        {
            try { File.Delete(installerPath); } catch { }
        }
    }

    /// <summary>
    /// 检查 dotnet 共享运行时目录是否存在 10.0.x 版本
    /// </summary>
    private bool CheckSharedRuntimeDirectory()
    {
        try
        {
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var programFilesX86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? string.Empty;

            var paths = new[]
            {
                Path.Combine(programFiles, "dotnet", "shared", "Microsoft.WindowsDesktop.App"),
                Path.Combine(programFilesX86, "dotnet", "shared", "Microsoft.WindowsDesktop.App")
            };

            foreach (var basePath in paths)
            {
                if (!Directory.Exists(basePath)) continue;

                var dirs = Directory.EnumerateDirectories(basePath)
                    .Select(Path.GetFileName)
                    .Where(name => !string.IsNullOrEmpty(name));

                foreach (var dir in dirs)
                {
                    if (dir!.StartsWith("10.0.", StringComparison.Ordinal))
                        return true;
                }
            }
        }
        catch (Exception ex)
        {
            ReportStatus($"检测运行环境时出错：{ex.Message}");
        }

        return false;
    }

    /// <summary>
    /// 通过注册表卸载项检测 .NET 10 Desktop Runtime
    /// </summary>
    private bool CheckRegistryUninstall()
    {
        try
        {
            var keys = new[]
            {
                Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall")
            };

            foreach (var key in keys)
            {
                if (key == null) continue;
                foreach (var subKeyName in key.GetSubKeyNames())
                {
                    using var subKey = key.OpenSubKey(subKeyName);
                    var displayName = subKey?.GetValue("DisplayName") as string;
                    if (!string.IsNullOrEmpty(displayName) &&
                        displayName.Contains("Microsoft Windows Desktop Runtime - 10", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            ReportStatus($"注册表检测运行环境时出错：{ex.Message}");
        }

        return false;
    }

    /// <summary>
    /// 下载 .NET 10 Desktop Runtime 安装程序
    /// </summary>
    private async Task DownloadRuntimeAsync(string outputPath, IProgress<int>? progress, CancellationToken token, string? proxy)
    {
        using var client = DownloadHelper.CreateHttpClient(proxy, TimeSpan.FromMinutes(10));
        using var response = await client.GetAsync(DesktopRuntimeDownloadUrl, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength ?? 60_000_000L;
        await using var contentStream = await response.Content.ReadAsStreamAsync(token);
        await using var fileStream = File.Create(outputPath);

        var buffer = new byte[8192];
        long downloaded = 0;
        int read;
        while ((read = await contentStream.ReadAsync(buffer, token)) > 0)
        {
            await fileStream.WriteAsync(buffer.AsMemory(0, read), token);
            downloaded += read;
            var percent = (int)(downloaded * 100.0 / totalBytes);
            progress?.Report(percent);
            ReportProgress(percent);
        }
    }

    /// <summary>
    /// 以管理员权限静默安装 .NET 10 Desktop Runtime
    /// </summary>
    private async Task<int> InstallRuntimeAsync(string installerPath, CancellationToken token)
    {
        var psi = new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = "/install /quiet /norestart",
            UseShellExecute = true,
            Verb = "runas",
            CreateNoWindow = true
        };

        using var process = Process.Start(psi);
        if (process == null)
            throw new InvalidOperationException("无法启动 .NET 运行时安装程序");

        await process.WaitForExitAsync(token);
        return process.ExitCode;
    }

    private void ReportStatus(string message) => StatusChanged?.Invoke(message);
    private void ReportProgress(int progress) => ProgressChanged?.Invoke(progress);
}
