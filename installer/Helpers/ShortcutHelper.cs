using System;
using System.IO;
using System.Runtime.InteropServices;

namespace TaskIslandInstaller;

/// <summary>
/// 快捷方式辅助类：创建桌面/开始菜单快捷方式
/// · 使用 COM 互操作（IWshShortcut）直接创建 .lnk，零额外依赖、零临时文件
/// · 相比 VBScript 方案：避免编码问题、避免路径转义问题、避免"无效字符"800A0408 错误
/// </summary>
public static class ShortcutHelper
{
    /// <summary>创建桌面快捷方式</summary>
    public static void CreateDesktopShortcut(string installPath)
    {
        var exePath = Path.Combine(installPath, "TaskIsland.exe");
        if (!File.Exists(exePath)) return;

        var desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        var shortcutPath = Path.Combine(desktopPath, "Task Island.lnk");
        CreateShortcutFile(exePath, shortcutPath);
    }

    /// <summary>创建开始菜单快捷方式</summary>
    public static void CreateStartMenuShortcut(string installPath)
    {
        var exePath = Path.Combine(installPath, "TaskIsland.exe");
        if (!File.Exists(exePath)) return;

        var startMenuPath = Environment.GetFolderPath(Environment.SpecialFolder.StartMenu);
        var appFolder = Path.Combine(startMenuPath, "Task Island");
        Directory.CreateDirectory(appFolder);
        var shortcutPath = Path.Combine(appFolder, "Task Island.lnk");
        CreateShortcutFile(exePath, shortcutPath);
    }

    /// <summary>删除快捷方式</summary>
    public static void RemoveShortcuts()
    {
        try
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            File.Delete(Path.Combine(desktop, "Task Island.lnk"));
        }
        catch { }

        try
        {
            var startMenu = Environment.GetFolderPath(Environment.SpecialFolder.StartMenu);
            var appFolder = Path.Combine(startMenu, "Task Island");
            if (Directory.Exists(appFolder))
                Directory.Delete(appFolder, recursive: true);
        }
        catch { }
    }

    /// <summary>
    /// 通过 COM 互操作创建快捷方式
    /// · 使用 Windows Script Host 的 IWshShortcut COM 接口
    /// · 直接在 .NET 进程内创建 .lnk 文件，无需生成临时 .vbs 脚本
    /// · 彻底解决 VBScript 800A0408（无效字符）错误
    /// </summary>
    private static void CreateShortcutFile(string targetPath, string shortcutPath)
    {
        // COM 类型：WScript.Shell → IWshShell → CreateShortcut
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null)
        {
            // WScript.Shell 不可用（如精简版 Windows），静默跳过
            return;
        }

        dynamic? shell = null;
        dynamic? shortcut = null;
        try
        {
            shell = Activator.CreateInstance(shellType);
            if (shell == null) return;

            shortcut = shell.CreateShortcut(shortcutPath);
            if (shortcut == null) return;

            shortcut.TargetPath = targetPath;
            shortcut.WorkingDirectory = Path.GetDirectoryName(targetPath) ?? "";
            shortcut.IconLocation = $"{targetPath},0";
            shortcut.WindowStyle = 1; // 正常窗口
            shortcut.Description = "Task Island 桌面效率工具";
            shortcut.Save();
        }
        catch
        {
            // 创建失败不阻塞安装流程
        }
        finally
        {
            // 释放 COM 对象，避免内存泄漏
            if (shortcut != null)
            {
                try { Marshal.ReleaseComObject(shortcut); } catch { }
            }
            if (shell != null)
            {
                try { Marshal.ReleaseComObject(shell); } catch { }
            }
        }
    }
}
