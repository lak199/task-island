using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform;
using TaskIslandInstaller.Models;

namespace TaskIslandInstaller;

/// <summary>
/// Task Island 安装向导主窗口（V41 深色玻璃态 + iOS 风格步骤指示器）
/// · 管理 7 个页面（欢迎/运行环境/协议/设置/路径/安装/完成）的导航
/// · 控制步骤指示器、按钮状态、页面动画
/// · 启动时绑定 InstallerGlassController，确保透明度滑块能实时影响整个安装器
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>页面实例列表</summary>
    private readonly List<InstallerPageBase> _pages = new();

    /// <summary>当前页面索引</summary>
    private int _currentIndex;

    /// <summary>是否正在安装中（防止导航）</summary>
    private bool _isInstalling;

    /// <summary>共享安装上下文</summary>
    public InstallContext InstallContext { get; } = new();

    /// <summary>V53 修复：步骤指示器 ItemsSource（用 ObservableCollection 确保 Clear+Add 触发 UI 更新）</summary>
    private System.Collections.ObjectModel.ObservableCollection<StepItem>? _stepItems;

    public MainWindow()
    {
        // V52 P0 修复 2026-07-05：构造函数中不调任何 native 操作（包括图标加载）
        // · 原版 InitializePages() → new InstallPage() → InstallPage 构造函数同步调用
        //   SvgHelper.LoadAppIcon(112) → Svg.Skia + SkiaSharp native 调用
        // · self-extract 阶段 libSkiaSharp.dll 加载时 ACCESS_VIOLATION 进程崩溃
        // · 修复：构造函数只做最小化的 InitializeComponent 和 InitializePages
        //   所有图标加载移到 OnOpenedOnce（窗口显示之后再调，self-extract 已完成）
        try
        {
            InitializeComponent();
        }
        catch (Exception ex)
        {
            // V52 P0：InitializeComponent 异常也守护（防止 XAML 资源解析崩溃）
            LogStep($"[MainWindow] InitializeComponent 异常: {ex.GetType().Name}: {ex.Message}");
            throw;
        }

        try
        {
            InitializePages();
        }
        catch (Exception ex)
        {
            LogStep($"[MainWindow] InitializePages 异常: {ex.GetType().Name}: {ex.Message}");
            throw;
        }

        Opened += OnOpenedOnce;
        NavigateTo(0, false);
    }

    /// <summary>V52 P0：写日志到 StartTrace（与 Program.LogStep 配合）</summary>
    private static void LogStep(string message)
    {
        try { Program.LogStep(message); } catch { }
    }

    private void OnOpenedOnce(object? sender, EventArgs e)
    {
        // V52 P0 误报修复：窗口显示后再加载图标（避免构造函数阶段 SkiaSharp 崩溃）
        // · 异步加载窗口图标 + 标题栏图标 + 品牌区图标
        // · SvgHelper 内部已缓存，多次调用只解析一次 SVG
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    try
                    {
                        // 窗口图标（48px - 最小尺寸）
                        var windowIcon = SvgHelper.LoadAppIcon(48);
                        if (windowIcon != null) this.Icon = new WindowIcon(windowIcon);

                        // 标题栏图标
                        var titleIcon = this.FindControl<Avalonia.Controls.Image>("TitleBarIcon");
                        if (titleIcon != null) titleIcon.Source = SvgHelper.LoadAppIcon(48);

                        // 品牌区图标（160px - 大尺寸）
                        var image = this.FindControl<Avalonia.Controls.Image>("AppIconImage");
                        if (image != null) image.Source = SvgHelper.LoadAppIcon(160);

                        Console.WriteLine("[Installer] 图标已异步加载");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[Installer] 图标加载失败：{ex.Message}");
                    }
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Installer] 异步加载图标任务失败：{ex.Message}");
            }
        });

        // 窗口打开后绑定亚克力材质到全局控制器
        var win = this.FindControl<ExperimentalAcrylicBorder>("WindowAcrylic");
        var sidebar = this.FindControl<ExperimentalAcrylicBorder>("SidebarAcrylic");
        Console.WriteLine($"[Installer] OnOpenedOnce: WindowAcrylic={win != null}, SidebarAcrylic={sidebar != null}");
        if (win?.Material != null && sidebar?.Material != null)
        {
            InstallerGlassController.Bind(win.Material, sidebar.Material);
            InstallerGlassController.Apply(InstallContext.InitialSettings.AcrylicOpacity);
            Console.WriteLine("[Installer] 玻璃态控制器绑定成功");
        }
        else
        {
            Console.WriteLine($"[Installer] 玻璃态绑定失败: win.Material={win?.Material}, sidebar.Material={sidebar?.Material}");
        }

        // V52 P0 修复：Win11 22H2+ 设置原生窗口圆角
        // · Win10 / Win11 21H2 等不支持 DWMWA_WINDOW_CORNER_PREFERENCE 的版本跳过
        // · SetWindowRoundedCorners 内部已经做了 Build 检测，这里直接调即可
        try
        {
            var hwnd = NativeMethods.GetWindowHandle(this);
            NativeMethods.SetWindowRoundedCorners(hwnd);
            int build = NativeMethods.GetRealWindowsBuild();
            Console.WriteLine($"[Installer] Windows Build: {build}, RoundCornersApplied: {build >= 22621}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Installer] DWM 圆角设置异常（不影响功能）：{ex.Message}");
        }
    }

    /// <summary>加载应用图标（窗口标题栏 + 任务栏 + 左侧品牌区）</summary>
    private void LoadAppIcon()
    {
        var bitmap = SvgHelper.LoadAppIcon(256);
        if (bitmap != null)
        {
            this.Icon = new WindowIcon(bitmap);
        }

        var titleIcon = this.FindControl<Avalonia.Controls.Image>("TitleBarIcon");
        if (titleIcon != null) titleIcon.Source = SvgHelper.LoadAppIcon(48);

        var image = this.FindControl<Avalonia.Controls.Image>("AppIconImage");
        if (image != null)
            image.Source = SvgHelper.LoadAppIcon(160);
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>初始化 7 个向导页</summary>
    private void InitializePages()
    {
        _pages.Add(new WelcomePage());
        _pages.Add(new RuntimePage() { InstallContext = InstallContext });
        _pages.Add(new LicensePage() { InstallContext = InstallContext });
        _pages.Add(new SettingsPage() { InstallContext = InstallContext });
        _pages.Add(new PathPage() { InstallContext = InstallContext });
        _pages.Add(new InstallPage() { InstallContext = InstallContext });
        _pages.Add(new FinishPage() { InstallContext = InstallContext });
    }

    /// <summary>导航到指定页面</summary>
    private async void NavigateTo(int index, bool animate = true)
    {
        if (index < 0 || index >= _pages.Count) return;

        var host = this.FindControl<ContentControl>("PageHost");
        var oldPage = host!.Content as InstallerPageBase;
        var newPage = _pages[index];

        // 旧页面离开动画
        if (animate && oldPage != null)
        {
            await oldPage.PlayLeaveAnimation(index > _currentIndex);
        }

        bool movingForward = index > _currentIndex;

        host.Content = newPage;
        _currentIndex = index;

        this.FindControl<TextBlock>("PageTitle")!.Text = newPage.Title;
        this.FindControl<TextBlock>("PageSubtitle")!.Text = newPage.Subtitle;

        if (animate)
        {
            newPage.PlayEnterAnimation(movingForward);
        }
        newPage.OnNavigatedTo();

        UpdateStepIndicator();
        UpdateButtons();
    }

    /// <summary>更新步骤指示器（V41 iOS 数字徽章）</summary>
    private void UpdateStepIndicator()
    {
        var indicator = this.FindControl<ItemsControl>("StepIndicator");
        if (indicator == null) return;

        // V53 修复：使用 ObservableCollection（INotifyCollectionChanged）确保 Clear+Add 触发 UI 更新
        // 原 List<StepItem> 不会通知 ItemsControl，导致步骤指示器一直停在第 1 步
        if (_stepItems == null)
        {
            _stepItems = new System.Collections.ObjectModel.ObservableCollection<StepItem>();
            indicator.ItemsSource = _stepItems;
        }
        _stepItems.Clear();

        var accent = this.FindResource("AccentBrush") as IBrush ?? Brushes.Cyan;
        var accentFg = new SolidColorBrush(Color.FromRgb(0, 0, 0));
        var pending = this.FindResource("HoverBrush") as IBrush ?? new SolidColorBrush(Color.Parse("#2C2C2E"));
        var pendingFg = this.FindResource("SecondaryForegroundBrush") as IBrush ?? Brushes.Gray;
        var lineBrush = this.FindResource("HoverBrush") as IBrush ?? new SolidColorBrush(Color.Parse("#2C2C2E"));

        for (int i = 0; i < 7; i++)
        {
            var item = new StepItem
            {
                Number = i + 1,
                ShowLine = i < 6
            };
            if (i < _currentIndex)
            {
                // 已完成
                item.IsCompleted = true;
                item.IsCurrent = false;
                item.BadgeBackground = accent;
                item.BadgeForeground = accentFg;
                item.LineBrush = accent;
            }
            else if (i == _currentIndex)
            {
                // 当前
                item.IsCompleted = false;
                item.IsCurrent = true;
                item.BadgeBackground = accent;
                item.BadgeForeground = accentFg;
                item.LineBrush = lineBrush;
            }
            else
            {
                // 未开始
                item.IsCompleted = false;
                item.IsCurrent = false;
                item.BadgeBackground = pending;
                item.BadgeForeground = pendingFg;
                item.LineBrush = lineBrush;
            }
            _stepItems.Add(item);
        }
    }

    /// <summary>更新底部按钮状态（公开给页面调用）</summary>
    public void UpdateButtons()
    {
        var page = _pages[_currentIndex];
        var backBtn = this.FindControl<Button>("BackButton");
        var nextBtn = this.FindControl<Button>("NextButton");
        var cancelBtn = this.FindControl<Button>("CancelButton");

        backBtn!.IsVisible = _currentIndex > 0;
        backBtn.IsEnabled = page.CanGoBack && !_isInstalling;

        nextBtn!.Content = page.NextButtonText;
        nextBtn.IsEnabled = page.CanGoNext && !_isInstalling;

        cancelBtn!.Content = _currentIndex == 0 ? "取消" : "取消";
    }

    /// <summary>下一步</summary>
    private void OnNextClick(object? sender, RoutedEventArgs e)
    {
        var page = _pages[_currentIndex];
        if (!page.ValidateBeforeNext()) return;

        // P0-5 修复：InstallPage 处于重试模式时，"重试"按钮不导航到下一页，
        // 而是调用 RetryInstall() 重新执行安装流程
        if (page is InstallPage installPage && installPage.IsRetryMode)
        {
            installPage.RetryInstall();
            return;
        }

        if (_currentIndex < _pages.Count - 1)
        {
            NavigateTo(_currentIndex + 1);
        }
        else
        {
            // P0-4 修复：最后一页（完成页）点击"完成"后关闭安装向导窗口
            // 原代码此处为空，导致点完成按钮什么都不做，窗口不消失
            Close();
        }
    }

    /// <summary>上一步</summary>
    private void OnBackClick(object? sender, RoutedEventArgs e)
    {
        if (_currentIndex > 0)
        {
            NavigateTo(_currentIndex - 1);
        }
    }

    /// <summary>取消/关闭</summary>
    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    /// <summary>P2-19 修复：标题栏双击切换最大化/还原（仿 Windows 原生行为）</summary>
    private void OnTitleBarDoubleClick(object? sender, RoutedEventArgs e)
    {
        if (CanResize)
        {
            WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        }
    }

    /// <summary>关闭窗口（标题栏按钮）</summary>
    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    /// <summary>最小化窗口（标题栏按钮）</summary>
    private void OnMinimizeClick(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    /// <summary>允许页面调用主窗口进入下一页（如安装完成）</summary>
    public void GoNext()
    {
        if (_currentIndex < _pages.Count - 1)
        {
            NavigateTo(_currentIndex + 1);
        }
    }

    /// <summary>设置安装中状态</summary>
    public void SetInstalling(bool installing)
    {
        _isInstalling = installing;
        UpdateButtons();
    }

    /// <summary>标题栏拖动支持</summary>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    /// <summary>键盘快捷键支持</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            if (e.Key == Key.Right)
            {
                OnNextClick(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.Left)
            {
                OnBackClick(this, new RoutedEventArgs());
                e.Handled = true;
            }
        }
    }
}

