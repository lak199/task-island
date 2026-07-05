using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using TaskIslandInstaller.Services;

namespace TaskIslandInstaller;

/// <summary>
/// 运行环境检测页：检测 .NET 10 Desktop Runtime 并自动安装
/// </summary>
public partial class RuntimePage : InstallerPageBase
{
    public override string Title => "运行环境";
    public override string Subtitle => "检测并安装 Task Island 所需的 .NET 10 运行环境";
    public override bool CanGoBack => false;
    public override bool CanGoNext { get; set; } = false;
    public override string NextButtonText { get; set; } = "下一步";

    private readonly RuntimeService _runtimeService = new();
    private CancellationTokenSource? _cts;
    private bool _started;
    private bool _needsRestart;

    public RuntimePage()
    {
        InitializeComponent();
        _runtimeService.ProgressChanged += OnProgressChanged;
        _runtimeService.StatusChanged += OnStatusChanged;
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

        UpdateIcon("loader");
        SetStatus("正在检测 .NET 10 Desktop Runtime...");

        // 给 UI 一点时间渲染
        await Task.Delay(300);

        var mainWindow = GetMainWindow();
        mainWindow?.SetInstalling(true);

        _cts = new CancellationTokenSource();
        int exitCode;
        try
        {
            var progress = new Progress<int>(value => OnProgressChanged(value));
            exitCode = await _runtimeService.EnsureRuntimeInstalledAsync(progress, _cts.Token);
        }
        catch (OperationCanceledException)
        {
            SetStatus("运行环境安装已取消");
            ShowRetry("重新检测");
            mainWindow?.SetInstalling(false);
            return;
        }
        catch (Exception ex)
        {
            SetStatus($"运行环境安装失败：{ex.Message}");
            ShowRetry("重试");
            mainWindow?.SetInstalling(false);
            return;
        }

        mainWindow?.SetInstalling(false);

        switch (exitCode)
        {
            case 0:
                UpdateIcon("check");
                SetStatus("运行环境已就绪");
                SetProgress(100);
                SetProgressDetail(".NET 10 Desktop Runtime 已安装");
                CanGoNext = true;
                NextButtonText = "下一步";
                mainWindow?.UpdateButtons();
                // 自动进入下一步
                await Task.Delay(600);
                mainWindow?.GoNext();
                break;

            case 1638:
                UpdateIcon("check");
                SetStatus("运行环境已就绪");
                SetProgress(100);
                SetProgressDetail("已检测到更高版本的 .NET 10 Desktop Runtime");
                CanGoNext = true;
                NextButtonText = "下一步";
                mainWindow?.UpdateButtons();
                await Task.Delay(600);
                mainWindow?.GoNext();
                break;

            case 3010:
                UpdateIcon("warning");
                SetStatus("运行环境安装成功，但需要重启计算机");
                _needsRestart = true;
                SetProgress(100);
                SetProgressDetail("请重启后再次运行安装向导");
                ShowRetry("重启后重新检测");
                break;

            default:
                UpdateIcon("warning");
                SetStatus($"运行环境安装失败（退出码：{exitCode}）");
                SetProgressDetail("请检查网络连接或手动安装 .NET 10 Desktop Runtime");
                ShowRetry("重试");
                break;
        }
    }

    private void OnActionClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_needsRestart)
        {
            // 提示用户重启
            NativeMessageBox.Show("请重启计算机后再次运行 Task Island 安装向导。", "需要重启", 0x40);
            return;
        }

        // P1-19 修复：取消旧任务的 CancellationToken，避免新旧检测并发执行
        try { _cts?.Cancel(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _cts = null;

        // 重置状态并重新检测
        _started = false;
        HideActionButton();
        SetProgress(0);
        OnNavigatedTo();
    }

    private void OnProgressChanged(int progress)
    {
        Dispatcher.UIThread.Post(() =>
        {
            SetProgress(progress);
            if (progress > 0 && progress < 100)
            {
                SetProgressDetail(progress < 50 ? "正在下载安装包..." : "正在安装运行环境...");
            }
        });
    }

    private void OnStatusChanged(string status)
    {
        Dispatcher.UIThread.Post(() => SetStatus(status));
    }

    private void UpdateIcon(string iconKey)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var path = this.FindControl<Path>("StatusIcon");
            var border = this.FindControl<Border>("StatusIconBorder");
            if (path == null || border == null) return;

            var accentBrush = this.FindResource("AccentBrush") as SolidColorBrush ?? new SolidColorBrush(Colors.Cyan);
            var warningBrush = this.FindResource("WarningBrush") as SolidColorBrush ?? new SolidColorBrush(Colors.Orange);
            var successBrush = this.FindResource("SuccessBrush") as SolidColorBrush ?? new SolidColorBrush(Colors.Green);

            switch (iconKey)
            {
                case "loader":
                    path.Data = this.FindResource("IconLoader") as Geometry;
                    path.Fill = accentBrush;
                    border.Background = this.FindResource("CardDarkerBrush") as Brush;
                    break;
                case "check":
                    path.Data = this.FindResource("IconCheck") as Geometry;
                    path.Fill = successBrush;
                    border.Background = new SolidColorBrush(Color.FromArgb(40, 48, 217, 53));
                    break;
                case "warning":
                    path.Data = this.FindResource("IconWarning") as Geometry;
                    path.Fill = warningBrush;
                    border.Background = new SolidColorBrush(Color.FromArgb(40, 255, 159, 10));
                    break;
            }
        });
    }

    private void SetStatus(string text)
    {
        var textBlock = this.FindControl<TextBlock>("StatusText");
        if (textBlock != null) textBlock.Text = text;
    }

    private void SetProgress(int value)
    {
        var progressBar = this.FindControl<ProgressBar>("RuntimeProgress");
        var percentText = this.FindControl<TextBlock>("PercentText");
        if (progressBar != null) progressBar.Value = value;
        if (percentText != null) percentText.Text = $"{value}%";
    }

    private void SetProgressDetail(string text)
    {
        var textBlock = this.FindControl<TextBlock>("ProgressDetailText");
        if (textBlock != null) textBlock.Text = text;
    }

    private void ShowRetry(string buttonText)
    {
        var button = this.FindControl<Button>("ActionButton");
        if (button != null)
        {
            button.Content = buttonText;
            button.IsVisible = true;
        }
    }

    private void HideActionButton()
    {
        var button = this.FindControl<Button>("ActionButton");
        if (button != null) button.IsVisible = false;
    }

    private MainWindow? GetMainWindow()
    {
        var visualRoot = VisualRoot;
        return visualRoot as MainWindow;
    }
}
