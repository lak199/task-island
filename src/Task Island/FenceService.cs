using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// 桌面分区服务（V17 新增 — 智能桌面分区）
/// · 管理分区配置（增删改查、持久化到 fences.json）
/// · 管理分区窗口的创建/显示/隐藏
/// · 处理文件拖入分区后的移动逻辑
/// </summary>
public class FenceService
{
    public static FenceService Instance { get; } = new();

    private static readonly string DataPath = Path.Combine(
        AppContext.BaseDirectory, "fences.json");

    /// <summary>所有分区配置（UI 绑定用）</summary>
    public ObservableCollection<FenceConfig> Fences { get; } = new();

    /// <summary>当前活跃的分区窗口（Id → 窗口实例）</summary>
    private readonly Dictionary<Guid, FenceWindow> _windows = new();

    /// <summary>配置变更时触发（用于刷新 UI）</summary>
    public event Action? FencesChanged;

    private FenceService()
    {
        Load();
    }

    // ── 持久化 ──────────────────────────────────────

    /// <summary>从 fences.json 加载配置</summary>
    private void Load()
    {
        try
        {
            if (File.Exists(DataPath))
            {
                var json = File.ReadAllText(DataPath);
                var list = JsonSerializer.Deserialize<List<FenceConfig>>(json) ?? new();
                Fences.Clear();
                foreach (var f in list) Fences.Add(f);
                Console.WriteLine($"[Fence] 已加载 {Fences.Count} 个分区配置");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Fence] 加载配置失败：{ex.Message}");
        }
    }

    /// <summary>保存配置到 fences.json</summary>
    public void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(Fences.ToList(),
                new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(DataPath, json);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Fence] 保存配置失败：{ex.Message}");
        }
    }

    // ── 分区管理 ───────────────────────────────────

    /// <summary>添加新分区</summary>
    public FenceConfig AddFence(string name, string color, string targetFolder,
        List<string>? extensions = null, double x = 100, double y = 100,
        double width = 200, double height = 150)
    {
        var fence = new FenceConfig
        {
            Name = name,
            Color = color,
            TargetFolder = targetFolder,
            Extensions = extensions ?? new List<string>(),
            X = x,
            Y = y,
            Width = width,
            Height = height
        };

        Fences.Add(fence);
        Save();
        ShowFence(fence);
        FencesChanged?.Invoke();
        return fence;
    }

    /// <summary>更新分区配置</summary>
    public void UpdateFence(FenceConfig fence)
    {
        Save();

        // 刷新窗口
        if (_windows.TryGetValue(fence.Id, out var window))
        {
            Dispatcher.UIThread.Post(() => window.ApplyConfig(fence));
        }

        FencesChanged?.Invoke();
    }

    /// <summary>删除分区</summary>
    public void DeleteFence(Guid id)
    {
        var fence = Fences.FirstOrDefault(f => f.Id == id);
        if (fence == null) return;

        Fences.Remove(fence);

        // 关闭窗口
        if (_windows.TryGetValue(id, out var window))
        {
            Dispatcher.UIThread.Post(() => window.Close());
            _windows.Remove(id);
        }

        Save();
        FencesChanged?.Invoke();
    }

    // ── 窗口管理 ───────────────────────────────────

    /// <summary>恢复所有分区窗口（应用启动时调用）</summary>
    public void RestoreAllFences()
    {
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var fence in Fences.Where(f => f.Enabled))
            {
                ShowFence(fence);
            }
            Console.WriteLine($"[Fence] 已恢复 {Fences.Count(f => f.Enabled)} 个分区窗口");
        });
    }

    /// <summary>显示指定分区的窗口</summary>
    public void ShowFence(FenceConfig fence)
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (_windows.TryGetValue(fence.Id, out var existing))
                {
                    existing.ApplyConfig(fence);
                    if (!existing.IsVisible) existing.Show();
                    return;
                }

                var window = new FenceWindow();
                window.ApplyConfig(fence);
                window.Show();
                _windows[fence.Id] = window;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Fence] 显示分区窗口失败：{ex.Message}");
            }
        });
    }

    /// <summary>关闭所有分区窗口</summary>
    public void HideAllFences()
    {
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var window in _windows.Values)
            {
                try { window.Close(); } catch { }
            }
            _windows.Clear();
        });
    }

    /// <summary>更新分区位置（拖动后保存）</summary>
    public void UpdateFencePosition(Guid id, double x, double y)
    {
        var fence = Fences.FirstOrDefault(f => f.Id == id);
        if (fence == null) return;
        fence.X = x;
        fence.Y = y;
        Save();
    }

    // ── 文件归类 ───────────────────────────────────

    /// <summary>
    /// 将文件移动到分区的目标文件夹
    /// </summary>
    /// <param name="fence">分区配置</param>
    /// <param name="filePath">拖入的文件路径</param>
    /// <returns>(是否成功, 描述消息)</returns>
    public (bool success, string message) MoveFileToFence(FenceConfig fence, string filePath)
    {
        try
        {
            if (!File.Exists(filePath) && !Directory.Exists(filePath))
                return (false, "文件不存在");

            // 检查扩展名是否匹配（空列表表示接受所有）
            if (fence.Extensions.Count > 0)
            {
                var ext = Path.GetExtension(filePath).ToLowerInvariant();
                if (!string.IsNullOrEmpty(ext) && !fence.Extensions.Any(e => e.ToLowerInvariant() == ext))
                {
                    return (false, $"该分区不接受 {ext} 文件");
                }
            }

            // 确保目标文件夹存在
            if (string.IsNullOrWhiteSpace(fence.TargetFolder))
                return (false, "未设置目标文件夹");

            Directory.CreateDirectory(fence.TargetFolder);

            // 移动文件
            var fileName = Path.GetFileName(filePath);
            var destPath = Path.Combine(fence.TargetFolder, fileName);

            // 处理同名文件
            if (File.Exists(destPath))
            {
                var nameWithoutExt = Path.GetFileNameWithoutExtension(fileName);
                var ext = Path.GetExtension(fileName);
                destPath = Path.Combine(fence.TargetFolder,
                    $"{nameWithoutExt}_{DateTime.Now:HHmmss}{ext}");
            }

            if (File.Exists(filePath))
            {
                File.Move(filePath, destPath);
            }
            else if (Directory.Exists(filePath))
            {
                Directory.Move(filePath, destPath);
            }

            return (true, $"已将 {fileName} 移动到 {fence.Name}");
        }
        catch (Exception ex)
        {
            return (false, $"移动失败：{ex.Message}");
        }
    }

    /// <summary>统计目标文件夹中匹配扩展名的文件数</summary>
    public int GetFileCount(FenceConfig fence)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(fence.TargetFolder) || !Directory.Exists(fence.TargetFolder))
                return 0;

            if (fence.Extensions.Count == 0)
                return Directory.GetFiles(fence.TargetFolder).Length;

            return Directory.GetFiles(fence.TargetFolder)
                .Count(f => fence.Extensions.Any(e =>
                    e.Equals(Path.GetExtension(f), StringComparison.OrdinalIgnoreCase)));
        }
        catch { return 0; }
    }
}
