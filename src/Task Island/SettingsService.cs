using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace TaskIsland;

/// <summary>
/// M8 应用设置数据模型
/// </summary>
public class AppSettings
{
    public double AcrylicOpacity { get; set; } = 0.6;
    public bool IsDarkMode { get; set; } = true;
    public bool AutoStart { get; set; } = false;
    public bool NotificationEnabled { get; set; } = true;

    /// <summary>语音唤醒开关（第一阶段：已废弃，保留字段以兼容旧 settings.json，不再启用）</summary>
    [Obsolete("语音唤醒功能已移除，仅保留 Ctrl+K 唤醒")]
    public bool VoiceWakeupEnabled { get; set; } = true;

    /// <summary>唤醒词一（已废弃）</summary>
    [Obsolete]
    public string WakeupWord1 { get; set; } = "Aura Aura";

    /// <summary>唤醒词二（已废弃）</summary>
    [Obsolete]
    public string WakeupWord2 { get; set; } = "Hey Aura";

    /// <summary>唤醒词三（已废弃）</summary>
    [Obsolete]
    public string WakeupWord3 { get; set; } = "Hi Aura";

    /// <summary>唤醒词四（已废弃）</summary>
    [Obsolete]
    public string WakeupWord4 { get; set; } = "Aura";

    /// <summary>唤醒词五（已废弃）</summary>
    [Obsolete]
    public string WakeupWord5 { get; set; } = "Hello Aura";

    /// <summary>V15 新增：WPS 办公助手监控开关（检测到 WPS 文档打开时主动提示）</summary>
    public bool WpsOfficeAssistantEnabled { get; set; } = true;

    /// <summary>强调色（HEX 字符串，如 "#00D4FF"）</summary>
    public string AccentColor { get; set; } = "#00D4FF";

    /// <summary>AI API Key（智谱 GLM），空时使用默认演示 Key</summary>
    public string AiApiKey { get; set; } = "1a2b4b07ad87484ca1093a1514110b3e.GIPLwda5m4ds1sJx";

    /// <summary>AI API 地址</summary>
    public string AiApiUrl { get; set; } = "https://open.bigmodel.cn/api/paas/v4/chat/completions";

    /// <summary>AI 模型名称</summary>
    public string AiModel { get; set; } = "glm-4-flash";

    /// <summary>AI 双模型模式：Auto/Fast/Strong</summary>
    public string AiModelMode { get; set; } = "Auto";

    /// <summary>轻量快速模型（默认 GLM-4-Flash）</summary>
    public string AiFastModel { get; set; } = "glm-4-flash";

    /// <summary>强力慢速模型（默认 GLM-4）</summary>
    public string AiStrongModel { get; set; } = "glm-4";

    // ═══ 下载进度监控相关设置（功能一） ═══

    /// <summary>用户自定义下载监控目录（空时使用系统默认 Downloads）</summary>
    public List<string> DownloadWatchPaths { get; set; } = new();

    // ═══ 系统安全与优化相关设置（功能二） ═══

    /// <summary>广告拦截总开关（默认关闭，用户硬约束）</summary>
    public bool AdBlockerEnabled { get; set; } = false;

    /// <summary>广告拦截白名单进程名（永远不被关闭的进程）</summary>
    public List<string> AdBlockerWhitelistedProcessNames { get; set; } = new()
    {
        "explorer", "dwm", "csrss", "winlogon", "TaskIsland",
        "devenv", "Code", "WindowsTerminal", "powershell"
    };

    /// <summary>广告拦截白名单窗口标题（包含这些文字的窗口永远不被关闭）</summary>
    public List<string> AdBlockerWhitelistedWindowTitles { get; set; } = new();

    /// <summary>广告拦截关键词（窗口标题含此关键词 → 判为广告）</summary>
    public List<string> AdBlockerKeywords { get; set; } = new()
    {
        "推广", "广告", "Advertisement", "Ad", "Sponsor",
        "中奖", "免费送", "优惠券", "秒杀", "红包", "抽奖"
    };

    /// <summary>磁盘清理总开关</summary>
    public bool DiskCleanupEnabled { get; set; } = true;

    /// <summary>磁盘清理周期（天），0 = 关闭周期自动清理</summary>
    public int DiskCleanupIntervalDays { get; set; } = 7;

    /// <summary>需要监控的盘符（如 "C" / "G"），默认 C 盘</summary>
    public string DiskCleanupDriveLetter { get; set; } = "C";

    /// <summary>磁盘清理阈值（GB），仅当可清理垃圾超过该值时才弹窗</summary>
    public double DiskCleanupThresholdGb { get; set; } = 1.0;

    /// <summary>上次磁盘清理时间（用于周期判断）</summary>
    public DateTime? LastDiskCleanupAt { get; set; } = null;

    // ═══ 独立翻译工具设置 ═══

    /// <summary>翻译源语言</summary>
    public string TranslatorSourceLang { get; set; } = "自动检测";

    /// <summary>翻译目标语言</summary>
    public string TranslatorTargetLang { get; set; } = "中文";

