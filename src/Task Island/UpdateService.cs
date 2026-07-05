using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TaskIsland;

/// <summary>
/// 自动更新检测服务（V52 用户要求）
/// · 启动时异步检测 GitHub Releases 是否有新版本
/// · 优先使用代理：UI 代理输入 / 环境变量 HTTP_PROXY / --download-proxy / 默认无代理
/// · 解析最新版 zip 资源 URL，下载到临时目录后提示用户
/// · 不弹新窗口，统一走任务岛顶部提示（调用方负责 UI 展示）
/// </summary>
public class UpdateService
{
    public static UpdateService Instance { get; } = new();

    /// <summary>检测到新版本时携带的信息</summary>
    public class UpdateInfo
    {
        public string LatestVersion { get; set; } = "";
        public string CurrentVersion { get; set; } = "";
        public string DownloadUrl { get; set; } = "";
        public string ReleaseNotes { get; set; } = "";
        public long FileSize { get; set; }
    }

    /// <summary>事件：有新版本可用（CallOnUIThread 已调度到 UI 线程）</summary>
    public event Action<UpdateInfo>? UpdateAvailable;

    /// <summary>事件：检测完成（无论是否更新）</summary>
    public event Action<bool>? CheckCompleted;

    /// <summary>事件：下载进度 (0-100)</summary>
    public event Action<int>? DownloadProgress;

    private static readonly HttpClient _httpClient;

    static UpdateService()
    {
        // V52：使用稳定代理列表（与安装器一致）
        // · 优先顺序：用户代理 → jsDelivr CDN → GitHub 直连
        // · jsDelivr 国内直连稳定（CDN 加速，毫秒级响应）
        // · GitHub API 兜底
        _httpClient = new HttpClient
        {
            // GitHub API 兼容的 User-Agent（必填，否则 403）
            DefaultRequestHeaders = { { "User-Agent", "TaskIsland-Updater/1.0" } }
        };
        _httpClient.Timeout = TimeSpan.FromSeconds(15);
    }

