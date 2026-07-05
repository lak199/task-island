using System;
using System.IO;
using Microsoft.Win32;

namespace TaskIslandInstaller;

/// <summary>
/// 注册表辅助类：注册/卸载程序信息（写入 HKEY_CURRENT_USER，无需管理员权限）
/// </summary>
public static class RegistryHelper
{
    private const string UninstallRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\TaskIsland";

    /// <summary>注册卸载信息</summary>
    public static void RegisterUninstall(InstallContext context)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallRegistryKey);
        if (key == null) return;

        var uninstallerPath = Path.Combine(context.InstallPath, "Uninstall.exe");
        var mainExePath = Path.Combine(context.InstallPath, "TaskIsland.exe");
        var privacyUrl = "https://taskisland.app/privacy";

        key.SetValue("DisplayName", "Task Island");
        key.SetValue("DisplayIcon", mainExePath);
        key.SetValue("UninstallString", $"\"{uninstallerPath}\" --uninstall");
        key.SetValue("QuietUninstallString", $"\"{uninstallerPath}\" --uninstall --silent");
        key.SetValue("InstallLocation", context.InstallPath);
        key.SetValue("Publisher", "Task Island Team");
        key.SetValue("Version", "1.0.0");
        key.SetValue("DisplayVersion", "1.0.0");
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        key.SetValue("EstimatedSize", 55 * 1024, RegistryValueKind.DWord); // KB
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("Comments", "Task Island - 桌面效率工具");
        key.SetValue("HelpLink", privacyUrl);
        key.SetValue("URLInfoAbout", privacyUrl);
    }

    /// <summary>设置开机自启动</summary>
    public static void SetAutoStart(bool enabled, string installPath)
    {
        const string runKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        using var key = Registry.CurrentUser.CreateSubKey(runKeyPath);
        if (key == null) return;

        var exePath = Path.Combine(installPath, "TaskIsland.exe");
        if (enabled && File.Exists(exePath))
            key.SetValue("TaskIsland", exePath);
        else
            key.DeleteValue("TaskIsland", throwOnMissingValue: false);
    }

    /// <summary>读取卸载信息</summary>
    public static string? GetInstallLocation()
    {
        using var key = Registry.CurrentUser.OpenSubKey(UninstallRegistryKey);
        return key?.GetValue("InstallLocation") as string;
    }

    /// <summary>删除卸载信息</summary>
    public static void UnregisterUninstall()
    {
        Registry.CurrentUser.DeleteSubKeyTree(UninstallRegistryKey, throwOnMissingSubKey: false);
    }
}
