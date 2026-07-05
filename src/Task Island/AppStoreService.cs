using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace TaskIsland;

/// <summary>
/// M7 应用商店软件项
/// </summary>
public class AppItem
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Icon { get; set; } = "";        // emoji 占位
    public string DownloadUrl { get; set; } = "";
}

/// <summary>
/// M7 应用商店服务
/// · 从本地 apps.json 读取软件列表
/// · 后续可升级为从 Gitee 拉取
/// </summary>
public class AppStoreService
{
    public static AppStoreService Instance { get; } = new();

    /// <summary>软件列表</summary>
    public List<AppItem> Apps { get; private set; } = new();

    /// <summary>最近一次加载错误信息（null 表示无错误）</summary>
    public string? LastError { get; private set; }

    /// <summary>加载时查找的数据路径</summary>
    public string ResolvedPath { get; private set; } = "";

    private AppStoreService()
    {
        Load();
    }

    /// <summary>从本地 JSON 加载软件列表</summary>
    private void Load()
    {
        LastError = null;

        // 候选路径：输出目录 → 项目根目录
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "apps.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "apps.json"),
        };

        foreach (var path in candidates)
        {
            ResolvedPath = path;
            if (!File.Exists(path)) continue;

            try
            {
                var json = File.ReadAllText(path);
                var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                Apps = JsonSerializer.Deserialize<List<AppItem>>(json, opts) ?? new();
                if (Apps.Count > 0) return; // 加载成功
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
        }

        // 所有候选路径都失败 → 使用内置默认列表
        if (Apps.Count == 0)
        {
            Apps = GetDefaultApps();
            LastError ??= "apps.json 未找到，使用内置默认列表";
        }
    }

    /// <summary>内置默认软件列表（兜底）</summary>
    private static List<AppItem> GetDefaultApps() => new()
    {
        new AppItem { Name = "WPS Office", Description = "办公套件，文档/表格/演示", Icon = "📄", DownloadUrl = "https://www.wps.cn/product/wpslinux" },
        new AppItem { Name = "微信", Description = "即时通讯，聊天/朋友圈", Icon = "💬", DownloadUrl = "https://linux.weixin.qq.com/" },
        new AppItem { Name = "钉钉", Description = "企业协作，考勤/会议", Icon = "📌", DownloadUrl = "https://www.dingtalk.com/download" },
        new AppItem { Name = "剪映", Description = "视频剪辑，一键成片", Icon = "🎬", DownloadUrl = "https://www.jianying.com/" },
        new AppItem { Name = "7-Zip", Description = "压缩解压，开源免费", Icon = "🗜️", DownloadUrl = "https://www.7-zip.org/" },
        new AppItem { Name = "腾讯会议", Description = "视频会议，远程协作", Icon = "🎥", DownloadUrl = "https://meeting.tencent.com/" },
        new AppItem { Name = "百度网盘", Description = "云存储，文件同步分享", Icon = "☁️", DownloadUrl = "https://pan.baidu.com/" },
        new AppItem { Name = "QQ", Description = "即时通讯，社交娱乐", Icon = "🐧", DownloadUrl = "https://im.qq.com/" },
    };
}

