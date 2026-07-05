using System;
using System.Collections.Generic;
using System.Linq;

namespace TaskIsland;

/// <summary>
/// 广告拦截配置包装器（V36）
/// · 对 SettingsService.Settings.AdBlocker* 字段的强类型访问
/// · 提供合并后的默认关键字、默认白名单
/// · 服务层（AdBlockerService）通过此类访问配置，避免到处读 SettingsService
/// </summary>
public static class AdBlockerSettings
{
    /// <summary>默认广告关键词（窗口标题包含任一即判定为广告）</summary>
    public static readonly string[] DefaultKeywords = new[]
    {
        "推广", "广告", "Advertisement", "Ad", "Sponsor",
        "中奖", "免费送", "优惠券", "秒杀", "红包", "抽奖",
        "赢大奖", "签到送", "立即领取", "弹窗", "通知推送"
    };

    /// <summary>默认白名单进程名（这些进程弹出的窗口永远不被关闭）</summary>
    public static readonly string[] DefaultWhitelistedProcessNames = new[]
    {
        "explorer", "dwm", "csrss", "winlogon", "TaskIsland",
        "devenv", "Code", "WindowsTerminal", "powershell", "pwsh",
        "chrome", "msedge", "firefox",  // 用户浏览器本身
        "WeChat", "QQ", "DingTalk",     // 常用办公 IM
    };

    /// <summary>默认白名单窗口标题（标题包含此文本的窗口永远不被关闭）</summary>
    public static readonly string[] DefaultWhitelistedWindowTitles = new[]
    {
        "任务岛", "Task Island",
        "Nova", "设置", "Settings",
        "Visual Studio", "Rider", "IntelliJ",
    };

    /// <summary>是否启用广告拦截</summary>
    public static bool IsEnabled => SettingsService.Instance.Settings.AdBlockerEnabled;

    /// <summary>合并后的广告关键词（用户自定义 + 默认）</summary>
    public static IReadOnlyList<string> Keywords
    {
        get
        {
            var userList = SettingsService.Instance.Settings.AdBlockerKeywords ?? new List<string>();
            return userList.Concat(DefaultKeywords).Distinct().ToList();
        }
    }

    /// <summary>合并后的白名单进程名</summary>
    public static IReadOnlyList<string> WhitelistedProcessNames
    {
        get
        {
            var userList = SettingsService.Instance.Settings.AdBlockerWhitelistedProcessNames ?? new List<string>();
            return userList.Concat(DefaultWhitelistedProcessNames).Distinct().ToList();
        }
    }

    /// <summary>合并后的白名单窗口标题</summary>
    public static IReadOnlyList<string> WhitelistedWindowTitles
    {
        get
        {
            var userList = SettingsService.Instance.Settings.AdBlockerWhitelistedWindowTitles ?? new List<string>();
            return userList.Concat(DefaultWhitelistedWindowTitles).Distinct().ToList();
        }
    }
}
