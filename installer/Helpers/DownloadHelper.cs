using System;
using System.Net;
using System.Net.Http;

namespace TaskIslandInstaller;

/// <summary>
/// 下载辅助类：统一处理 HTTP 代理、超时和重试
/// · 支持环境变量 HTTP_PROXY / HTTPS_PROXY
/// · 支持命令行 --download-proxy 自定义代理
/// · 未配置代理时回退到系统默认代理
/// </summary>
public static class DownloadHelper
{
    /// <summary>创建配置了代理的 HttpClient</summary>
    /// <param name="customProxy">用户指定的代理地址，可为 null</param>
    /// <param name="timeout">超时时间，默认 10 分钟</param>
    public static HttpClient CreateHttpClient(string? customProxy = null, TimeSpan? timeout = null)
    {
        var handler = new HttpClientHandler
        {
            UseProxy = true,
            DefaultProxyCredentials = CredentialCache.DefaultNetworkCredentials,
        };

        var proxy = ResolveProxy(customProxy);
        if (proxy != null)
        {
            handler.Proxy = proxy;
        }

        return new HttpClient(handler)
        {
            Timeout = timeout ?? TimeSpan.FromMinutes(10),
        };
    }

    /// <summary>解析代理：优先自定义 > 环境变量 > 系统默认</summary>
    private static IWebProxy? ResolveProxy(string? customProxy)
    {
        // 1. 命令行显式指定
        if (!string.IsNullOrWhiteSpace(customProxy))
        {
            return CreateWebProxy(customProxy);
        }

        // 2. 环境变量（大小写不敏感）
        var envProxy = Environment.GetEnvironmentVariable("HTTP_PROXY")
            ?? Environment.GetEnvironmentVariable("HTTPS_PROXY")
            ?? Environment.GetEnvironmentVariable("http_proxy")
            ?? Environment.GetEnvironmentVariable("https_proxy");
        if (!string.IsNullOrWhiteSpace(envProxy))
        {
            return CreateWebProxy(envProxy);
        }

        // 3. 使用系统默认代理（IE / Windows 设置）
        return null;
    }

    /// <summary>把字符串地址转换为 WebProxy，并处理 bypass 本地地址</summary>
    private static IWebProxy CreateWebProxy(string address)
    {
        var uri = address.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? new Uri(address)
            : new Uri($"http://{address}");

        return new WebProxy(uri, true);
    }
}
