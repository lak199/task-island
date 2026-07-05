using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using TaskIslandInstaller.Services;

namespace TaskIslandInstaller;

/// <summary>安装进度页</summary>
public partial class InstallPage : InstallerPageBase
{
    public override string Title => "正在安装";
    public override string Subtitle => "请稍候，正在准备您的桌面效率工具";
    public override bool CanGoBack => false;
    public override bool CanGoNext => false;
    public override string NextButtonText => "安装中...";

    private readonly InstallService _service = new();
    private bool _started;

    /// <summary>P0-5 修复：标记当前是否处于"重试模式"
    /// · 安装失败后置为 true，按钮文字改为"重试"
    /// · 用户点击"重试"时由 MainWindow.OnNextClick 检测并调用 RetryInstall()
    /// · RetryInstall() 重置此标志并重新执行安装</summary>
    public bool IsRetryMode { get; private set; }

    public InstallPage()
    {
        InitializeComponent();
        // V52 P0 修复 2026-07-05：构造函数中不调 LoadAppIcon（避免 self-extract 阶段 native 崩溃）
        // · 图标加载移到 OnNavigatedTo 异步执行
        _service.ProgressChanged += OnProgressChanged;
        _service.StatusChanged += OnStatusChanged;
    }

    /// <summary>异步加载安装页应用图标（V52 P0：延迟到导航后）</summary>
    private void LoadAppIcon()
    {
        try
        {
            var image = this.FindControl<Image>("AppIconImage");
            if (image != null)
                image.Source = SvgHelper.LoadAppIcon(112);
        }
        catch (Exception ex)
        {
            // V52 P0：图标加载失败不影响主流程，仅记录
            Console.WriteLine($"[InstallPage] 图标加载失败：{ex.Message}");
        }
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override async void OnNavigatedTo()
    {
        base.OnNavigatedTo();
        if (_started) return;
        _started = true;

        // V52 P0：图标加载移到导航后异步执行（不再在构造函数中调）
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(LoadAppIcon);
        });

        var mainWindow = GetMainWindow();
        mainWindow?.SetInstalling(true);

        bool success = false;
        if (InstallContext != null)
        {
            success = await Task.Run(() => _service.InstallAsync(InstallContext));
        }

        mainWindow?.SetInstalling(false);

        if (success)
        {
            mainWindow?.GoNext();
        }
        else
        {
            this.FindControl<TextBlock>("StatusText")!.Text = InstallContext?.InstallMessage ?? "安装失败";
            this.FindControl<TextBlock>("StatusText")!.Foreground = Avalonia.Media.Brushes.OrangeRed;
            // P0-5 修复：进入重试模式，等待用户点击"重试"按钮
            // MainWindow.OnNextClick 检测到 IsRetryMode 后会调用 RetryInstall()
            IsRetryMode = true;
            CanGoNext = true;
            NextButtonText = "重试";
            // 通知主窗口刷新按钮
            mainWindow?.UpdateButtons();
        }
    }

    /// <summary>P0-5 修复：重新执行安装流程
    /// · 由 MainWindow.OnNextClick 在检测到 IsRetryMode 时调用
    /// · 重置 _started / IsRetryMode / 按钮状态，然后重新触发 OnNavigatedTo</summary>
    public void RetryInstall()
    {
        // 重置状态，允许 OnNavigatedTo 重新执行
        IsRetryMode = false;
        _started = false;
        CanGoNext = false;
        NextButtonText = "安装中...";

        var mainWindow = GetMainWindow();
        mainWindow?.SetInstalling(true);
        mainWindow?.UpdateButtons();

        // 重置进度条和状态文字
        this.FindControl<ProgressBar>("InstallProgress")!.Value = 0;
        this.FindControl<TextBlock>("PercentText")!.Text = "0%";
        this.FindControl<TextBlock>("StatusText")!.Foreground = Avalonia.Media.Brushes.White;

        // 重新触发安装流程
        OnNavigatedTo();
    }

    private void OnProgressChanged(int progress)
    {
        Dispatcher.UIThread.Post(() =>
        {
            this.FindControl<ProgressBar>("InstallProgress")!.Value = progress;
            this.FindControl<TextBlock>("PercentText")!.Text = $"{progress}%";
        });
    }

    private void OnStatusChanged(string status)
    {
        Dispatcher.UIThread.Post(() =>
        {
            this.FindControl<TextBlock>("StatusText")!.Text = status;
            AppendLog(status);
        });
    }

    /// <summary>追加安装日志并限制行数</summary>
    private void AppendLog(string message)
    {
        var logText = this.FindControl<TextBlock>("LogText");
        if (logText == null) return;

        var timestamp = DateTime.Now.ToString("HH:mm:ss");
        var line = $"[{timestamp}] {message}";
        var current = logText.Text ?? string.Empty;
        var lines = current.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var newLines = new System.Collections.Generic.List<string>(lines);
        newLines.Add(line);
        if (newLines.Count > 50) newLines.RemoveAt(0);
        logText.Text = string.Join("\n", newLines);
    }

    private MainWindow? GetMainWindow()
    {
        var visualRoot = VisualRoot;
        return visualRoot as MainWindow;
    }
}
