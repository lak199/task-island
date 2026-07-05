using System;
using System.Collections.Generic;

namespace TaskIslandInstaller.Models;

/// <summary>
/// 安装器使用的 Task Island 初始设置模型
/// · 字段与主应用 SettingsService.AppSettings 保持一致
/// · 安装完成后序列化为安装目录下的 settings.json
/// </summary>
public class AppSettings
{
    // ═══ 外观 ═══

    /// <summary>玻璃态透明度，默认 0.6（0.3~0.9）</summary>
    public double AcrylicOpacity { get; set; } = 0.6;

    /// <summary>深色/浅色主题，默认深色</summary>
    public bool IsDarkMode { get; set; } = true;

    /// <summary>强调色 HEX</summary>
    public string AccentColor { get; set; } = "#00D4FF";

    // ═══ 系统 ═══

    /// <summary>开机自启动</summary>
    public bool AutoStart { get; set; } = false;

    /// <summary>通知总开关</summary>
    public bool NotificationEnabled { get; set; } = true;

    // ═══ Aura 语音唤醒（第一阶段：已废弃，保留字段以兼容旧 settings.json） ═══

    /// <summary>语音唤醒开关，默认开启（已废弃：语音唤醒功能已移除）</summary>
    [Obsolete]
    public bool VoiceWakeupEnabled { get; set; } = true;

    /// <summary>唤醒词一（已废弃）</summary>
    [Obsolete]
    public string WakeupWord1 { get; set; } = "Nova Nova";

    /// <summary>唤醒词二（已废弃）</summary>
    [Obsolete]
    public string WakeupWord2 { get; set; } = "Hey Nova";

    /// <summary>唤醒词三（已废弃）</summary>
    [Obsolete]
    public string WakeupWord3 { get; set; } = "Hi Nova";

    /// <summary>唤醒词四（已废弃）</summary>
    [Obsolete]
    public string WakeupWord4 { get; set; } = "Nova";

    /// <summary>唤醒词五（已废弃）</summary>
    [Obsolete]
    public string WakeupWord5 { get; set; } = "Hello Nova";

    // ═══ Aura AI ═══

    /// <summary>AI API Key（智谱 GLM）</summary>
    public string AiApiKey { get; set; } = "";

    /// <summary>AI API 地址</summary>
    public string AiApiUrl { get; set; } = "https://open.bigmodel.cn/api/paas/v4/chat/completions";

    /// <summary>AI 模型名称</summary>
    public string AiModel { get; set; } = "glm-4-flash";

    /// <summary>AI 模型模式：Auto / Fast / Strong</summary>
    public string AiModelMode { get; set; } = "Auto";

    /// <summary>轻量快速模型</summary>
    public string AiFastModel { get; set; } = "glm-4-flash";

    /// <summary>强力慢速模型</summary>
    public string AiStrongModel { get; set; } = "glm-4";

    // ═══ 办公助手 ═══

    /// <summary>WPS 办公助手监控开关</summary>
    public bool WpsOfficeAssistantEnabled { get; set; } = true;

    // ═══ 下载监控 ═══

    /// <summary>用户自定义下载监控目录</summary>
    public List<string> DownloadWatchPaths { get; set; } = new();

    // ═══ 安全与优化 ═══

    /// <summary>广告拦截总开关（默认关闭）</summary>
    public bool AdBlockerEnabled { get; set; } = false;

    /// <summary>广告拦截白名单进程名</summary>
    public List<string> AdBlockerWhitelistedProcessNames { get; set; } = new()
    {
        "explorer", "dwm", "csrss", "winlogon", "TaskIsland",
        "devenv", "Code", "WindowsTerminal", "powershell"
    };

    /// <summary>广告拦截白名单窗口标题</summary>
    public List<string> AdBlockerWhitelistedWindowTitles { get; set; } = new();

    /// <summary>广告拦截关键词</summary>
    public List<string> AdBlockerKeywords { get; set; } = new()
    {
        "推广", "广告", "Advertisement", "Ad", "Sponsor",
        "中奖", "免费送", "优惠券", "秒杀", "红包", "抽奖"
    };

    /// <summary>磁盘清理总开关</summary>
    public bool DiskCleanupEnabled { get; set; } = true;

    /// <summary>磁盘清理周期（天），0 = 关闭</summary>
    public int DiskCleanupIntervalDays { get; set; } = 7;

    /// <summary>需要监控的盘符</summary>
    public string DiskCleanupDriveLetter { get; set; } = "C";

    /// <summary>磁盘清理阈值（GB）</summary>
    public double DiskCleanupThresholdGb { get; set; } = 1.0;

    /// <summary>上次磁盘清理时间</summary>
    public DateTime? LastDiskCleanupAt { get; set; } = null;

    // ═══ 翻译 ═══

    /// <summary>翻译源语言</summary>
    public string TranslatorSourceLang { get; set; } = "自动检测";

    /// <summary>翻译目标语言</summary>
    public string TranslatorTargetLang { get; set; } = "中文";

    /// <summary>翻译引擎</summary>
    public string TranslatorEngine { get; set; } = "Google";

    /// <summary>检测到英文界面时是否自动翻译</summary>
    public bool TranslatorAutoTranslate { get; set; } = false;
}
