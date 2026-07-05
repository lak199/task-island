using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace TaskIsland;

/// <summary>
/// 撤回操作记录（单条）
/// </summary>
public class UndoEntry
{
    /// <summary>操作描述（用于 UI 显示和确认对话框）</summary>
    public string Description { get; set; } = "";

    /// <summary>操作类型：file_move / file_delete / file_rename / file_copy / setting_change</summary>
    public string OperationType { get; set; } = "";

    /// <summary>操作时间</summary>
    public DateTime Time { get; set; } = DateTime.Now;

    /// <summary>操作前状态快照（JSON 格式，记录文件路径、位置等）</summary>
    public string StateBeforeJson { get; set; } = "";

    /// <summary>回滚函数标识（用于 UndoService 执行回滚）</summary>
    public string RollbackAction { get; set; } = "";

    /// <summary>回滚所需的参数（JSON 格式）</summary>
    public string RollbackArgsJson { get; set; } = "";
}

/// <summary>
/// Nova 撤回服务（V15）
/// · 在执行任何操作前记录当前状态（文件位置、系统设置等）
/// · 用户说"Nova 撤回"或"撤销刚才的操作"时触发回滚
/// · 支持多级撤回（最多保留最近 10 次操作，至少可撤回最近 3 次）
/// · 撤回操作本身也需要用户确认
/// </summary>
public class UndoService
{
    public static UndoService Instance { get; } = new();

    /// <summary>最大保留的撤回记录数（超出后丢弃最旧的）</summary>
    private const int MaxEntries = 10;

    /// <summary>撤回记录栈（最新操作在尾部）</summary>
    private readonly List<UndoEntry> _entries = new();

    /// <summary>锁对象，保证多线程安全</summary>
    private readonly object _lock = new();

    private UndoService() { }

    /// <summary>当前可撤回的操作数量</summary>
    public int Count
    {
        get
        {
            lock (_lock) return _entries.Count;
        }
    }

    /// <summary>获取最近一次操作描述（无操作返回空字符串）</summary>
    public string LastOperationDescription
    {
        get
        {
            lock (_lock)
            {
                if (_entries.Count == 0) return "";
                return _entries[^1].Description;
            }
        }
    }

    /// <summary>
    /// 注册一条撤回记录（在执行操作前调用）
    /// </summary>
    /// <param name="description">操作描述，如"删除文件 D:\test.txt"</param>
    /// <param name="operationType">操作类型</param>
    /// <param name="stateBeforeJson">操作前状态 JSON</param>
    /// <param name="rollbackAction">回滚动作标识</param>
    /// <param name="rollbackArgsJson">回滚参数 JSON</param>
    public void Record(string description, string operationType,
        string stateBeforeJson, string rollbackAction, string rollbackArgsJson)
    {
        var entry = new UndoEntry
        {
            Description = description,
            OperationType = operationType,
            Time = DateTime.Now,
            StateBeforeJson = stateBeforeJson,
            RollbackAction = rollbackAction,
            RollbackArgsJson = rollbackArgsJson
        };

        lock (_lock)
        {
            _entries.Add(entry);
            // 超出最大保留数时丢弃最旧的
            while (_entries.Count > MaxEntries)
                _entries.RemoveAt(0);
        }

        Console.WriteLine($"[UndoService] 已记录操作：{description}");
    }

    /// <summary>
    /// 获取最近 N 条操作描述（用于 AI 列出可撤回的操作）
    /// </summary>
    public List<string> GetRecentDescriptions(int count = 3)
    {
        lock (_lock)
        {
            var result = new List<string>();
            int start = Math.Max(0, _entries.Count - count);
            for (int i = _entries.Count - 1; i >= start; i--)
            {
                result.Add($"[{_entries[i].Time:HH:mm:ss}] {_entries[i].Description}");
            }
            return result;
        }
    }

    /// <summary>
    /// 撤回最近一次操作（弹出确认对话框，用户确认后执行回滚）
    /// </summary>
    /// <returns>(是否撤回成功, 描述信息)</returns>
    public async Task<(bool success, string message)> UndoLastAsync()
    {
        UndoEntry? entry;
        lock (_lock)
        {
            if (_entries.Count == 0)
                return (false, "没有可撤回的操作");
            entry = _entries[^1];
        }

        // 撤回操作也需要用户确认
        bool confirmed = await ConfirmDialogService.ShowAsync(
            "确认撤回",
            $"即将撤回操作：\n{entry.Description}\n\n是否确认撤回？",
            "确认撤回",
            "取消");

        if (!confirmed)
            return (false, "用户取消了撤回操作");

        // 执行回滚
        var (ok, msg) = await ExecuteRollbackAsync(entry);

        if (ok)
        {
            // 回滚成功，从记录栈中移除
            lock (_lock)
            {
                _entries.Remove(entry);
            }
            Console.WriteLine($"[UndoService] 撤回成功：{entry.Description}");
            return (true, $"已撤回：{entry.Description}");
        }
        else
        {
            return (false, $"撤回失败：{msg}");
        }
    }