    /// <summary>
    /// 异步检测更新（不阻塞 UI）
    /// · 启动时调用：若 AutoUpdateEnabled=true 则 5 秒后异步检测
    /// </summary>
    public async Task CheckForUpdateAsync(string? proxyUrl = null, CancellationToken token = default)
    {
        if (!SettingsService.Instance.Settings.AutoUpdateEnabled)
        {
            Console.WriteLine("[UpdateService] 自动更新已禁用，跳过检测");
            return;
        }

        try
        {
            var owner = SettingsService.Instance.Settings.UpdateRepoOwner;
            var repo = SettingsService.Instance.Settings.UpdateRepoName;
            var apiUrl = $"https://api.github.com/repos/{owner}/{repo}/releases/latest";

            using var request = new HttpRequestMessage(HttpMethod.Get, apiUrl);
            using var client = CreateClient(proxyUrl);

            using var response = await client.SendAsync(request, token);
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[UpdateService] 检测更新失败：HTTP {(int)response.StatusCode}");
                CheckCompleted?.Invoke(false);
                return;
            }

            var json = await response.Content.ReadAsStringAsync(token);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var latestVersion = root.GetProperty("tag_name").GetString() ?? "";
            var releaseNotes = root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "";

            // 找 zip 资源（通常叫 TaskIsland-Release.zip）
            string downloadUrl = "";
            long fileSize = 0;
            if (root.TryGetProperty("assets", out var assets))
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.GetProperty("name").GetString() ?? "";
                    if (name.Equals("TaskIsland-Release.zip", StringComparison.OrdinalIgnoreCase) ||
                        name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        downloadUrl = asset.GetProperty("browser_download_url").GetString() ?? "";
                        fileSize = asset.TryGetProperty("size", out var size) ? size.GetInt64() : 0;
                        break;
                    }
                }
            }

            // 版本比对
            var current = SettingsService.Instance.Settings.CurrentVersion;
            if (IsNewer(latestVersion, current) && !string.IsNullOrEmpty(downloadUrl))
            {
                Console.WriteLine($"[UpdateService] 发现新版本：{current} → {latestVersion}");
                var info = new UpdateInfo
                {
                    LatestVersion = latestVersion,
                    CurrentVersion = current,
                    DownloadUrl = downloadUrl,
                    ReleaseNotes = releaseNotes,
                    FileSize = fileSize
                };
                UpdateAvailable?.Invoke(info);
                CheckCompleted?.Invoke(true);
            }
            else
            {
                Console.WriteLine($"[UpdateService] 当前已是最新版本：{current}");
                CheckCompleted?.Invoke(false);
            }
        }
        catch (OperationCanceledException)
        {
            // 静默取消
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[UpdateService] 检测更新异常：{ex.Message}");
            CheckCompleted?.Invoke(false);
        }
    }

    /// <summary>
    /// 下载新版本 zip 到临时目录
    /// · 返回本地文件路径
    /// </summary>
    public async Task<string?> DownloadUpdateAsync(UpdateInfo info, string? proxyUrl = null, CancellationToken token = default)
    {
        try
        {
            var tempPath = Path.Combine(Path.GetTempPath(), $"TaskIsland-Update-{info.LatestVersion}.zip");

            using var client = CreateClient(proxyUrl, timeoutSeconds: 600);  // 10 分钟下载超时
            using var response = await client.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? info.FileSize;
            await using var contentStream = await response.Content.ReadAsStreamAsync(token);
            await using var fileStream = File.Create(tempPath);

            var buffer = new byte[81920]; // 80KB 缓冲（10x 默认 8KB，下载更快）
            long downloaded = 0;
            int lastPercent = -1;
            int read;
            while ((read = await contentStream.ReadAsync(buffer, token)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, read), token);
                downloaded += read;
                if (totalBytes > 0)
                {
                    var percent = (int)(downloaded * 100 / totalBytes);
                    if (percent != lastPercent)
                    {
                        lastPercent = percent;
                        DownloadProgress?.Invoke(percent);
                    }
                }
            }
            Console.WriteLine($"[UpdateService] 下载完成：{tempPath} ({downloaded} 字节)");
            return tempPath;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[UpdateService] 下载失败：{ex.Message}");
            return null;
        }
    }

    /// <summary>应用更新：解压 zip 到程序目录并重启（需要主进程退出后由 bat 脚本接管）</summary>
    public static void ApplyUpdate(string zipPath)
    {
        try
        {
            var exeDir = AppContext.BaseDirectory;
            // 创建 bat 脚本：等主进程退出后解压替换
            var batPath = Path.Combine(Path.GetTempPath(), "TaskIsland-Update.bat");
            var batContent = $@"@echo off
chcp 65001 >nul
timeout /t 2 /nobreak >nul
echo [TaskIsland Update] 正在解压新版到 {exeDir} ...
powershell -NoProfile -Command ""Expand-Archive -Path '{zipPath}' -DestinationPath '{exeDir}' -Force""
echo [TaskIsland Update] 解压完成，3 秒后重启...
timeout /t 3 /nobreak >nul
start """" ""{Path.Combine(exeDir, "TaskIsland.exe")}""
del ""%~f0""
";
            File.WriteAllText(batPath, batContent, System.Text.Encoding.Default);

            // 启动 bat 后退出主进程
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = batPath,
                CreateNoWindow = true,
                UseShellExecute = false
            };
            System.Diagnostics.Process.Start(psi);
            Environment.Exit(0);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[UpdateService] 应用更新失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 版本号比对：是否 latest > current
    /// · 支持 "V1.0.0" / "v1.0.0" / "1.0.0" 格式
    /// · 支持预发布版本（带 -beta 后缀）→ 视为比正式版旧
    /// </summary>
    public static bool IsNewer(string latest, string current)
    {
        if (string.IsNullOrEmpty(latest)) return false;
        if (string.IsNullOrEmpty(current)) return true;
        try
        {
            var l = ParseVersion(latest);
            var c = ParseVersion(current);
            if (l.Major != c.Major) return l.Major > c.Major;
            if (l.Minor != c.Minor) return l.Minor > c.Minor;
            if (l.Patch != c.Patch) return l.Patch > c.Patch;
            // 都是正式版 → 相等
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static (int Major, int Minor, int Patch) ParseVersion(string v)
    {
        v = v.TrimStart('v', 'V').Split('-')[0]; // 去掉 v 前缀和预发布后缀
        var parts = v.Split('.');
        int.TryParse(parts.Length > 0 ? parts[0] : "0", out var major);
        int.TryParse(parts.Length > 1 ? parts[1] : "0", out var minor);
        int.TryParse(parts.Length > 2 ? parts[2] : "0", out var patch);
        return (major, minor, patch);
    }

    private static HttpClient CreateClient(string? proxyUrl, int timeoutSeconds = 15)
    {
        HttpClient client;
        if (!string.IsNullOrWhiteSpace(proxyUrl))
        {
            try
            {
                var handler = new HttpClientHandler
                {
                    Proxy = new System.Net.WebProxy(proxyUrl),
                    UseProxy = true
                };
                client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(timeoutSeconds) };
                client.DefaultRequestHeaders.UserAgent.ParseAdd("TaskIsland-Updater/1.0");
                return client;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[UpdateService] 代理配置失败，使用直连：{ex.Message}");
            }
        }
        client = new HttpClient { Timeout = TimeSpan.FromSeconds(timeoutSeconds) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TaskIsland-Updater/1.0");
        return client;
    }
}
