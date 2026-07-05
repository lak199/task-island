using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace TaskIsland;

/// <summary>
/// 文件操作服务
/// · 供 AI 通过 Function Calling 调用
/// · 桌面文件整理、移动、删除（到回收站）、启动应用、列出文件
/// </summary>
public class FileOperationService
{
    public static FileOperationService Instance { get; } = new();

    /// <summary>用户桌面路径</summary>
    private static string DesktopPath =>
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    /// <summary>公共桌面路径</summary>
    private static string CommonDesktopPath =>
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

    // ── 扩展名分类表 ────────────────────────────────

    private static readonly Dictionary<string, string[]> CategoryFolders = new()
    {
        ["图片"] = new[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".svg", ".ico", ".tiff", ".tif" },
        ["文档"] = new[] { ".doc", ".docx", ".pdf", ".txt", ".xls", ".xlsx", ".ppt", ".pptx", ".md", ".rtf", ".csv", ".wps" },
        ["视频"] = new[] { ".mp4", ".avi", ".mkv", ".mov", ".wmv", ".flv", ".rmvb", ".m4v", ".webm" },
        ["音乐"] = new[] { ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a", ".wma" },
        ["压缩包"] = new[] { ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz" },
        ["程序"] = new[] { ".exe", ".msi", ".bat", ".cmd", ".ps1" },
        ["代码"] = new[] { ".cs", ".js", ".ts", ".py", ".java", ".cpp", ".c", ".h", ".go", ".rs", ".json", ".xml", ".html", ".css" },
    };

    /// <summary>根据扩展名获取分类名</summary>
    private static string GetCategory(string ext)
    {
        ext = ext.ToLowerInvariant();
        foreach (var kv in CategoryFolders)
        {
            if (kv.Value.Contains(ext)) return kv.Key;
        }
        return "其他";
    }

    // ── 1. 获取桌面文件列表 ─────────────────────────

    /// <summary>
    /// 列出桌面上的所有文件和文件夹
    /// </summary>
    /// <returns>文件列表 JSON 字符串</returns>
    public string GetDesktopFiles()
    {
        try
        {
            var result = new List<object>();
            var desktops = new[] { DesktopPath, CommonDesktopPath }.Distinct();

            foreach (var desktop in desktops)
            {
                if (!Directory.Exists(desktop)) continue;

                foreach (var file in Directory.GetFiles(desktop))
                {
                    var fi = new FileInfo(file);
                    result.Add(new
                    {
                        name = fi.Name,
                        path = fi.FullName,
                        type = "file",
                        extension = fi.Extension,
                        size = fi.Length,
                        sizeText = FormatSize(fi.Length),
                        lastModified = fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm")
                    });
                }

                foreach (var dir in Directory.GetDirectories(desktop))
                {
                    var di = new DirectoryInfo(dir);
                    result.Add(new
                    {
                        name = di.Name,
                        path = di.FullName,
                        type = "folder",
                        extension = "",
                        size = 0,
                        sizeText = "-",
                        lastModified = di.LastWriteTime.ToString("yyyy-MM-dd HH:mm")
                    });
                }
            }

            return System.Text.Json.JsonSerializer.Serialize(new
            {
                success = true,
                count = result.Count,
                files = result
            });
        }
        catch (Exception ex)
        {
            return System.Text.Json.JsonSerializer.Serialize(new { success = false, error = ex.Message });
        }
    }

    // ── 2. 整理桌面 ────────────────────────────────

    /// <summary>
    /// 按文件扩展名分类整理桌面文件
    /// 在桌面创建分类文件夹（图片/文档/视频/音乐/压缩包/程序/代码/其他），把文件移入对应文件夹
    /// </summary>
    public string OrganizeDesktop()
    {
        try
        {
            var moved = new List<string>();
            var skipped = new List<string>();
            var categories = CategoryFolders.Keys.ToList();
            categories.Add("其他");

            // 创建分类文件夹
            foreach (var cat in categories)
            {
                var dir = Path.Combine(DesktopPath, cat);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            }

            // 遍历桌面文件（仅用户桌面，不处理公共桌面）
            foreach (var file in Directory.GetFiles(DesktopPath))
            {
                var fi = new FileInfo(file);
                // 跳过桌面 ini 文件和临时文件
                if (fi.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) ||
                    fi.Name.StartsWith("~", StringComparison.Ordinal))
                {
                    skipped.Add(fi.Name);
                    continue;
                }

                var cat = GetCategory(fi.Extension);
                var targetDir = Path.Combine(DesktopPath, cat);
                var targetPath = Path.Combine(targetDir, fi.Name);

                // 处理重名
                targetPath = GetUniquePath(targetPath);

                try
                {
                    fi.MoveTo(targetPath);
                    moved.Add($"{fi.Name} → {cat}/");
                }
                catch (Exception ex)
                {
                    skipped.Add($"{fi.Name}（失败：{ex.Message}）");
                }
            }

            return System.Text.Json.JsonSerializer.Serialize(new
            {
                success = true,
                movedCount = moved.Count,
                skippedCount = skipped.Count,
                moved = moved,
                skipped = skipped
            });
        }
        catch (Exception ex)
        {
            return System.Text.Json.JsonSerializer.Serialize(new { success = false, error = ex.Message });
        }
    }

    // ── 3. 移动文件 ────────────────────────────────

    /// <summary>
    /// 移动文件到指定目录
    /// · 批量移动属于高敏感操作，会先弹出确认对话框
    /// · 操作前会记录撤回状态，支持用户说"Aura 撤回"
    /// </summary>
    /// <param name="sourcePath">源文件完整路径</param>
    /// <param name="targetDir">目标目录路径</param>
    public async Task<string> MoveFilesAsync(string sourcePath, string targetDir)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
                return Err("源路径不能为空");
            if (string.IsNullOrWhiteSpace(targetDir))
                return Err("目标目录不能为空");

            if (!File.Exists(sourcePath) && !Directory.Exists(sourcePath))
                return Err($"源路径不存在：{sourcePath}");

            // 高敏感操作：先弹出确认对话框
            string displayName = Path.GetFileName(sourcePath.TrimEnd('\\', '/'));
            bool confirmed = await ConfirmDialogService.ShowAsync(
                "确认移动文件",
                $"即将移动：\n{displayName}\n\n到目录：\n{targetDir}\n\n是否确认？",
                "确认移动",
                "取消");

            if (!confirmed)
                return JsonSerializer.Serialize(new { success = false, error = "用户取消了移动操作" });

            // 创建目标目录
            if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);

