using System;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace TaskIslandInstaller;

/// <summary>安装路径页</summary>
public partial class PathPage : InstallerPageBase
{
    public override string Title => "安装路径";
    public override string Subtitle => "选择 Task Island 的安装位置";
    public override string NextButtonText => "安装";

    /// <summary>安装所需预留空间（解压后约 200 MB）</summary>
    private const long RequiredBytes = 200L * 1024 * 1024;

    public PathPage()
    {
        InitializeComponent();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnNavigatedTo()
    {
        base.OnNavigatedTo();
        if (InstallContext != null)
        {
            this.FindControl<TextBox>("PathTextBox")!.Text = InstallContext.InstallPath;
            this.FindControl<CheckBox>("DesktopCheckBox")!.IsChecked = InstallContext.CreateDesktopShortcut;
            this.FindControl<CheckBox>("StartMenuCheckBox")!.IsChecked = InstallContext.CreateStartMenuShortcut;
            RefreshDiskInfo(InstallContext.InstallPath);
        }
    }

    public override bool ValidateBeforeNext()
    {
        var path = this.FindControl<TextBox>("PathTextBox")?.Text?.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            ShowWarning("安装路径不能为空");
            return false;
        }
        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            ShowWarning("安装路径包含非法字符");
            return false;
        }
        try
        {
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                ShowWarning("目标磁盘不存在或无法访问");
                return false;
            }
        }
        catch
        {
            ShowWarning("路径格式不正确");
            return false;
        }

        // 校验磁盘剩余空间
        try
        {
            var root = Path.GetPathRoot(path);
            if (!string.IsNullOrEmpty(root))
            {
                var drive = new DriveInfo(root);
                if (drive.IsReady && drive.AvailableFreeSpace < RequiredBytes)
                {
                    ShowWarning($"目标磁盘空间不足，至少需要 {FormatBytes(RequiredBytes)} 可用空间。");
                    return false;
                }
            }
        }
        catch (Exception ex)
        {
            ShowWarning($"无法检查磁盘空间：{ex.Message}");
            return false;
        }

        if (InstallContext != null)
        {
            InstallContext.InstallPath = path;
        }
        return true;
    }

    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var options = new FolderPickerOpenOptions
        {
            Title = "选择 Task Island 安装位置",
            AllowMultiple = false
        };
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(options);
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is string path)
        {
            var installPath = Path.Combine(path, "TaskIsland");
            this.FindControl<TextBox>("PathTextBox")!.Text = installPath;
            if (InstallContext != null)
                InstallContext.InstallPath = installPath;
        }
    }

    private void OnPathTextChanged(object? sender, TextChangedEventArgs e)
    {
        var warning = this.FindControl<Border>("WarningBorder");
        if (warning != null) warning.IsVisible = false;

        var path = this.FindControl<TextBox>("PathTextBox")?.Text;
        if (!string.IsNullOrWhiteSpace(path))
            RefreshDiskInfo(path);
    }

    private void OnShortcutChanged(object? sender, RoutedEventArgs e)
    {
        if (InstallContext == null) return;
        InstallContext.CreateDesktopShortcut = this.FindControl<CheckBox>("DesktopCheckBox")?.IsChecked ?? true;
        InstallContext.CreateStartMenuShortcut = this.FindControl<CheckBox>("StartMenuCheckBox")?.IsChecked ?? true;
    }

    private void ShowWarning(string message)
    {
        var warningText = this.FindControl<TextBlock>("WarningText");
        var warningBorder = this.FindControl<Border>("WarningBorder");
        if (warningText != null) warningText.Text = message;
        if (warningBorder != null) warningBorder.IsVisible = true;
    }

    /// <summary>刷新目标磁盘可用空间显示</summary>
    private void RefreshDiskInfo(string path)
    {
        var availableText = this.FindControl<TextBlock>("AvailableSpaceText");
        if (availableText == null) return;

        try
        {
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root))
            {
                availableText.Text = "可用空间：未知";
                availableText.Foreground = this.FindResource("CaptionBrush") as IBrush;
                return;
            }

            var drive = new DriveInfo(root);
            if (!drive.IsReady)
            {
                availableText.Text = "可用空间：无法访问";
                availableText.Foreground = this.FindResource("WarningBrush") as IBrush;
                return;
            }

            var free = drive.AvailableFreeSpace;
            availableText.Text = $"可用空间：{FormatBytes(free)}";
            availableText.Foreground = free < RequiredBytes
                ? this.FindResource("WarningBrush") as IBrush
                : this.FindResource("SuccessBrush") as IBrush;
        }
        catch
        {
            availableText.Text = "可用空间：计算失败";
            availableText.Foreground = this.FindResource("CaptionBrush") as IBrush;
        }
    }

    private static string FormatBytes(long bytes)
    {
        const long KB = 1024;
        const long MB = KB * 1024;
        const long GB = MB * 1024;
        if (bytes >= GB) return $"{bytes / (double)GB:F2} GB";
        if (bytes >= MB) return $"{bytes / (double)MB:F1} MB";
        if (bytes >= KB) return $"{bytes / (double)KB:F0} KB";
        return $"{bytes} B";
    }
}
