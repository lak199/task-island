using System;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace TaskIslandInstaller.Services;

/// <summary>
/// 版本检测服务：通过 GitHub API 检查远程仓库的最新 Release
/// · 调用 https://api.github.com/repos/lak199/task-island/releases/latest
/// · 比较版本号，返回是否有新版本
/// · 代理自动生效：使用 DownloadHelper 创建 HttpClient
/// </summary>
public class VersionService
{
    /// <summary>GitHub 仓库 API 地址</summary>
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/lak199/task-island/releases/latest";

    /// <summary>当前安装器版本号</summary>
    private static readonly Version CurrentVersion = new(1, 0, 0);

    /// <summary>检测结果</summary>
    public class VersionCheckResult
    {
        /// <summary>是否检测成功</summary>
        public bool Success { get; set; }

        /// <summary>是否有新版本</summary>
        public bool HasUpdate { get; set; }

        /// <summary>远程最新版本号（如 2.0.0）</summary>
        public string? LatestVersion { get; set; }

        /// <summary>远程 Release 的发布日期</summary>
        public string? PublishedAt { get; set; }

        /// <summary>更新说明（Release Body）</summary>
        public string? ReleaseNotes { get; set; }

        /// <summary>下载页面 URL</summary>
        public string? DownloadUrl { get; set; }

        /// <summary>错误信息（检测失败时）</summary>
        public string? ErrorMessage { get; set; }
    }

    /// <summary>检查最新版本（异步）</summary>
    /// <param name="proxy">可选的代理地址（null 则使用系统代理）</param>
    public async Task<VersionCheckResult> CheckLatestAsync(string? proxy = null)
    {
        var result = new VersionCheckResult();

        try
        {
            using var client = DownloadHelper.CreateHttpClient(proxy, TimeSpan.FromSeconds(15));
            // GitHub API 要求 User-Agent 头
            client.DefaultRequestHeaders.UserAgent.ParseAdd("TaskIslandInstaller/1.0");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

            using var response = await client.GetAsync(LatestReleaseApiUrl);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);

            // 解析 tag_name（格式如 "v1.0.0" 或 "1.0.0"）
            var tagName = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
            var versionStr = tagName.TrimStart('v', 'V');

            // 解析版本号
            if (Version.TryParse(versionStr, out var remoteVersion))
            {
                result.LatestVersion = versionStr;
                result.HasUpdate = remoteVersion > CurrentVersion;
            }
            else
            {
                // 版本号解析失败，直接使用字符串比较
                result.LatestVersion = versionStr;
                result.HasUpdate = !string.Equals(versionStr, CurrentVersion.ToString(), StringComparison.OrdinalIgnoreCase);
            }

            // 解析发布日期
            if (doc.RootElement.TryGetProperty("published_at", out var publishedProp))
            {
                result.PublishedAt = publishedProp.GetString();
            }

            // 解析更新说明
            if (doc.RootElement.TryGetProperty("body", out var bodyProp))
            {
                result.ReleaseNotes = bodyProp.GetString();
            }

            // 解析 HTML 下载页面 URL
            if (doc.RootElement.TryGetProperty("html_url", out var urlProp))
            {
                result.DownloadUrl = urlProp.GetString();
            }

            result.Success = true;
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = ex.Message;
        }

        return result;
    }
}