            var moved = new List<string>();
            string? movedToPath = null;

            // 文件
            if (File.Exists(sourcePath))
            {
                var fileName = Path.GetFileName(sourcePath);
                var targetPath = GetUniquePath(Path.Combine(targetDir, fileName));
                File.Move(sourcePath, targetPath);
                moved.Add(fileName);
                movedToPath = targetPath;

                // 记录撤回状态：记录移动前的位置，回滚时把文件移回原位置
                UndoService.Instance.Record(
                    description: $"移动文件 {fileName} 到 {targetDir}",
                    operationType: "file_move",
                    stateBeforeJson: JsonSerializer.Serialize(new { originalPath = sourcePath }),
                    rollbackAction: "restore_file_location",
                    rollbackArgsJson: JsonSerializer.Serialize(new
                    {
                        currentPath = targetPath,
                        originalPath = sourcePath
                    }));
            }
            // 文件夹
            else if (Directory.Exists(sourcePath))
            {
                var dirName = Path.GetFileName(sourcePath.TrimEnd('\\', '/'));
                var targetPath = GetUniquePath(Path.Combine(targetDir, dirName));
                Directory.Move(sourcePath, targetPath);
                moved.Add(dirName + "/");
                movedToPath = targetPath;

                // 记录撤回状态
                UndoService.Instance.Record(
                    description: $"移动文件夹 {dirName} 到 {targetDir}",
                    operationType: "file_move",
                    stateBeforeJson: JsonSerializer.Serialize(new { originalPath = sourcePath }),
                    rollbackAction: "restore_file_location",
                    rollbackArgsJson: JsonSerializer.Serialize(new
                    {
                        currentPath = targetPath,
                        originalPath = sourcePath
                    }));
            }

