using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace TaskIsland;

/// <summary>
/// 回收站辅助类（V36）
/// · 封装 Windows SHFileOperation API（FO_DELETE + FOF_ALLOWUNDO）
/// · 提供"移到回收站"能力，区别于直接 File.Delete
/// · 提供"清空回收站"和"获取回收站大小"
/// · 失败时回退到直接删除（不进回收站）
/// </summary>
public static class RecycleBinHelper
{
    /// <summary>FO_DELETE 操作码</summary>
    private const int FO_DELETE = 0x0003;

    /// <summary>FOF_ALLOWUNDO：允许从回收站恢复</summary>
    private const short FOF_ALLOWUNDO = 0x0040;

    /// <summary>FOF_NOCONFIRMATION：不显示确认对话框</summary>
    private const short FOF_NOCONFIRMATION = 0x0010;

    /// <summary>FOF_SILENT：不显示任何进度 UI</summary>
    private const short FOF_SILENT = 0x0004;

    /// <summary>FOF_NOERRORUI：出错时不弹错误框</summary>
    private const short FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public int wFunc;
        public IntPtr pFrom;
        public IntPtr pTo;
        public short fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Auto)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT FileOp);

    /// <summary>将文件或目录移到回收站（不进回收站则直接删除）</summary>
    /// <returns>true 表示成功，false 表示失败</returns>
    public static bool MoveToRecycleBin(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        if (!File.Exists(path) && !Directory.Exists(path)) return false;

        try
        {
            // pFrom 必须是双 null 结尾的字符串
            var source = path + "\0\0";
            var buffer = Marshal.StringToHGlobalAuto(source);

            var fileOp = new SHFILEOPSTRUCT
            {
                hwnd = IntPtr.Zero,
                wFunc = FO_DELETE,
                pFrom = buffer,
                pTo = IntPtr.Zero,
                // V52.5：加 FOF_SILENT 抑制 shell 进度对话框
                // 修复：清理垃圾时逐文件调 SHFileOperation，shell 进度 UI 会触发窗口失焦
                // → MainWindow OnWindowDeactivated 排队收起 → 进度条 100% 后窗口回缩
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT,
                fAnyOperationsAborted = false,
                hNameMappings = IntPtr.Zero,
                lpszProgressTitle = "",
            };

            int result = SHFileOperation(ref fileOp);
            Marshal.FreeHGlobal(buffer);

            // result 0 = 成功；非 0 = 失败（回退到直接删除）
            if (result != 0)
            {
                Console.WriteLine($"[RecycleBin] SHFileOperation 返回 {result}，回退到直接删除：{path}");
                return FallbackDelete(path);
            }
            return !fileOp.fAnyOperationsAborted;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[RecycleBin] 移到回收站失败：{ex.Message}，回退到直接删除");
            return FallbackDelete(path);
        }
    }

    /// <summary>直接删除（不进回收站），作为回退方案</summary>
    private static bool FallbackDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                return true;
            }
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
                return true;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[RecycleBin] 直接删除失败：{ex.Message}");
        }
        return false;
    }

    /// <summary>清空回收站（所有驱动器）</summary>
    /// <returns>成功清理的"项目"数（粗略估计）</returns>
    public static int EmptyRecycleBin()
    {
        int totalDeleted = 0;

        // 枚举所有固定驱动器并尝试清空其回收站
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady) continue;
                if (drive.DriveType != DriveType.Fixed) continue;

                var recyclerPath = Path.Combine(drive.RootDirectory.FullName, "$RECYCLE.BIN");
                if (!Directory.Exists(recyclerPath)) continue;

                foreach (var dir in Directory.GetDirectories(recyclerPath))
                {
                    try
                    {
                        Directory.Delete(dir, recursive: true);
                        totalDeleted++;
                    }
                    catch
                    {
                        // 某些回收站项目可能正在被系统使用，静默跳过
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[RecycleBin] 清空 {drive.Name} 回收站失败：{ex.Message}");
            }
        }

        Console.WriteLine($"[RecycleBin] 已清理 {totalDeleted} 个回收站目录");
        return totalDeleted;
    }

    /// <summary>获取回收站总大小（字节）- 估算值</summary>
    public static long GetRecycleBinSize()
    {
        long total = 0;
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady) continue;
                if (drive.DriveType != DriveType.Fixed) continue;

                var recyclerPath = Path.Combine(drive.RootDirectory.FullName, "$RECYCLE.BIN");
                if (!Directory.Exists(recyclerPath)) continue;

                foreach (var f in Directory.EnumerateFiles(recyclerPath, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
        }
        return total;
    }
}
