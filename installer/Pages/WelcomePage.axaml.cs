using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace TaskIslandInstaller;

/// <summary>欢迎页</summary>
public partial class WelcomePage : InstallerPageBase
{
    public override string Title => "欢迎使用";
    public override string Subtitle => "开始安装 Task Island";
    public override bool CanGoBack => false;

    public WelcomePage()
    {
        InitializeComponent();
        // V52 P0：移除构造函数中的同步 LoadAppIcon()，改为 OnNavigatedTo 中异步加载
    }

    public override void OnNavigatedTo()
    {
        base.OnNavigatedTo();
        SyncInstallMode();
        // V52 P0：异步加载欢迎页图标（128px），避免阻塞导航
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    try
                    {
                        var image = this.FindControl<Avalonia.Controls.Image>("AppIconImage");
                        if (image != null) image.Source = SvgHelper.LoadAppIcon(128);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[WelcomePage] 图标加载失败：{ex.Message}");
                    }
                });
            }
            catch { }
        });
    }

    /// <summary>保留方法（V52 P0：构造函数已不再调用此方法，保留避免破坏引用）</summary>
    private void LoadAppIcon()
    {
        var image = this.FindControl<Avalonia.Controls.Image>("AppIconImage");
        if (image != null)
            image.Source = SvgHelper.LoadAppIcon(128);
    }

    /// <summary>同步代理设置到上下文（V53 P0：移除离线/在线 radio，默认强制在线安装）</summary>
    private void SyncInstallMode()
    {
        if (InstallContext == null) return;

        // V53 P0：安装器只支持在线安装，强制设置标志位
        InstallContext.ForceOnlineInstall = true;

        // V1.0.0：恢复代理设置（从 InstallContext 或命令行预填）
        var proxyCb = this.FindControl<CheckBox>("ProxyCheckBox");
        var proxyTb = this.FindControl<TextBox>("ProxyTextBox");
        if (proxyCb != null && proxyTb != null)
        {
            bool hasProxy = !string.IsNullOrWhiteSpace(InstallContext.DownloadProxy);
            proxyCb.IsChecked = hasProxy;
            proxyTb.IsEnabled = hasProxy;
            if (hasProxy) proxyTb.Text = InstallContext.DownloadProxy;
        }
    }

    /// <summary>V1.0.0：代理 CheckBox 状态变化 — 启用/禁用输入框并同步到上下文</summary>
    private void OnProxyChanged(object? sender, RoutedEventArgs e)
    {
        var proxyCb = this.FindControl<CheckBox>("ProxyCheckBox");
        var proxyTb = this.FindControl<TextBox>("ProxyTextBox");
        if (proxyCb == null || proxyTb == null) return;

        bool useProxy = proxyCb.IsChecked == true;
        proxyTb.IsEnabled = useProxy;

        // 取消勾选时清空代理
        if (!useProxy && InstallContext != null)
        {
            InstallContext.DownloadProxy = null;
            proxyTb.Text = "";
        }
    }

    /// <summary>V1.0.0：代理地址输入 — 实时同步到上下文</summary>
    private void OnProxyTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (InstallContext == null) return;
        var proxyTb = this.FindControl<TextBox>("ProxyTextBox");
        if (proxyTb == null) return;
        InstallContext.DownloadProxy = string.IsNullOrWhiteSpace(proxyTb.Text) ? null : proxyTb.Text.Trim();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