    /// <summary>
    /// 撤回指定索引的操作（从最近往前数，0=最近一次）
    /// </summary>
    public async Task<(bool success, string message)> UndoAtAsync(int indexFromLast)
    {
        UndoEntry? entry;
        lock (_lock)
        {
            int idx = _entries.Count - 1 - indexFromLast;
            if (idx < 0 || idx >= _entries.Count)
                return (false, "索引超出范围");
            entry = _entries[idx];
        }

        bool confirmed = await ConfirmDialogService.ShowAsync(
            "确认撤回",
            $"即将撤回操作：\n{entry.Description}\n\n注意：这会跳过之后的所有操作。是否确认？",
            "确认撤回",
            "取消");

        if (!confirmed)
            return (false, "用户取消了撤回操作");

        var (ok, msg) = await ExecuteRollbackAsync(entry);

        if (ok)
        {
            lock (_lock)
            {
                _entries.Remove(entry);
            }
            return (true, $"已撤回：{entry.Description}");
        }
        return (false, $"撤回失败：{msg}");
    }

    /// <summary>清空所有撤回记录</summary>
    public void Clear()
    {
        lock (_lock) _entries.Clear();
    }

    // ── 回滚执行 ───────────────────────────────────

    /// <summary>根据回滚动作标识执行对应的回滚逻辑</summary>
    private async Task<(bool success, string message)> ExecuteRollbackAsync(UndoEntry entry)
    {
        try
        {
            switch (entry.RollbackAction)
            {
                case "restore_file_location":
                    // 把文件移回原位置
                    return await Task.Run(() => RollbackFileLocation(entry.RollbackArgsJson));

                case "restore_recycled_file":
                    // 从回收站还原（提示用户手动还原，因为 .NET 没有直接的还原 API）
                    return (true, "已删除的文件可在回收站中手动还原（Windows 不提供程序化还原 API）");

                case "restore_file_name":
                    // 把文件名改回原名
                    return await Task.Run(() => RollbackFileName(entry.RollbackArgsJson));

                case "remove_copied_file":
                    // 删除复制产生的副本
                    return await Task.Run(() => RollbackCopiedFile(entry.RollbackArgsJson));

                case "restore_setting":
                    // 恢复设置
                    return await Task.Run(() => RollbackSetting(entry.RollbackArgsJson));

                default:
                    return (false, $"未知的回滚动作：{entry.RollbackAction}");
            }
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>回滚文件移动：把文件从新位置移回原位置</summary>
    private (bool, string) RollbackFileLocation(string argsJson)
    {
        using var doc = JsonDocument.Parse(argsJson);
        string currentPath = doc.RootElement.GetProperty("currentPath").GetString() ?? "";
        string originalPath = doc.RootElement.GetProperty("originalPath").GetString() ?? "";

        if (!File.Exists(currentPath) && !Directory.Exists(currentPath))
            return (false, $"文件已不存在：{currentPath}");

        // 如果原位置已被占用，加 _undo 后缀
        string target = originalPath;
        if (File.Exists(target) || Directory.Exists(target))
            target = GetUniquePath(target);

        if (File.Exists(currentPath))
            File.Move(currentPath, target);
        else if (Directory.Exists(currentPath))
            Directory.Move(currentPath, target);

        return (true, $"已将文件移回：{target}");
    }

    /// <summary>回滚文件重命名：把文件名改回原名</summary>
    private (bool, string) RollbackFileName(string argsJson)
    {
        using var doc = JsonDocument.Parse(argsJson);
        string currentPath = doc.RootElement.GetProperty("currentPath").GetString() ?? "";
        string originalName = doc.RootElement.GetProperty("originalName").GetString() ?? "";

        if (!File.Exists(currentPath) && !Directory.Exists(currentPath))
            return (false, $"文件已不存在：{currentPath}");

        string dir = Path.GetDirectoryName(currentPath) ?? "";
        string targetPath = Path.Combine(dir, originalName);

        if (File.Exists(targetPath) || Directory.Exists(targetPath))
            targetPath = GetUniquePath(targetPath);

        if (File.Exists(currentPath))
            File.Move(currentPath, targetPath);
        else if (Directory.Exists(currentPath))
            Directory.Move(currentPath, targetPath);

        return (true, $"已将文件名改回：{originalName}");
    }

    /// <summary>回滚文件复制：删除复制产生的副本</summary>
    private (bool, string) RollbackCopiedFile(string argsJson)
    {
        using var doc = JsonDocument.Parse(argsJson);
        string copiedPath = doc.RootElement.GetProperty("copiedPath").GetString() ?? "";

        if (!File.Exists(copiedPath) && !Directory.Exists(copiedPath))
            return (false, $"副本已不存在：{copiedPath}");

        // 复制产生的副本是新生成的，直接删除即可（不是用户原文件）
        if (File.Exists(copiedPath))
            File.Delete(copiedPath);
        else if (Directory.Exists(copiedPath))
            Directory.Delete(copiedPath, true);

        return (true, $"已删除复制副本：{copiedPath}");
    }

    /// <summary>回滚设置变更</summary>
    private (bool, string) RollbackSetting(string argsJson)
    {
        using var doc = JsonDocument.Parse(argsJson);
        string key = doc.RootElement.GetProperty("key").GetString() ?? "";
        string oldValue = doc.RootElement.GetProperty("oldValue").GetString() ?? "";

        var settings = SettingsService.Instance.Settings;
        switch (key)
        {
            case "AccentColor":
                settings.AccentColor = oldValue;
                SettingsService.Instance.Save();
                AccentHelper.ApplyAccent(Avalonia.Media.Color.Parse(oldValue));
                return (true, $"已恢复主题色为 {oldValue}");
            default:
                return (false, $"不支持回滚的设置项：{key}");
        }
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
}