/// <summary>
/// 安装上下文：在页面之间共享数据
/// </summary>
public class InstallContext
{
    public string InstallPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs", "TaskIsland");

    public bool LicenseAccepted { get; set; }
    public bool CreateDesktopShortcut { get; set; } = true;
    public bool CreateStartMenuShortcut { get; set; } = true;
    public bool InstallSucceeded { get; set; }
    public string InstallMessage { get; set; } = string.Empty;
    public AppSettings InitialSettings { get; set; } = new();
    public bool LaunchAfterInstall { get; set; } = true;

    /// <summary>是否强制使用在线下载安装（否则优先使用内嵌/本地安装包）</summary>
    public bool ForceOnlineInstall { get; set; }

    /// <summary>下载代理地址，为空则使用系统代理 / 环境变量</summary>
    public string? DownloadProxy { get; set; }
}

/// <summary>
/// 步骤指示器数据模型（V41 iOS 风格数字徽章）
/// </summary>
public class StepItem
{
    public int Number { get; set; }
    public bool IsCompleted { get; set; }
    public bool IsCurrent { get; set; }
    public IBrush? BadgeBackground { get; set; }
    public IBrush? BadgeForeground { get; set; }
    public IBrush? LineBrush { get; set; }
    public bool ShowLine { get; set; }
}
