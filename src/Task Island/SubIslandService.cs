using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;

namespace TaskIsland;

/// <summary>
/// 附属岛文件项数据模型
/// P1-9 修复：实现 IDisposable，在移除时释放 IconBitmap 避免内存泄漏
/// </summary>
public class DroppedFile : IDisposable
{
    public string FilePath { get; set; } = "";
    public string FileName { get; set; } = "";
    public bool IsPinned { get; set; }      // 是否固定
    public DateTime AddedTime { get; set; } = DateTime.Now;

    /// <summary>图标下方显示的短名称：最多 6 字符</summary>
    public string DisplayName => string.IsNullOrEmpty(FileName)
        ? "?"
        : (FileName.Length <= 6 ? FileName : FileName[..6] + "…");

    /// <summary>文件关联图标（运行时提取，不持久化）</summary>
    [JsonIgnore]
    public Bitmap? IconBitmap
    {
        get
        {
            if (_iconBitmap == null && !string.IsNullOrEmpty(FilePath))
                _iconBitmap = IconHelper.ExtractIcon(FilePath);
            return _iconBitmap;
        }
    }

    [JsonIgnore]
    private Bitmap? _iconBitmap;

    private bool _disposed;

    /// <summary>P1-9 修复：释放 IconBitmap 持有的非托管资源</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_iconBitmap != null)
        {
            try { _iconBitmap.Dispose(); } catch { }
            _iconBitmap = null;
        }
    }
}

/// <summary>
/// 附属岛服务
/// · 管理拖入文件 + 固定应用 + 最近文件
/// · 持久化到 dropped_files.json / pinned_apps.json
/// · ObservableCollection 供 UI 绑定
/// </summary>
public class SubIslandService
{
    public static SubIslandService Instance { get; } = new();

    private static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TaskIsland");

    private static readonly string DroppedPath = Path.Combine(DataDir, "dropped_files.json");
    private static readonly string PinnedPath = Path.Combine(DataDir, "pinned_apps.json");

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    /// <summary>统一列表（固定项 + 临时拖入项），UI 绑定此集合</summary>
    public ObservableCollection<DroppedFile> Items { get; } = new();

    /// <summary>列表变更事件（用于触发保存和 UI 刷新）</summary>
    public event Action? ItemsChanged;

    private SubIslandService()
    {
        Load();
    }

    // ── 持久化 ──────────────────────────────────────

    private void Load()
    {
        try
        {
            // 固定项
            var pinned = LoadList(PinnedPath);
            // 临时拖入项
            var dropped = LoadList(DroppedPath);

            Items.Clear();
            foreach (var p in pinned) Items.Add(p);
            foreach (var d in dropped) Items.Add(d);
        }
        catch { }
    }

    private List<DroppedFile> LoadList(string path)
    {
        if (!File.Exists(path)) return new();
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<List<DroppedFile>>(json) ?? new();
    }

    /// <summary>异步保存到磁盘（避免阻塞 UI 线程，P2-22 修复）</summary>
    private async Task SaveAllAsync()
    {
        try
        {
            await Task.Run(() =>
            {
                Directory.CreateDirectory(DataDir);
                var pinned = Items.Where(x => x.IsPinned).ToList();
                var dropped = Items.Where(x => !x.IsPinned).ToList();
                File.WriteAllText(PinnedPath, JsonSerializer.Serialize(pinned, JsonOpts));
                File.WriteAllText(DroppedPath, JsonSerializer.Serialize(dropped, JsonOpts));
            });
        }
        catch { }
        ItemsChanged?.Invoke();
    }

    /// <summary>同步保存（向后兼容的封装）</summary>
    private void SaveAll()
    {
        // P2-22 修复：改为 fire-and-forget 异步执行，不阻塞 UI 线程
        _ = SaveAllAsync();
    }

    // ── 文件操作 ────────────────────────────────────

    /// <summary>添加拖入文件（临时，非固定）</summary>
    public void AddDropped(string filePath)
    {
        if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;
        // 去重
        if (Items.Any(x => string.Equals(x.FilePath, filePath, StringComparison.OrdinalIgnoreCase)))
            return;

        Items.Add(new DroppedFile
        {
            FilePath = filePath,
            FileName = Path.GetFileNameWithoutExtension(filePath),
            IsPinned = false,
            AddedTime = DateTime.Now
        });
        SaveAll();
    }

    /// <summary>固定一个文件（拖入项转为固定，或直接固定 .exe）</summary>
    public void Pin(DroppedFile item)
    {
        item.IsPinned = true;
        // 移到列表开头（固定项在前）
        var idx = Items.IndexOf(item);
        if (idx > 0)
        {
            Items.RemoveAt(idx);
            Items.Insert(0, item);
        }
        SaveAll();
    }

    /// <summary>直接固定一个 exe 路径</summary>
    public void PinExe(string exePath)
    {
        if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return;
        if (Items.Any(x => string.Equals(x.FilePath, exePath, StringComparison.OrdinalIgnoreCase) && x.IsPinned))
            return;

        Items.Insert(0, new DroppedFile
        {
            FilePath = exePath,
            FileName = Path.GetFileNameWithoutExtension(exePath),
            IsPinned = true,
            AddedTime = DateTime.Now
        });
        SaveAll();
    }

    /// <summary>移除一个项</summary>
    public void Remove(DroppedFile item)
    {
        Items.Remove(item);
        // P1-9 修复：释放被移除项持有的 IconBitmap 资源
        try { item.Dispose(); } catch { }
        SaveAll();
    }

    /// <summary>清空所有项（用于关闭/重置场景）</summary>
    public void ClearAll()
    {
        foreach (var item in Items)
        {
            try { item.Dispose(); } catch { }
        }
        Items.Clear();
        SaveAll();
    }

    /// <summary>移动项位置（拖拽排序）</summary>
    public void Move(DroppedFile item, int newIndex)
    {
        var oldIndex = Items.IndexOf(item);
        if (oldIndex < 0 || oldIndex == newIndex) return;
        Items.Move(oldIndex, newIndex);
        SaveAll();
    }

    /// <summary>获取最近打开的文件（Windows Recent）</summary>
    public List<DroppedFile> GetRecentFiles(int count = 5)
    {
        var result = new List<DroppedFile>();
        try
        {
            var recentDir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
            if (!Directory.Exists(recentDir)) return result;

            // 读取 .lnk 文件的最近修改时间排序
            var files = new DirectoryInfo(recentDir)
                .GetFiles("*.lnk")
                .OrderByDescending(f => f.LastWriteTime)
                .Take(count);

            foreach (var f in files)
            {
                // 简单处理：显示 lnk 文件名（不带扩展）
                result.Add(new DroppedFile
                {
                    FilePath = f.FullName,
                    FileName = Path.GetFileNameWithoutExtension(f.Name),
                    IsPinned = false,
                    AddedTime = f.LastWriteTime
                });
            }
        }
        catch { }
        return result;
    }
}