            return JsonSerializer.Serialize(new
            {
                success = true,
                movedCount = moved.Count,
                moved = moved,
                targetDir = targetDir,
                movedToPath = movedToPath
            });
        }
        catch (Exception ex)
        {
            return Err(ex.Message);
        }
    }

    /// <summary>
    /// 移动文件到指定目录（同步包装，供旧调用使用）
    /// </summary>
    public string MoveFiles(string sourcePath, string targetDir)
        => MoveFilesAsync(sourcePath, targetDir).GetAwaiter().GetResult();

    // ── 4. 删除文件（到回收站）────────────────────

    /// <summary>
    /// 将文件移动到回收站（可恢复）
    /// · 删除属于高敏感操作，会先弹出确认对话框
    /// · 操作前会记录撤回状态（提示用户可在回收站还原）
    /// </summary>
    /// <param name="filePath">文件完整路径</param>
    public async Task<string> DeleteFileAsync(string filePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return Err("文件路径不能为空");

            if (!File.Exists(filePath) && !Directory.Exists(filePath))
                return Err($"路径不存在：{filePath}");

            // 高敏感操作：先弹出确认对话框
            string displayName = Path.GetFileName(filePath.TrimEnd('\\', '/'));
            bool confirmed = await ConfirmDialogService.ShowAsync(
                "确认删除文件",
                $"即将删除：\n{displayName}\n\n文件将被移到回收站（可从回收站还原）。\n是否确认？",
                "确认删除",
                "取消");

            if (!confirmed)
                return JsonSerializer.Serialize(new { success = false, error = "用户取消了删除操作" });

            // 使用 SHFileOperation 移到回收站
            bool ok = SendToRecycleBin(filePath);
            if (!ok)
            {
                // 回退：直接删除
                if (File.Exists(filePath)) File.Delete(filePath);
                else if (Directory.Exists(filePath)) Directory.Delete(filePath, true);
            }

            // 记录撤回状态：提示用户文件可在回收站还原
            UndoService.Instance.Record(
                description: $"删除文件 {displayName}",
                operationType: "file_delete",
                stateBeforeJson: JsonSerializer.Serialize(new { originalPath = filePath, recycled = ok }),
                rollbackAction: "restore_recycled_file",
                rollbackArgsJson: JsonSerializer.Serialize(new { originalPath = filePath }));

            return JsonSerializer.Serialize(new
            {
                success = true,
                deleted = Path.GetFileName(filePath),
                recycled = ok
            });
        }
        catch (Exception ex)
        {
            return Err(ex.Message);
        }
    }

    /// <summary>
    /// 删除文件（同步包装，供旧调用使用）
    /// </summary>
    public string DeleteFile(string filePath)
        => DeleteFileAsync(filePath).GetAwaiter().GetResult();

    // ── 4.1 复制文件 ────────────────────────────────

    /// <summary>
    /// 复制文件或文件夹到指定目录
    /// · 操作前会记录撤回状态（回滚时删除复制产生的副本）
    /// </summary>
    /// <param name="sourcePath">源文件完整路径</param>
    /// <param name="targetDir">目标目录路径</param>
    public async Task<string> CopyFileAsync(string sourcePath, string targetDir)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
                return Err("源路径不能为空");
            if (string.IsNullOrWhiteSpace(targetDir))
                return Err("目标目录不能为空");

            if (!File.Exists(sourcePath) && !Directory.Exists(sourcePath))
                return Err($"源路径不存在：{sourcePath}");

            // 创建目标目录
            if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);

            var copied = new List<string>();
            string? copiedToPath = null;

            // 文件
            if (File.Exists(sourcePath))
            {
                var fileName = Path.GetFileName(sourcePath);
                var targetPath = GetUniquePath(Path.Combine(targetDir, fileName));
                File.Copy(sourcePath, targetPath);
                copied.Add(fileName);
                copiedToPath = targetPath;

                // 记录撤回状态：回滚时删除复制产生的副本
                UndoService.Instance.Record(
                    description: $"复制文件 {fileName} 到 {targetDir}",
                    operationType: "file_copy",
                    stateBeforeJson: JsonSerializer.Serialize(new { sourcePath = sourcePath }),
                    rollbackAction: "remove_copied_file",
                    rollbackArgsJson: JsonSerializer.Serialize(new { copiedPath = targetPath }));
            }
            // 文件夹（递归复制）
            else if (Directory.Exists(sourcePath))
            {
                var dirName = Path.GetFileName(sourcePath.TrimEnd('\\', '/'));
                var targetPath = GetUniquePath(Path.Combine(targetDir, dirName));
                CopyDirectory(sourcePath, targetPath);
                copied.Add(dirName + "/");
                copiedToPath = targetPath;

                // 记录撤回状态
                UndoService.Instance.Record(
                    description: $"复制文件夹 {dirName} 到 {targetDir}",
                    operationType: "file_copy",
                    stateBeforeJson: JsonSerializer.Serialize(new { sourcePath = sourcePath }),
                    rollbackAction: "remove_copied_file",
                    rollbackArgsJson: JsonSerializer.Serialize(new { copiedPath = targetPath }));
            }

            return await Task.FromResult(JsonSerializer.Serialize(new
            {
                success = true,
                copiedCount = copied.Count,
                copied = copied,
                targetDir = targetDir,
                copiedToPath = copiedToPath
            }));
        }
        catch (Exception ex)
        {
            return Err(ex.Message);
        }
    }

    /// <summary>递归复制目录</summary>
    private static void CopyDirectory(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var name = Path.GetFileName(file);
            File.Copy(file, Path.Combine(targetDir, name), overwrite: true);
        }
        foreach (var dir in Directory.GetDirectories(sourceDir))
        {
            var name = Path.GetFileName(dir.TrimEnd('\\', '/'));
            CopyDirectory(dir, Path.Combine(targetDir, name));
        }
    }

    // ── 4.2 重命名文件 ────────────────────────────────

    /// <summary>
    /// 重命名文件或文件夹
    /// · 操作前会记录撤回状态（回滚时改回原名）
    /// </summary>
    /// <param name="filePath">文件完整路径</param>
    /// <param name="newName">新文件名（仅文件名，不含路径）</param>
    public async Task<string> RenameFileAsync(string filePath, string newName)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return Err("文件路径不能为空");
            if (string.IsNullOrWhiteSpace(newName))
                return Err("新文件名不能为空");

            if (!File.Exists(filePath) && !Directory.Exists(filePath))
                return Err($"路径不存在：{filePath}");

            // 记录原文件名用于撤回
            string originalName = Path.GetFileName(filePath.TrimEnd('\\', '/'));
            string dir = Path.GetDirectoryName(filePath) ?? "";
            string targetPath = Path.Combine(dir, newName);

            // 处理重名
            if (File.Exists(targetPath) || Directory.Exists(targetPath))
                targetPath = GetUniquePath(targetPath);

            // 重命名
            if (File.Exists(filePath))
                File.Move(filePath, targetPath);
            else if (Directory.Exists(filePath))
                Directory.Move(filePath, targetPath);

            // 记录撤回状态：回滚时把文件名改回原名
            UndoService.Instance.Record(
                description: $"重命名 {originalName} → {newName}",
                operationType: "file_rename",
                stateBeforeJson: JsonSerializer.Serialize(new { originalName = originalName }),
                rollbackAction: "restore_file_name",
                rollbackArgsJson: JsonSerializer.Serialize(new
                {
                    currentPath = targetPath,
                    originalName = originalName
                }));

            return await Task.FromResult(JsonSerializer.Serialize(new
            {
                success = true,
                oldName = originalName,
                newName = newName,
                newPath = targetPath
            }));
        }
        catch (Exception ex)
        {
            return Err(ex.Message);
        }
    }

    // ── 5. 启动应用 ────────────────────────────────

    /// <summary>常见应用名映射</summary>
    private static readonly Dictionary<string, string> AppAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["记事本"] = "notepad.exe",
        ["notepad"] = "notepad.exe",
        ["计算器"] = "calc.exe",
        ["calculator"] = "calc.exe",
        ["资源管理器"] = "explorer.exe",
        ["explorer"] = "explorer.exe",
        ["文件资源管理器"] = "explorer.exe",
        ["画图"] = "mspaint.exe",
        ["paint"] = "mspaint.exe",
        ["mspaint"] = "mspaint.exe",
        ["截图工具"] = "snippingtool.exe",
        ["snipping"] = "snippingtool.exe",
        ["命令提示符"] = "cmd.exe",
        ["cmd"] = "cmd.exe",
        ["终端"] = "wt.exe",
        ["terminal"] = "wt.exe",
        ["powershell"] = "powershell.exe",
        ["PowerShell"] = "powershell.exe",
        ["任务管理器"] = "taskmgr.exe",
        ["taskmgr"] = "taskmgr.exe",
        ["控制面板"] = "control.exe",
        ["control"] = "control.exe",
        ["注册表"] = "regedit.exe",
        ["regedit"] = "regedit.exe",
        ["写字板"] = "write.exe",
        ["write"] = "write.exe",
        ["Edge"] = "msedge.exe",
        ["edge"] = "msedge.exe",
        ["Chrome"] = "chrome.exe",
        ["chrome"] = "chrome.exe",
        ["浏览器"] = "msedge.exe",
        ["设置"] = "ms-settings:",
        ["settings"] = "ms-settings:",
        ["记事本++"] = "notepad++.exe",
        ["vscode"] = "code.exe",
        ["VSCode"] = "code.exe",
        ["Visual Studio Code"] = "code.exe",
    };

    /// <summary>
    /// 启动应用程序
    /// </summary>
    /// <param name="appName">应用名称（中英文均可）</param>
    public string OpenApp(string appName)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(appName))
                return Err("应用名称不能为空");

            appName = appName.Trim();

            // 查找映射
            string exe = appName;
            if (AppAliases.TryGetValue(appName, out var mapped))
            {
                exe = mapped;
            }

            // 启动
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true
            };

            Process.Start(psi);

            return System.Text.Json.JsonSerializer.Serialize(new
            {
                success = true,
                app = appName,
                launched = exe
            });
        }
        catch (Exception ex)
        {
            return Err($"无法启动应用「{appName}」：{ex.Message}");
        }
    }

    // ── 辅助方法 ───────────────────────────────────

    /// <summary>格式化文件大小</summary>
    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024 * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
    }

    /// <summary>获取不冲突的目标路径（自动加序号）</summary>
    private static string GetUniquePath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return path;

        var dir = Path.GetDirectoryName(path) ?? "";
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);

        int n = 1;
        while (true)
        {
            var newPath = Path.Combine(dir, $"{name} ({n}){ext}");
            if (!File.Exists(newPath) && !Directory.Exists(newPath)) return newPath;
            n++;
        }
    }

    private static string Err(string msg) =>
        System.Text.Json.JsonSerializer.Serialize(new { success = false, error = msg });

    // ── Win32 回收站 API ───────────────────────────

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_SILENT = 0x0004;

    /// <summary>把文件或文件夹移到回收站</summary>
    private static bool SendToRecycleBin(string path)
    {
        try
        {
            // 路径必须以两个 \0 结尾
            var from = path + "\0\0";
            var op = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                pFrom = from,
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT
            };
            int ret = SHFileOperation(ref op);
            return ret == 0;
        }
        catch
        {
            return false;
        }
    }
}