    /// <summary>翻译引擎：Google / MyMemory / AI</summary>
    public string TranslatorEngine { get; set; } = "Google";

    /// <summary>检测到英文界面时是否自动翻译</summary>
    public bool TranslatorAutoTranslate { get; set; } = false;

    // ═══ V42 剪贴板翻译设置 ═══

    /// <summary>是否启用剪贴板翻译（监听复制即翻译）</summary>
    public bool ClipboardTranslateEnabled { get; set; } = true;

    /// <summary>剪贴板翻译触发最短文本长度（小于此长度忽略）</summary>
    public int ClipboardTranslateMinLength { get; set; } = 2;

    /// <summary>剪贴板翻译触发最长文本长度（超过此长度走"全页翻译"入口）</summary>
    public int ClipboardTranslateMaxLength { get; set; } = 500;

    /// <summary>翻译气泡自动淡出秒数</summary>
    public int TranslationBubbleTimeoutSec { get; set; } = 8;

    // ═══ V52 自动更新检测（用户要求）═══

    /// <summary>当前应用版本号（用于 GitHub Releases 比对，发布新版时需同步更新）</summary>
    public string CurrentVersion { get; set; } = "V1.0.0";

    /// <summary>是否启用自动检测更新（启动时检测 GitHub Releases，默认开启）</summary>
    public bool AutoUpdateEnabled { get; set; } = true;

    /// <summary>GitHub 仓库地址（owner/repo），用于检测 Release</summary>
    public string UpdateRepoOwner { get; set; } = "liaoplus";

    /// <summary>GitHub 仓库名</summary>
    public string UpdateRepoName { get; set; } = "task-island";
}

/// <summary>
/// M8 设置服务
/// · 持久化到 settings.json
/// · 管理开机自启动（注册表）
/// </summary>
public class SettingsService
{
    // 必须先声明 DataPath，再声明 Instance，否则构造函数访问 DataPath 时它还未初始化
    private static readonly string DataPath = Path.Combine(
        AppContext.BaseDirectory,
        "settings.json");

    public static SettingsService Instance { get; } = new();

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "TaskIsland";

    /// <summary>当前设置</summary>
    public AppSettings Settings { get; private set; } = new();

    /// <summary>设置变更时触发</summary>
    public event Action? SettingsChanged;

    private SettingsService()
    {
        Console.WriteLine($"[Settings] DataPath='{DataPath}', BaseDir='{AppContext.BaseDirectory}'");
        Load();
    }

    /// <summary>
    /// 从本地加载设置
    /// · 兼容旧配置：自动移除已废弃的自定义壁纸字段，避免反序列化警告
    /// </summary>
    private void Load()
    {
        try
        {
            if (!File.Exists(DataPath))
            {
                Console.WriteLine($"[Settings] 设置文件不存在：{DataPath}，使用默认设置");
                return;
            }

            var json = File.ReadAllText(DataPath);
            Console.WriteLine($"[Settings] 读取设置文件：{DataPath}");

            // 清理已废弃字段：自定义壁纸模块已移除
            using var doc = JsonDocument.Parse(json);
            var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(doc.RootElement.GetRawText()) ?? new();
            dict.Remove("UseCustomWallpaper");
            dict.Remove("ExpandedWallpaperPath");
            dict.Remove("WallpaperOpacity");
            dict.Remove("WallpaperBlurIntensity");

            var cleanedJson = JsonSerializer.Serialize(dict);
            Settings = JsonSerializer.Deserialize<AppSettings>(cleanedJson) ?? new AppSettings();
            Console.WriteLine($"[Settings] 设置加载成功，当前版本={Settings.CurrentVersion}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Settings] 加载设置失败：{ex.Message}");
            Settings = new AppSettings();
        }

        // P1-22 修复：启动时从注册表读取真实自启状态，与系统保持同步
        Settings.AutoStart = ReadAutoStart();
    }

    /// <summary>保存设置到本地</summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DataPath)!);
            var json = JsonSerializer.Serialize(Settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(DataPath, json);
        }
        catch { }
    }

    /// <summary>更新设置并保存、触发通知</summary>
    public void Update(Action<AppSettings> updateAction)
    {
        updateAction(Settings);
        Save();
        SettingsChanged?.Invoke();
    }

    /// <summary>恢复出厂设置：重置为默认配置并保存</summary>
    public AppSettings ResetToDefaults()
    {
        Settings = new AppSettings();
        Save();
        SettingsChanged?.Invoke();
        return Settings;
    }

    /// <summary>读取开机自启动状态</summary>
    public bool ReadAutoStart()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(RunValueName) != null;
        }
        catch { return false; }
    }

    /// <summary>设置开机自启动</summary>
    public void SetAutoStart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (key == null) return;
            if (enabled)
            {
                var exePath = Environment.ProcessPath ?? "";
                if (!string.IsNullOrEmpty(exePath))
                    key.SetValue(RunValueName, exePath);
            }
            else
            {
                key.DeleteValue(RunValueName, false);
            }
        }
        catch { }
    }
}
