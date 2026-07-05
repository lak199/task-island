using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility;

namespace TaskIsland;

/// <summary>
/// 主窗口 - Nova 灵动岛模式（V5 纯黑 iOS 侧边栏版）
/// · 紧凑态（120×40）：纯黑胶囊，显示时间，点击展开
/// · 输入态（420×40）：Ctrl+K 触发，AI 快捷输入
/// · 加载态（300×300）：旋转青色圆圈（思考中...）
/// · 结果态（自适应，最大500×400）：AI 回复内容
/// · 通话态（160×40）：音浪条跳动（语音输入时）
/// · 侧边栏态（560×420）：180px iOS 风格侧边栏 + 纯黑内容区域
/// · 展开/收起使用 SpringEasing 300ms 动画
/// · 页面切换使用淡入淡出 + 上滑
/// · 支持点击空白区域/外部收起侧边栏
/// </summary>
public partial class MainWindow : Window
{
    // ═══ 尺寸常量 ═══

    // V52.5：Ctrl+K 命令（Window.KeyBinding 使用）
    // · 替代之前 ClipboardTranslationService 的 RegisterHotKey 全局注册
    // · 仅在 TaskIsland 窗口有焦点时响应，避免和鼠标中键/驱动误触
    public System.Windows.Input.ICommand CtrlKCommand { get; }

    // ═══ 尺寸常量 ═══
    private const double CollapsedWidth = 120;
    private const double CollapsedHeight = 40;
    private const double CollapsedMusicWidth = 360; // V5.4：音乐播放时紧凑态加宽（容纳完整歌词行）
    private const double InputWidth = 420;
    private const double InputHeight = 40;
    private const double LoadingWidth = 300;
    private const double LoadingHeight = 300;
    private const double ResultMaxWidth = 500;
    private const double ResultMaxHeight = 400;
    private const double VoiceActiveWidth = 160;
    private const double VoiceActiveHeight = 40;
    private const double ExpandedWidth = 640;  // V50：加宽到 640，让右侧内容区有 440px 空间
    private const double ExpandedHeight = 440;
    // V37：iOS 27 风格 Nova 对话态
    private const double ConversationWidth = 460;
    private const double ConversationHeight = 480;

    private readonly MainViewModel _vm;
    private SubIslandWindow? _subIsland;
    private Action? _onSubIslandItemsChanged;

    // V36：下载进度条视图（紧凑态嵌入）
    private readonly DownloadProgressBarView _downloadBar = new();

    // ═══ Nova 状态枚举 ═══
    /// <summary>Nova 灵动岛状态</summary>
    private enum NovaState
    {
        Compact,       // 紧凑胶囊态
        Input,         // 输入框态
        Loading,       // 加载中（兼容旧代码保留）
        Result,        // 显示结果（兼容旧代码保留）
        VoiceActive,   // 语音输入中
        Wheel,         // 色轮态（替代侧边栏）
        Conversation   // V37：iOS 27 风格多轮对话态
    }

    private NovaState _currentState = NovaState.Compact;

    /// <summary>V33 动画取消令牌：用于支持 iOS 灵动岛级别的"动画可打断"行为</summary>
    /// · 旧问题：_isAnimating 标志让新状态切换在动画期间被 return 掉，必须等动画结束才能切换
    /// · 新行为：每次 SwitchToState 都取消上一次的 CancellationToken，新动画从"当前帧"反向继续
    /// · 这就是 iOS Dynamic Island 的真实手感 —— 点开/收起可以随时反向，不用等
    private CancellationTokenSource? _animCts;

    // 加载旋转动画定时器
    private DispatcherTimer? _loadingTimer;
    // 旋转角度
    private double _loadingAngle;

    // 加载态安全超时定时器：超过 15 秒仍无响应则强制显示超时提示
    private DispatcherTimer? _loadingTimeoutTimer;

    // V43：光带流动定时器（动 StrokeDashOffset 实现青色光线向上流动）
    private DispatcherTimer? _beamFlowTimer;
    private double _beamDashOffset;

    // 当前选中页面
    private string _currentPage = "home";

    // V52.4：防重入标志位（PageSelected ↔ ExpandTo 死循环）
    private bool _isExpanding;

    // V53：Ctrl+K 防重入标志位（解决重复注册导致的事件触发两次问题）
    private bool _isCtrlKProcessing;

    // 页面标题映射（V47：13 个功能全部平铺到蜂窝，标题全覆盖）
    private static readonly Dictionary<string, string> PageTitles = new()
    {
        ["home"] = "首页",
        ["calculator"] = "计算器",
        ["translator"] = "翻译",
        ["monitor"] = "系统监控",
        ["fence"] = "桌面分区",
        ["subisland"] = "附属岛",
        ["adblocker"] = "广告拦截",
        ["diskcleanup"] = "磁盘清理",
        ["portscan"] = "端口扫描",
        ["security"] = "安全中心",
        ["calendar"] = "日历日程",
        ["widgets"] = "小组件",
        ["settings"] = "设置",
    };

    /// <summary>
    /// 色轮一级入口集合（V41）
    /// · 这些页面直接从色轮图标进入，属于顶层功能，不需要左上角返回按钮
    /// · 只有从工具箱、首页卡片等进入的二级页面才显示返回按钮
    /// </summary>
    private static readonly HashSet<string> WheelTopLevelPages = new(StringComparer.OrdinalIgnoreCase)
    {
        "home",      // 首页
        "tools",     // 工具箱
        "security",  // 安全中心（由扩展方法动态注入色轮）
        "settings",  // 设置
    };

    // 展开/收起动画参数：V30 改为 CubicEaseOut（消除 SpringEasing 前段爆炸式位移）
    // · SpringEasing stiffness=350 时 t=0.1 已完成 60% 位移 → OS 来不及响应
    // · CubicEaseOut 前期快、后期慢的曲线更符合 iOS 灵动岛质感
    // · V32 强化：展开和收起使用不同时长（展开 400ms，收起 450ms + 软着陆末段）
    //   · 收起 450ms 的原因：DWM 在窗口接近最终尺寸时模糊重算压力最大（像素精度要求高）
    //   · 稍长的末段让模糊重算有充足时间"软着陆"，消除 120×40 终态附近的微抖
    private const double ExpandCollapseDurationMs = AnimationHelper.ExpandDurationMs;
    private const double CollapseDurationMs = AnimationHelper.CollapseDurationMs;  // 450ms
    private static readonly Easing ExpandCollapseEasing = new CubicEaseOut();
    /// <summary>V41 收起专用缓动：QuarticEaseOut 末段更柔和，配合 60fps 消除卡顿感</summary>
    private static readonly Easing CollapseEasing = new QuarticEaseOut();

    public MainWindow()
    {
        InitializeComponent();

        _vm = MainViewModel.Instance;
        _vm.PageRequested += OnPageRequested;
        DataContext = _vm;

        // V52.5：初始化 Ctrl+K 命令（Window.KeyBinding 调用）
        // · 替代 ClipboardTranslationService 的 RegisterHotKey 全局注册
        // · 避免了 Ctrl+K 被鼠标中键 / 第三方驱动误触
        CtrlKCommand = new RelayCommand(_ => OnGlobalCtrlK());

        // V37：订阅 NovaConversationView 事件（AI 功能已移除：控件已删除，订阅骨架保留）

// 初始化加载态超时保护
        _loadingTimeoutTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(15)
        };
        _loadingTimeoutTimer.Tick += (_, _) =>
        {
            if (_currentState == NovaState.Loading)
            {
                ResultText.Text = "⚠️ AI 响应超时（15 秒未收到回复），请检查网络或 API Key。";
                SwitchToState(NovaState.Result);
            }
        };

        // 初始化 Toast 通知服务
        ToastService.Instance.Initialize(this);

        // 初始尺寸：紧凑态（启动默认胶囊态）
        Width = CollapsedWidth;
        Height = CollapsedHeight;

        // 构造函数中尝试定位到屏幕顶部居中
        // 注意：Screens.Primary 在 Loaded 之前可能为空，所以同时订阅 Loaded 事件再校准一次
        PositionAtTopCenter();
        this.Loaded += (_, _) => PositionAtTopCenter();

        // 失焦自动收起
        Deactivated += OnWindowDeactivated;
        // V37：窗口激活时取消 Conversation 态失焦延迟收起定时器
        Activated += OnWindowActivated;
        Closed += OnWindowClosed;

        // 窗口级键盘事件：计算器键盘（Ctrl+K 已由全局热键处理）
        KeyDown += OnKeyDown;

        // 第一阶段：删除语音唤醒功能，只保留 Ctrl+K 唤醒

        // V14 初始化媒体检测服务（QQ音乐/网易云/Spotify等进程检测）
        InitMediaService();

        // V15 初始化 WPS 办公助手监控（检测到 WPS 文档打开时主动提示）
        InitWpsMonitor();

        // V14 初始化空闲自动隐藏 + 智能避让
        InitAutoHideAndAvoid();

        // 应用设置
        ApplySettings();

        // 初始化色轮：选中首页 + 绑定页面切换事件
        Wheel.SetSelected(0);
        Wheel.PageSelected += OnWheelPageSelected;
        // V43：弧顶变化时更新光带（选中项切换 → 重绘连接线）
        Wheel.ApexChanged += () => Dispatcher.UIThread.Post(UpdateLightBeam);
        SettingsService.Instance.SettingsChanged += () =>
            Dispatcher.UIThread.Post(ApplySettings);

        // 附属岛
        _subIsland = new SubIslandWindow();
        UpdateSubIslandPosition();
        PositionChanged += (_, _) => UpdateSubIslandPosition();
        // V51.3：文件数量变化导致附属岛宽度变化时，重新计算位置避免超出屏幕边界
        _onSubIslandItemsChanged = () => Dispatcher.UIThread.Post(UpdateSubIslandPosition);
        SubIslandService.Instance.ItemsChanged += _onSubIslandItemsChanged;

        // 窗口尺寸变化时重新应用 Win32 圆角裁剪（AcrylicBlur 下需要强制裁切）
        SizeChanged += (_, _) => ApplyRoundedRegion();

        // 主岛拖拽接收（绑定到 Window 本身）
        // · 不能绑定到 BackgroundLayer，因为前景的 CompactMode/WheelMode 等 Border
        //   有 Background="Transparent" 会拦截拖拽事件，导致文件拖不进来
        // · 绑定到 Window 顶层后，所有子控件的事件都会冒泡到这里
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, OnMainDragEnter);
        AddHandler(DragDrop.DragLeaveEvent, OnMainDragLeave);
        AddHandler(DragDrop.DropEvent, OnMainDrop);

        // 注册窗口级 PointerPressed（Tunnel 路由），用于判断点击是否在空白区域，空白处收起色轮
        AddHandler(PointerPressedEvent, OnWindowPointerPressed, RoutingStrategies.Tunnel);

        // V51：注册窗口级 PointerWheelChanged（Tunnel 路由），仅在色轮态下将滚轮转发给色轮控件
        // · 避免鼠标滚轮在紧凑态/输入态被误识别为唤醒 AI 手势
        AddHandler(PointerWheelChangedEvent, OnWindowPointerWheelChanged, RoutingStrategies.Tunnel);

        // 色轮默认选中首页（已在上方初始化）

        // V36：把下载进度条嵌入到 CompactMode 的内部 Grid（不动 XAML）
        // · 与 TimeText / AudioVisualizer / MusicBar 同级
        // · 优先级：MusicBar > DownloadBar > TimeText
        if (CompactMode.Child is Grid compactGrid)
        {
            compactGrid.Children.Add(_downloadBar);
        }

        // V36：下载进度条点击 → 弹出多下载列表弹窗
        _downloadBar.PointerPressed += (_, _) => OnDownloadBarClicked();

        // V36：订阅下载进度服务事件
        DownloadProgressService.Instance.ItemAdded += OnDownloadItemChanged;
        DownloadProgressService.Instance.ItemUpdated += OnDownloadItemChanged;
        DownloadProgressService.Instance.ItemCompleted += OnDownloadItemChanged;
        DownloadProgressService.Instance.ItemRemoved += OnDownloadItemChanged;

        // 确保初始紧凑态
        SetStateVisibility(NovaState.Compact);

        // V52：订阅自动更新检测事件
        UpdateService.Instance.UpdateAvailable += OnUpdateAvailable;
        UpdateService.Instance.DownloadProgress += OnUpdateDownloadProgress;

        // ═══ 全局热键 Ctrl+K（已在 App.axaml.cs 统一注册，此处不再重复） ═══
    }

    /// <summary>当前待更新的版本信息（横幅点击时使用）</summary>
    private UpdateService.UpdateInfo? _pendingUpdateInfo;

    /// <summary>当前下载进度状态（防止重复触发）</summary>
    private bool _isUpdating;

    /// <summary>
    /// 检测到新版本：弹任务岛顶部横幅
    /// · 已在 UpdateService 内确保切到 UI 线程
    /// </summary>
    private void OnUpdateAvailable(UpdateService.UpdateInfo info)
    {
        try
        {
            _pendingUpdateInfo = info;
            UpdateBannerTitle.Text = $"发现新版本 {info.LatestVersion}（当前 {info.CurrentVersion}）";
            UpdateBannerSubtitle.Text = $"更新内容：{(string.IsNullOrEmpty(info.ReleaseNotes) ? "性能优化与问题修复" : info.ReleaseNotes.Split('\n')[0].Substring(0, Math.Min(60, info.ReleaseNotes.Split('\n')[0].Length)))}";
            UpdateBanner.IsVisible = true;
            Console.WriteLine($"[MainWindow] 更新横幅已显示：{info.LatestVersion}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainWindow] 显示更新横幅失败：{ex.Message}");
        }
    }

    /// <summary>下载进度：更新按钮文字</summary>
    private void OnUpdateDownloadProgress(int percent)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (UpdateBannerActionBtn != null)
                {
                    UpdateBannerActionBtn.Content = $"下载中 {percent}%";
                    UpdateBannerActionBtn.IsEnabled = false;
                }
            }
            catch { }
        });
    }

    /// <summary>用户点击"立即更新"按钮</summary>
    private async void OnUpdateBannerActionClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_isUpdating || _pendingUpdateInfo == null) return;
        _isUpdating = true;

        var info = _pendingUpdateInfo;
        UpdateBannerActionBtn.Content = "下载中 0%";
        UpdateBannerActionBtn.IsEnabled = false;

        try
        {
            // 下载新版本 zip
            var zipPath = await UpdateService.Instance.DownloadUpdateAsync(info);
            if (string.IsNullOrEmpty(zipPath) || !System.IO.File.Exists(zipPath))
            {
                UpdateBannerActionBtn.Content = "下载失败";
                UpdateBannerActionBtn.IsEnabled = true;
                _isUpdating = false;
                return;
            }

            // 显示安装提示
            UpdateBannerTitle.Text = "下载完成，准备安装";
            UpdateBannerSubtitle.Text = "应用将在 3 秒后自动重启并安装新版本";
            UpdateBannerActionBtn.Content = "立即重启";

            // 点"立即重启"才执行（让用户准备）
            UpdateBannerActionBtn.Click -= OnUpdateBannerActionClick;
            UpdateBannerActionBtn.Click += (s, e) =>
            {
                UpdateService.ApplyUpdate(zipPath);
            };
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainWindow] 更新下载失败：{ex.Message}");
            UpdateBannerActionBtn.Content = "重试";
            UpdateBannerActionBtn.IsEnabled = true;
            _isUpdating = false;
        }
    }

    /// <summary>用户点击"×"关闭横幅</summary>
    private void OnUpdateBannerCloseClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        UpdateBanner.IsVisible = false;
        _pendingUpdateInfo = null;
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        // P0 修复：初始化性能档位（Win10 软渲染下需要降级）
        PerformanceManager.Initialize();

        // 主窗口使用 Avalonia AcrylicBlur + 动态玻璃背景画刷实现透明磨砂
        AcrylicHelper.UpdateGlassBackgroundBrushes(SettingsService.Instance.Settings.AcrylicOpacity);

        // V53 P0：先应用 DWM 原生 Acrylic，再应用圆角
        // · Win10 顺序关键：先 SetWindowCompositionAttribute（磨砂）→ 再 SetWindowRgn（圆角）
        // · 顺序错了会导致 SetWindowRgn 切掉 DWM 区域让磨砂失效
        // · Win11 用 DWMWA_SYSTEMBACKDROP_TYPE 不依赖 SetWindowRgn，顺序无影响
        ApplyNativeAcrylic();

        // 强制应用 Win32 圆角区域
        // · Win11 22H2+：DWM 原生 DWMWA_WINDOW_CORNER_PREFERENCE
        // · Win10：Win32 SetWindowRgn + CreateRoundRectRgn
        ApplyRoundedRegion();

        // 强制系统级置顶：确保任务岛不被其他 Topmost 窗口覆盖
        ForceTopmost();

        // V32 周期静默置顶：每 2 秒重新置顶（带 SWP_NOACTIVATE 不抢焦点）
        // · 解决 Windows 已知缺陷：HWND_TOPMOST 不保证永久置顶
        // · 启动定时器持续守卫任务岛在最上层
        StartTopmostEnforcer();

        // V32 预渲染：让色轮/结果态等重型内容在用户首次展开前就完成首次布局
        // · 色轮有 7+ 个图标 + 12 个粒子 + 多个卡片 → 首次测量 244 个元素需要 1-2 秒
        // · 在 OnOpened 后用 Opacity=0 短暂显示一次，触发 Avalonia 布局 + GPU 资源编译
        // · 一帧后立即隐藏，用户感知不到
        // · 后续用户展开时内容从"热缓存"中读取，几乎瞬间可见
        PreRenderHeavyContent();

        Console.WriteLine($"[MainWindow] AcrylicBlur 模式已启用 (DWM 档位: {WindowsVersion.CurrentTier})");

        // V52：启动后 5 秒延迟异步检测更新（不阻塞启动）
        // · AutoUpdateEnabled = false 时立即返回
        // · 检测成功才显示横幅，失败静默
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5));
                await UpdateService.Instance.CheckForUpdateAsync();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MainWindow] 启动更新检测异常：{ex.Message}");
            }
        });
    }

    /// <summary>
    /// P0 修复：调用 Windows DWM 原生 Acrylic 效果
    /// · 把当前 AcrylicOpacity 滑块值映射到 DWM 后台效果类型
    /// · Win10 走 ACCENT_ENABLE_ACRYLICBLURBEHIND 路径
    /// </summary>
    private void ApplyNativeAcrylic()
    {
#if WINDOWS
        try
        {
            var hwnd = GetWindowHandle();
            if (hwnd == IntPtr.Zero) return;
            var opacity = SettingsService.Instance.Settings.AcrylicOpacity;
            // Win10 走增强版（更高 alpha），Win11 走通用版
            if (WindowsVersion.IsWindows11)
                WindowsAcrylicHelper.ApplyOpacity(hwnd, opacity, darkMode: true);
            else
                WindowsAcrylicHelper.ApplyOpacityForWin10(hwnd, opacity, darkMode: true);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainWindow] ApplyNativeAcrylic 失败：{ex.Message}");
        }
#endif
    }

    /// <summary>
    /// V32 预渲染重型内容（色轮、结果态等）
    /// · 在 OnOpened 后调用，避开初始布局 race
    /// · 临时 IsVisible=true + Opacity=0 强制 Avalonia 完成 measure/arrange + GPU 资源上传
    /// · 一帧后还原状态，用户无感知
    /// </summary>
    private void PreRenderHeavyContent()
    {
        Dispatcher.UIThread.Post(() =>
        {
            // 保存原始可见性
            var wheelWasVisible = WheelMode.IsVisible;
            var resultWasVisible = ResultMode.IsVisible;
            var inputWasVisible = InputMode.IsVisible;

            // 临时显示（但 Opacity=0 用户看不到）
            WheelMode.IsVisible = true;
            ResultMode.IsVisible = true;
            InputMode.IsVisible = true;
            WheelMode.Opacity = 0;
            ResultMode.Opacity = 0;
            InputMode.Opacity = 0;

            // 一帧后还原（此时 Avalonia 已完成首次布局 + GPU 资源已编译）
            Dispatcher.UIThread.Post(() =>
            {
                WheelMode.IsVisible = wheelWasVisible;
                ResultMode.IsVisible = resultWasVisible;
                InputMode.IsVisible = inputWasVisible;
                WheelMode.Opacity = 1;
                ResultMode.Opacity = 1;
                InputMode.Opacity = 1;
                Console.WriteLine("[MainWindow] V32 预渲染完成，色轮/结果态/输入态已热缓存");
            }, DispatcherPriority.Background);
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// 强制窗口圆角（V53 P0：Win10 兼容版）
    /// · Win11 22H2+：用 DWMWA_WINDOW_CORNER_PREFERENCE（DWM 原生支持）
    /// · Win10（旧版）：用 SetWindowRgn + CreateRoundRectRgn（Win32 GDI 实现）
    /// · 必须在 ApplyNativeAcrylic 之后调用，因为 SetWindowRgn 会切掉 DWM 区域
    /// </summary>
    private void ApplyRoundedRegion()
    {
#if WINDOWS
        try
        {
            var handle = TryGetPlatformHandle();
            if (handle is null) return;
            var hwnd = handle.Handle;
            if (hwnd == IntPtr.Zero) return;

            if (WindowsVersion.IsWindows11)
            {
                // Win11 22H2+：DWM 原生圆角
                var cornerPref = 2; // DWMWCP_ROUND
                var hr = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));
                Console.WriteLine($"[MainWindow] Win11 DWM 圆角设置结果：HRESULT={hr}");
            }
            else
            {
                // V53 P0 修复：Win10 不支持 DWM 圆角属性，改用 SetWindowRgn 创建圆角 GDI 区域
                // · 圆角半径根据窗口高度自适应：紧凑态 (40px 高) 用 8px，色轮态 (440px) 用 20px
                var pixelSize = GetPixelSize();
                int radius = Math.Clamp((int)Math.Round(pixelSize.Height * 0.045), 8, 20);
                WindowsAcrylicHelper.ApplyRoundedRegionForWin10(hwnd, (int)pixelSize.Width, (int)pixelSize.Height, radius);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainWindow] DWM 圆角设置失败：{ex.Message}");
        }
#endif
    }

    /// <summary>获取窗口的实际像素尺寸（V53 P0：用于 Win10 圆角 GDI 区域创建）</summary>
    private PixelSize GetPixelSize()
    {
        // Win32 优先：用 GetClientRect + DPI 转换（最准确）
#if WINDOWS
        try
        {
            var handle = TryGetPlatformHandle();
            if (handle != null)
            {
                var hwnd = handle.Handle;
                if (hwnd != IntPtr.Zero)
                {
                    if (GetClientRect(hwnd, out var rect))
                    {
                        int width = rect.Right - rect.Left;
                        int height = rect.Bottom - rect.Top;
                        return new PixelSize(width, height);
                    }
                }
            }
        }
        catch { }
#endif
        // 回退：使用 Avalonia 的 ClientSize
        return new PixelSize((int)ClientSize.Width, (int)ClientSize.Height);
    }

    /// <summary>强制系统级置顶（HWND_TOPMOST），覆盖其他 Topmost 窗口</summary>
    private void ForceTopmost()
    {
#if WINDOWS
        try
        {
            var handle = TryGetPlatformHandle();
            if (handle is null) return;
            var hwnd = handle.Handle;
            if (hwnd == IntPtr.Zero) return;

            // SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW | SWP_FRAMECHANGED
            const uint SWP_FLAGS = 0x0002 | 0x0001 | 0x0040 | 0x0020;
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_FLAGS);
            Console.WriteLine("[MainWindow] 已设置为 HWND_TOPMOST 系统级置顶");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainWindow] 强制置顶失败：{ex.Message}");
        }
#endif
    }

    /// <summary>V32 周期静默置顶定时器：每 2 秒重新置顶，避免被其他 Topmost 窗口覆盖</summary>
    private DispatcherTimer? _topmostEnforcerTimer;

    /// <summary>
    /// V32 周期静默置顶（每 2 秒触发一次）
    /// · 与 ForceTopmost 区别：使用 SWP_NOACTIVATE 不抢焦点、不打断用户当前操作
    /// · 解决 Windows 已知缺陷：其他 Topmost 窗口（如任务管理器、某些 IM）出现时
    ///   HWND_TOPMOST 窗口会被挤到下层，周期性重新置顶可稳定保持任务岛在最上层
    /// · 性能开销：每 2 秒一次 Win32 调用，CPU 占用 &lt; 0.1%
    /// </summary>
    private void EnforceTopmost()
    {
#if WINDOWS
        try
        {
            var handle = TryGetPlatformHandle();
            if (handle is null) return;
            var hwnd = handle.Handle;
            if (hwnd == IntPtr.Zero) return;

            // SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE
            // · SWP_NOACTIVATE 关键：不抢焦点，用户在浏览器/编辑器里操作不会被中断
            // · 第二个参数 HWND_TOPMOST 确保本窗口被放入"最顶层"z-order 组
            const uint SWP_FLAGS = 0x0002 | 0x0001 | 0x0010;
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_FLAGS);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainWindow] 周期置顶失败：{ex.Message}");
        }
#endif
    }

    /// <summary>启动周期置顶定时器（V32 新增）</summary>
    private void StartTopmostEnforcer()
    {
#if WINDOWS
        if (_topmostEnforcerTimer != null) return;
        _topmostEnforcerTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _topmostEnforcerTimer.Tick += (_, _) => EnforceTopmost();
        _topmostEnforcerTimer.Start();
        Console.WriteLine("[MainWindow] V32 周期置顶定时器已启动（2 秒/次）");
#endif
    }

    /// <summary>停止周期置顶定时器</summary>
    private void StopTopmostEnforcer()
    {
#if WINDOWS
        if (_topmostEnforcerTimer == null) return;
        _topmostEnforcerTimer.Stop();
        _topmostEnforcerTimer = null;
        Console.WriteLine("[MainWindow] 周期置顶定时器已停止");
#endif
    }

#if WINDOWS
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

    // Win32 SetWindowPos 常量
    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SWP_FRAMECHANGED = 0x0020;
    // 性能优化常量：单次调用同时更新位置和尺寸
    private const uint SWP_NOZORDER = 0x0004;   // 保持当前 z-order
    private const uint SWP_NOACTIVATE = 0x0010;  // 不激活窗口（避免抢焦点）

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    // V53 P0：GetClientRect 用于获取 Win10 圆角 GDI 区域的实际像素尺寸
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    /// <summary>
    /// V30 iOS 灵动岛优化：单次 Win32 调用同时更新窗口位置和尺寸
    /// · 避免之前 3 次独立属性赋值（Width/Height/Position）触发 3 次 SetWindowPos
    /// · 从 36 次 OS 重排（12 帧 × 3 属性）降到 12 次 OS 重排
    /// · 启用 60fps（16ms 间隔）后视觉极其顺滑，无 iOS 26 灵动岛级别的"卡帧感"
    /// · V32 强化：每次动画帧都重新置顶（HWND_TOPMOST）确保不被其他窗口覆盖
    /// </summary>
    private void SetWindowGeometry(double x, double y, double w, double h)
    {
        try
        {
            var handle = TryGetPlatformHandle();
            if (handle is null) return;
            var hwnd = handle.Handle;
            if (hwnd == IntPtr.Zero) return;

            // 单次 Win32 SetWindowPos 调用同时更新 4 个参数
            // · HWND_TOPMOST 第二个参数：动画过程中持续置顶，防止其他窗口覆盖
            // · SWP_NOACTIVATE: 不激活窗口（避免在动画过程中抢焦点）
            const uint SWP_FLAGS = SWP_NOACTIVATE;
            SetWindowPos(hwnd, HWND_TOPMOST, 
                         (int)Math.Round((double)x), (int)Math.Round((double)y), 
                         (int)Math.Round((double)w), (int)Math.Round((double)h), SWP_FLAGS);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainWindow] SetWindowGeometry 失败：{ex.Message}");
        }
    }
#endif

    // ══════════════════════════════════════════════════════════════
    //  状态切换（Nova 灵动岛核心逻辑）
    // ══════════════════════════════════════════════════════════════

    /// <summary>切换到指定状态（带可打断的 SpringEasing 动画，QQ弹弹）</summary>
    /// <remarks>
    /// V34 重构：从"动画开始时锁定 from"改为"每帧捕获真实值"
    /// · 旧逻辑（V33）：var fromW = Width;  // 动画开始时锁定 → 反向跳变
    /// · 新逻辑：onFrame 闭包内每帧读 this.Width / this.Height → 从当前帧平滑反向
    /// · 这就是 iOS 灵动岛的真实手感 —— 边展开边收回、边收回边展开
    /// </remarks>
    private async void SwitchToState(NovaState state)
    {
        if (_currentState == state) return;

        // 取消上一次动画（如果还在进行中）
        // · 这是 iOS 灵动岛"可打断"的关键
        // · 上一次动画会抛 TaskCanceledException，被下面的 catch 静默吞掉
        _animCts?.Cancel();
        _animCts = new CancellationTokenSource();
        var ct = _animCts.Token;

        // V34 关键修复：不再在函数开头锁定 fromW/fromH/fromX/fromY
        // · 旧代码：var fromW = Width;  // 动画开始时锁定 → 被打断后反向跳变
        // · 新代码：onFrame 闭包内每帧都从 this.Width 读真实值
        // · 这样被打断时，新动画自动从"当前帧"反向继续，肉眼 0 跳变
        var (toW, toH) = GetStateSize(state);

        // 防止窗口未初始化时（Width=0）触发异常
        if (Width <= 0 || Height <= 0) return;

        var prevState = _currentState;
        _currentState = state;
        DiagLog.Write($"[MainWindow] SwitchToState: {prevState} -> {state}");

        // 进入/离开加载态时启停超时保护
        if (_currentState == NovaState.Loading)
            _loadingTimeoutTimer?.Start();
        else
            _loadingTimeoutTimer?.Stop();

        // V43：离开弧形 Dock 态时停止光晕/粒子/光带动画（控 CPU）
        if (prevState == NovaState.Wheel && state != NovaState.Wheel)
        {
            Wheel.Deactivate();
            StopBeamFlow();
            if (LightBeam != null) LightBeam.Opacity = 0;
        }

        // V31/V32 修复：分开处理 expand 和 collapse
        // · expand (Compact → 其他非 Loading): 动画期间只显示 compact pill，动画结束再切到目标
        //   · 避免目标内容在动画期间每帧重新布局（244 个子元素颤抖）
        //   · iOS 灵动岛的真实做法 —— "飞入"动画期间还是显示原内容
        // · collapse (其他 → Compact): 动画开始前就切到 compact pill
        //   · 避免目标内容在动画期间被裁切显示为"破损"（V31 的 bug：之前 collapse 时 SetStateVisibility 从未执行）
        // · Loading 态: 保留旧"立即显示"行为（旋转动画需要可见）

        var screen = Screens.Primary;
        var workArea = screen?.WorkingArea ?? default;
        var targetX = workArea.X + Math.Max(8, (workArea.Width - toW) / 2.0);
        var targetY = workArea.Y + 12;

        // 判断 expand / collapse 方向
        bool isExpandingFromCompact = _currentState == NovaState.Compact;
        bool isCollapsingToCompact = state == NovaState.Compact;
        bool needsDelayedVisibility = isExpandingFromCompact && state != NovaState.Loading;

        // 非 expand 情况：动画开始前就切换到目标内容（collapse / other 统一处理）
        if (!needsDelayedVisibility)
        {
            SetStateVisibility(state);
        }

        // 动画期间将 compact pill 居中（保持视觉中心稳定，符合 iOS 灵动岛"原地放大/缩小"）
        if (isExpandingFromCompact || isCollapsingToCompact)
        {
            CompactMode.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
            CompactMode.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        }

        // V30：动画期间锁住 Acrylic 事件广播（避免每帧触发模糊重算）
        try
        {
            using (AcrylicHelper.LockDuringAnimation())
            {
#if WINDOWS
            // V41 优化：展开/收起统一 60fps，末段使用 QuarticEaseOut 更柔和
            // · 旧 30fps 收起在高刷屏上会出现轻微"一顿一顿"
            // · 统一 16ms + 从当前帧读值，保证随时可打断反向
            var animDuration = isCollapsingToCompact ? CollapseDurationMs : ExpandCollapseDurationMs;
            var animEasing = isCollapsingToCompact ? CollapseEasing : ExpandCollapseEasing;
            const double animInterval = 16; // 60fps
            await AnimationHelper.AnimateCurrentFrameAsync(
                animDuration,
                animEasing,
                t =>
                {
                    // ✅ V34 关键：每帧读"当前帧"的真实值，而不是动画开始时的 from
                    // · this.Width / this.Height 反映的是当前实际窗口状态
                    // · 当动画被打断时，新动画会从当前位置反向继续
                    var curW = Width;
                    var curH = Height;
                    var curX = (double)Position.X;
                    var curY = (double)Position.Y;

                    var newW = AnimationHelper.Lerp(curW, toW, t);
                    var newH = AnimationHelper.Lerp(curH, toH, t);
                    var newX = AnimationHelper.Lerp(curX, targetX, t);
                    var newY = AnimationHelper.Lerp(curY, targetY, t);

                    // 一次 Win32 调用同时更新位置和尺寸
                    SetWindowGeometry(newX, newY, newW, newH);
                },
                ct,
                animInterval);
#else
            // 非 Windows 平台回退到 Avalonia 属性赋值（避免编译错误）
            var animDuration = isCollapsingToCompact ? CollapseDurationMs : ExpandCollapseDurationMs;
            var animEasing = isCollapsingToCompact ? CollapseEasing : ExpandCollapseEasing;
            const double animInterval = 16;
            await AnimationHelper.AnimateCurrentFrameAsync(
                animDuration,
                animEasing,
                t =>
                {
                    // ✅ V34 关键：每帧读当前真实值
                    var curW = Width;
                    var curH = Height;
                    var curX = (double)Position.X;
                    var curY = (double)Position.Y;

                    Width = AnimationHelper.Lerp(curW, toW, t);
                    Height = AnimationHelper.Lerp(curH, toH, t);
                    var x = (int)Math.Round(AnimationHelper.Lerp(curX, targetX, t));
                    var y = (int)Math.Round(AnimationHelper.Lerp(curY, targetY, t));
                    Position = new PixelPoint(x, y);
                },
                ct,
                animInterval);
#endif
            }  // 动画结束，自动释放 Acrylic 锁
        }
        catch (OperationCanceledException)
        {
            // V34 关键：动画被新 SwitchToState 打断
            // · 不执行任何 post-animation 逻辑
            // · 新动画会从当前帧的窗口状态反向继续（因为 onFrame 内读 this.Width）
            return;
        }

        // 以下 post-animation 逻辑只在动画**未被取消**时执行
        // V31 关键修复：动画结束后才切换内容（避免 24 次布局重排导致界面颤抖）
        // · 期间原状态（小药丸）保持稳定不动，色轮完全未参与布局
        // · 动画结束：一次性 SetStateVisibility 触发单次布局，色轮"啪"地切进来
        if (needsDelayedVisibility)
        {
            SetStateVisibility(state);
        }

        // V33 关键：动画结束后还原 CompactMode 对齐为 Stretch（修复点击区域太小 bug）
        // · 动画期间设了 Center 对齐让 pill 居中，但 Border 不会自动恢复
        // · Center 对齐下 Border 按"内容尺寸"自适应（60×20），导致 pill 边缘 80px 区域点不到
        // · 还原为 Stretch（默认）后 Border 始终填满父容器，整个 pill 区域都可点击
        CompactMode.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        CompactMode.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;

        // 确保最终尺寸/位置精确（用 Avalonia 属性赋值，触发一次最终布局）
        Width = toW;
        Height = toH;
        Position = new PixelPoint((int)Math.Round((double)targetX), (int)Math.Round((double)targetY));
        UpdateSubIslandPosition();

        // 输入态聚焦
        if (state == NovaState.Input)
        {
            Dispatcher.UIThread.Post(() =>
            {
                AiInputBox.Focus();
                ForceEnableIme();
            }, DispatcherPriority.Render);

            // 安全聚焦：延迟再次聚焦，确保跑马灯窗口不会抢走焦点
            Dispatcher.UIThread.Post(() =>
            {
                AiInputBox.Focus();
                ForceEnableIme();
            }, DispatcherPriority.Background);

            // 第三次聚焦：处理输入法候选窗口延迟显示问题
            Dispatcher.UIThread.Post(() =>
            {
                AiInputBox.Focus();
                ForceEnableIme();
            }, DispatcherPriority.Background);
        }

        // 加载态启动旋转动画
        if (state == NovaState.Loading)
        {
            StartLoadingAnimation();
        }
        else
        {
            StopLoadingAnimation();
        }

        // V46：进入 Wheel 态时默认显示网络态（神经网络选择器）
        if (state == NovaState.Wheel)
        {
            SwitchToNeuralHub();
        }

        // V33: 不再重置 _isAnimating（已不再使用，由 CancellationToken 控制动画生命周期）

        // 更新 ViewModel 状态
        _vm.IsExpanded = state == NovaState.Wheel;
    }

    /// <summary>获取各状态的窗口尺寸</summary>
    private (double w, double h) GetStateSize(NovaState state) => state switch
    {
        NovaState.Compact => MediaService.Instance.IsPlaying
            ? (CollapsedMusicWidth, CollapsedHeight)
            : (CollapsedWidth, CollapsedHeight),
        NovaState.Input => (InputWidth, InputHeight),
        NovaState.Loading => (LoadingWidth, LoadingHeight),
        NovaState.Result => (ResultMaxWidth, ResultMaxHeight),
        NovaState.VoiceActive => (VoiceActiveWidth, VoiceActiveHeight),
        NovaState.Wheel => (ExpandedWidth, ExpandedHeight),
        NovaState.Conversation => (ConversationWidth, ConversationHeight),  // V37
        _ => (CollapsedWidth, CollapsedHeight)
    };

    /// <summary>返回按钮点击：返回网络态（神经网络选择器）</summary>
    private void OnBackButtonClick(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        // V46 Apple Watch 模式：返回按钮切回网络态
        SwitchToNeuralHub();
        e.Handled = true;
    }

    /// <summary>V50：分栏模式，色轮始终显示（兼容旧调用占位）</summary>
    private void SwitchToNeuralHub()
    {
        // V50：分栏模式，色轮和右侧内容区同时可见，无需互斥切换
        if (NeuralHubGrid != null) NeuralHubGrid.IsVisible = true;
        if (AppContentGrid != null) AppContentGrid.IsVisible = true;
        // 持续激活动画（呼吸光晕 + 选中项缩放）
        Wheel?.Activate();
    }

    /// <summary>V50：分栏模式，右侧内容区始终显示（兼容旧调用占位）</summary>
    private void SwitchToAppContent()
    {
        // V50：分栏模式，色轮和右侧内容区同时可见，无需互斥切换
        if (NeuralHubGrid != null) NeuralHubGrid.IsVisible = true;
        if (AppContentGrid != null) AppContentGrid.IsVisible = true;
    }

    /// <summary>设置各状态 UI 可见性</summary>
    private void SetStateVisibility(NovaState state)
    {
        DiagLog.Write($"[MainWindow] SetStateVisibility: {state}");
        CompactMode.IsVisible = state == NovaState.Compact;
        InputMode.IsVisible = state == NovaState.Input;
        LoadingMode.IsVisible = state == NovaState.Loading;
        ResultMode.IsVisible = state == NovaState.Result;
        WheelMode.IsVisible = state == NovaState.Wheel;
        ConversationMode.IsVisible = state == NovaState.Conversation;  // V37
        DiagLog.Write($"[MainWindow] ConversationMode.IsVisible = {ConversationMode.IsVisible}");


        // 主窗口背景：使用 Avalonia 官方 ExperimentalAcrylicBorder (V9 AcrylicBlur)
        // · 亚克力背景层在 XAML 中常驻（所有状态都显示）
        // · 紧凑态和色轮态共享同一亚克力背景
        // · 圆角由外层 Border 的 CornerRadius=20 + ClipToBounds 裁切
        // · 不再需要 BackgroundLayer 和 RefractionSource

        // 紧凑态显示：优先音乐播放态（音波+歌词+封面）→ 其次语音唤醒态（音浪）→ 最后时间
        if (state == NovaState.Compact)
        {
            if (MediaService.Instance.IsPlaying)
            {
                // 音乐播放态
                MusicWave.IsPlaying = true;
                TimeText.IsVisible = false;
                UpdateMusicLyricDisplay(MediaService.Instance.Title, MediaService.Instance.Artist);
                StartLyricsTimer();
                // 仅在原本不可见时才触发入场动画（避免状态切换时重复播放）
                if (!MusicBar.IsVisible)
                {
                    _ = AnimateMusicBarAppearance(true);
                }
            }
            else
            {
                // 普通时间态（或语音唤醒态）
                if (MusicBar.IsVisible)
                {
                    // 退场动画
                    _ = AnimateMusicBarAppearance(false);
                }
                else
                {
                    MusicBar.IsVisible = false;
                }
                MusicWave.IsPlaying = false;
                TimeText.IsVisible = true;
                StopLyricsTimer();
            }
        }
        // 通话态：显示音浪，隐藏时间和音乐
        else if (state == NovaState.VoiceActive)
        {
            CompactMode.IsVisible = true;
            MusicBar.IsVisible = false;
            MusicWave.IsPlaying = false;
            TimeText.IsVisible = false;
        }
        else
        {
            TimeText.IsVisible = true;
            MusicBar.IsVisible = false;
        }

    }

    // ══════════════════════════════════════════════════════════════
    //  加载旋转动画
    // ══════════════════════════════════════════════════════════════

    /// <summary>启动加载旋转动画（2秒一圈，60fps）</summary>
    private void StartLoadingAnimation()
    {
        StopLoadingAnimation();
        ThinkingAnimation.IsRunning = true;
    }

    /// <summary>停止加载旋转动画</summary>
    private void StopLoadingAnimation()
    {
        ThinkingAnimation.IsRunning = false;
    }

    // ══════════════════════════════════════════════════════════════
    //  紧凑态点击展开
    // ══════════════════════════════════════════════════════════════

    private void OnTopBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return;
        if (_currentState != NovaState.Compact && _currentState != NovaState.VoiceActive) return;

        // 默认展开到首页（用户可点击色轮切换到其他功能）
        ExpandTo("home");
        e.Handled = true;
    }

    // ══════════════════════════════════════════════════════════════
    //  窗口级点击检测：空白区域收起 / 外部点击由 Deactivated 处理
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// 窗口级 PointerPressed（Tunnel 路由）处理。
    /// 当处于侧边栏态时，若用户点击非交互元素的空白区域（如侧边栏背景、窗口根容器等），
    /// 则自动收回到紧凑态；点击菜单项、按钮、输入框等交互元素时不收起。
    /// 点击任务岛外部会通过窗口失焦（Deactivated）触发收起。
    /// </summary>
    private void OnWindowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // 仅在色轮态下处理空白区域点击
        if (_currentState != NovaState.Wheel) return;

        // V52.5：忽略右键和中键（鼠标中键 = Paste 默认行为，会被 Win32 拦截为粘贴操作）
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsRightButtonPressed || props.IsMiddleButtonPressed) return;

        // 获取事件源控件
        if (e.Source is not Control source) return;

        // 若点击发生在交互元素（按钮、输入框等）上或其内部，不执行收起
        if (IsInsideInteractiveControl(source)) return;

        // 若点击来源是侧边栏背景或窗口根容器等空白区域，则收起
        if (IsBlankArea(source))
        {
            SwitchToState(NovaState.Compact);
            e.Handled = true;
        }
    }



    /// <summary>
    /// V52.3：窗口级滚轮事件（Tunnel 路由）处理。
    /// · 核心原则：只有"真正需要滚轮"的控件（色轮 / ScrollViewer）才不被吞掉
    /// · 其他所有区域（包括 Window 根容器空白）都吞掉，避免系统/第三方软件误识别为快捷键
    /// · 解决"空白处滚动会意外呼出 AI"的问题 —— 主岛进程不让任何无主滚轮事件外泄
    /// · V52.3：附加检查 — 如果 Win 键被按下，滚轮可能与系统级 Win+数字 任务栏快捷键冲突
    ///   此时**直接吞掉滚轮**，让用户先松开 Win 键再操作
    /// </summary>
    private void OnWindowPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        // V52.3：检查修饰键状态，避免与系统级快捷键冲突
        var keyModifiers = (e.KeyModifiers & KeyModifiers.Meta) != 0; // Win 键
        if (keyModifiers)
        {
            // Win 键被按下时，吞掉滚轮避免触发任务栏应用跳转
            e.Handled = true;
            return;
        }

        // 用 hit test 判断鼠标下方的最顶层控件
        var hit = e.Source as Control;
        bool isOverScrollable = false;
        bool isOverColorWheel = false;

        if (hit != null)
        {
            // 向上回溯可视树，查找 ScrollViewer 或 ColorWheelControl
            var node = hit;
            while (node != null)
            {
                if (node is ScrollViewer)
                {
                    isOverScrollable = true;
                    break;
                }
                if (node is ColorWheelControl)
                {
                    isOverColorWheel = true;
                    break;
                }
                node = node.Parent as Control;
            }
        }

        // 色轮态 + 鼠标在色轮区域内 → 旋转色轮
        if (isOverColorWheel && _currentState == NovaState.Wheel && Wheel != null)
        {
            Wheel.ProcessWheelDelta(e.Delta.Y);
        }

        // 仅在 ScrollViewer 区域 才不吞（让 ScrollViewer 内部 Bubble 路由处理滚动）
        // 其他情况一律吞掉，避免 Win32 滚轮消息被外部进程拦截为快捷键
        e.Handled = !isOverScrollable;
    }

    /// <summary>判断控件是否位于交互控件（Button、TextBox 等）内部</summary>
    private bool IsInsideInteractiveControl(Control? control)
    {
        var current = control;
        while (current != null)
        {
            // V48：色轮控件（ColorWheelControl）内部所有点击均视为交互，
            // 交由色轮自身处理拖拽/点击，不触发空白收起
            if (current is Button || current is TextBox || current is ListBox || current is ComboBox || current is Slider || current is ColorWheelControl)
                return true;
            current = current.GetVisualParent() as Control;
        }
        return false;
    }

    /// <summary>判断点击来源是否为窗口空白区域（色轮根容器、WheelMode 根等）</summary>
    private bool IsBlankArea(Control source)
    {
        // 若点击在内容区域（ContentBackground）内，不视为空白区域，避免误收起
        if (ReferenceEquals(source, ContentBackground))
            return false;

        var parent = source.GetVisualParent();
        while (parent is Control control)
        {
            if (ReferenceEquals(control, ContentBackground))
                return false;
            parent = control.GetVisualParent();
        }

        // 点击了色轮面板或色轮态根容器，视为空白区域
        if (ReferenceEquals(source, WheelPanel) || ReferenceEquals(source, WheelMode))
            return true;

        // 向上追溯祖先，若直接落在 WheelPanel 或 WheelMode 上，也视为空白
        parent = source.GetVisualParent();
        while (parent is Control control)
        {
            if (ReferenceEquals(control, WheelPanel) || ReferenceEquals(control, WheelMode))
                return true;
            parent = control.GetVisualParent();
        }

        return false;
    }

    // ══════════════════════════════════════════════════════════════
    //  色轮导航
    // ══════════════════════════════════════════════════════════════

    /// <summary>色轮选中项变化回调：右侧内容区同步切换（V50 卡包式分栏，不互斥）</summary>
    private void OnWheelPageSelected(string pageKey)
    {
        // V47：ai 特殊路由 → 切到 Nova 对话态（不走 ExpandTo/CreatePage）
        if (pageKey == "ai")
        {
            SwitchToState(NovaState.Input);
            return;
        }
        // V47：subisland 特殊路由 → 显示附属岛窗口
        if (pageKey == "subisland")
        {
            _subIsland?.Show();
            return;
        }
        // V47：portscan 特殊路由 → 弹出端口扫描历史弹窗（非独立页面）
        if (pageKey == "portscan")
        {
            PortScanHistoryPopup.ShowHistory();
            return;
        }
        // V50 卡包式分栏：色轮和右侧内容区同时可见，点击节点 → 右侧内容区同步切换（不再互斥）
        ExpandTo(pageKey);
    }

    // ══════════════════════════════════════════════════════════════
    //  V43 光带（LightBeam）：从弧顶延伸到内容区的青色流动光线
    // ══════════════════════════════════════════════════════════════

    /// <summary>更新光带 Path Data：从内容区顶部到弧顶的垂直线</summary>
    /// <remarks>
    /// · 弧顶坐标由 Wheel.GetApexIn(WheelMode) 计算（TranslatePoint 转换到 WheelMode 坐标系）
    /// · Canvas 跨越 WheelMode 两行，坐标系与 WheelMode 一致，Path.Data 直接用该坐标
    /// </remarks>
    private void UpdateLightBeam()
    {
        if (LightBeam == null || Wheel == null || WheelMode == null) return;
        try
        {
            var apex = Wheel.GetApexIn(WheelMode);
            double x = apex.X;
            double topY = 8;           // 内容区顶部留 8px 边距
            double bottomY = apex.Y;   // 弧顶
            LightBeam.Data = StreamGeometry.Parse($"M {x},{topY} L {x},{bottomY}");
        }
        catch
        {
            // 静默：布局未完成时 TranslatePoint 可能失败
        }
    }

    /// <summary>启动光带流动动画（动 StrokeDashOffset，dash 向上流）</summary>
    private void StartBeamFlow()
    {
        if (_beamFlowTimer != null) return;
        _beamFlowTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _beamFlowTimer.Tick += (_, _) =>
        {
            // dash array 总和 = 6+8 = 14，负方向偏移 = 向上流动
            _beamDashOffset = (_beamDashOffset - 0.4) % 14;
            if (_beamDashOffset < 0) _beamDashOffset += 14;
            if (LightBeam != null) LightBeam.StrokeDashOffset = _beamDashOffset;
        };
        _beamFlowTimer.Start();
    }

    /// <summary>停止光带流动动画</summary>
    private void StopBeamFlow()
    {
        _beamFlowTimer?.Stop();
        _beamFlowTimer = null;
    }


    /// <summary>页面切换动画：V39 现代淡入+缩放+微滑入（CubicEaseOut，平滑高级感）
    /// · 进入：透明度 0→1、缩放 0.96→1、水平偏移 24→0
    /// · 一个 timer 驱动 TransformGroup，动画结束清理 RenderTransform
    /// </summary>
    private void AnimatePageTransition(Control newContent)
    {
        newContent.Opacity = 0;

        var translate = new TranslateTransform(24, 0);
        var scale = new ScaleTransform(0.96, 0.96);
        var group = new TransformGroup();
        group.Children.Add(translate);
        group.Children.Add(scale);
        newContent.RenderTransform = group;
        newContent.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);

        var duration = AnimationHelper.PageDurationMs;
        var easing = new CubicEaseOut();
        var startTime = DateTime.UtcNow;

        DispatcherTimer? timer = null;
        timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        timer.Tick += (_, _) =>
        {
            var elapsed = DateTime.UtcNow - startTime;
            var t = Math.Min(1.0, elapsed.TotalMilliseconds / duration);
            var eased = easing.Ease(t);

            translate.X = 24 * (1 - eased);
            scale.ScaleX = 0.96 + 0.04 * eased;
            scale.ScaleY = 0.96 + 0.04 * eased;
            newContent.Opacity = eased;

            if (t >= 1.0)
            {
                timer?.Stop();
                newContent.RenderTransform = null;
                newContent.Opacity = 1;
            }
        };
        timer.Start();
    }

    /// <summary>页面退出动画：V39 淡出+微缩小+微左移（CubicEaseIn，200ms）</summary>
    private void AnimatePageExit(Control oldContent)
    {
        var translate = new TranslateTransform(0, 0);
        var scale = new ScaleTransform(1, 1);
        var group = new TransformGroup();
        group.Children.Add(translate);
        group.Children.Add(scale);
        oldContent.RenderTransform = group;
        oldContent.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);

        var duration = 200;
        var easing = new CubicEaseIn();
        var startTime = DateTime.UtcNow;

        DispatcherTimer? timer = null;
        timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        timer.Tick += (_, _) =>
        {
            var elapsed = DateTime.UtcNow - startTime;
            var t = Math.Min(1.0, elapsed.TotalMilliseconds / duration);
            var eased = easing.Ease(t);

            translate.X = -16 * eased;
            scale.ScaleX = 1 - 0.04 * eased;
            scale.ScaleY = 1 - 0.04 * eased;
            oldContent.Opacity = 1.0 - eased;

            if (t >= 1.0)
            {
                timer?.Stop();
                oldContent.RenderTransform = null;
                oldContent.Opacity = 0;
            }
        };
        timer.Start();
    }

    /// <summary>卡片入场动画：依次从底部弹入 + 淡入（SpringEasing，每张延迟 50ms）
    /// · V28 优化：7 张卡 7 个 timer 合并为 1 个 timer，减少并发 timer 数量
    /// · 预创建 TranslateTransform，动画结束统一清理
    /// </summary>
    private void AnimateCardsStaggered(Control pageRoot)
    {
        var cards = new List<Control>();
        foreach (var descendant in pageRoot.GetVisualDescendants())
        {
            if (descendant is Border b && b.Classes.Contains("card"))
                cards.Add(b);
        }

        if (cards.Count == 0) return;

        const double delayMs = 50;
        var duration = AnimationHelper.CardDurationMs;
        var easing = AnimationHelper.CardEnterEasing;
        var baseStartTime = DateTime.UtcNow;

        // V28：预创建 Transform 数组，避免闭包捕获单张卡片
        var transforms = new TranslateTransform[cards.Count];
        for (int i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            card.Opacity = 0;
            transforms[i] = new TranslateTransform(0, 24);
            card.RenderTransform = transforms[i];
        }

        DispatcherTimer? timer = null;
        timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        timer.Tick += (_, _) =>
        {
            var now = DateTime.UtcNow;
            bool allDone = true;

            for (int i = 0; i < cards.Count; i++)
            {
                var cardStart = baseStartTime + TimeSpan.FromMilliseconds(i * delayMs);
                var elapsed = now - cardStart;
                if (elapsed.TotalMilliseconds < 0)
                {
                    allDone = false;
                    continue;
                }

                var t = Math.Min(1.0, elapsed.TotalMilliseconds / duration);
                var eased = easing.Ease(t);

                transforms[i].Y = 24 * (1 - eased);
                cards[i].Opacity = Math.Min(1.0, eased);

                if (t >= 1.0)
                {
                    cards[i].RenderTransform = null;
                }
                else
                {
                    allDone = false;
                }
            }

            if (allDone)
            {
                timer?.Stop();
            }
        };
        timer.Start();
    }

    /// <summary>展开到指定页面（带 Composition Animation）</summary>
    private async void ExpandTo(string pageKey)
    {
        // V52.4：短路保护 — 已经在同一页 → 跳过整个流程，避免重复动画闪烁
        if (_currentPage == pageKey && ContentHost.Content != null)
        {
            // 同步色轮选中状态（确保视觉一致）
            Wheel.SelectByKey(pageKey);
            // P0 修复：收起后再次点击药丸时，页面内容虽在但窗口处于 Compact 态，
            // 必须触发 SwitchToState(Wheel) 才能展开窗口，否则第二次点击被短路吞掉
            if (_currentState == NovaState.Compact)
            {
                SwitchToState(NovaState.Wheel);
                // V52.5：补 Activate() 与完整分支对齐，避免展开后窗口处于非 active 状态
                // 被下一次 Deactivated 击中导致回缩
                Activate();
            }
            return;
        }

        // V52.4：防重入标志位 — 阻断 PageSelected ↔ ExpandTo 死循环
        if (_isExpanding) return;
        _isExpanding = true;

        try
        {
            await DoExpandToAsync(pageKey);
        }
        finally
        {
            _isExpanding = false;
        }
    }

    /// <summary>V52.4：实际的页面切换流程（与 ExpandTo 分离，方便加 try/finally）</summary>
    private async Task DoExpandToAsync(string pageKey)
    {
        _currentPage = pageKey;

        // 更新页面标题
        PageTitle.Text = PageTitles.TryGetValue(pageKey, out var title) ? title : "任务岛";

        // V50 卡包式分栏：返回按钮始终隐藏（色轮和右侧内容区同时可见，无需返回）
        // · BackButton 保留 x:Name 是为了未来支持子页面（从应用内容进入二级页面时启用）
        if (BackButton != null)
        {
            BackButton.IsVisible = false;
        }

        // 同步色轮选中状态（避免循环触发：色轮选中 → ExpandTo → 色轮选中）
        Wheel.SelectByKey(pageKey);

        // 创建新页面内容
        var newPage = CreatePage(pageKey);

        // 如果已经在色轮模式，执行页面切换动画
        if (_currentState == NovaState.Wheel && ContentHost.Content is Control oldContent)
        {
            // 为旧页面播放退出动画（向左滑出 + 淡出）
            AnimatePageExit(oldContent);

            // 等待退出动画完成（300ms）后再切换到新页面
            await Task.Delay(300);

            // 旧页面已淡出，移除引用
            ContentHost.Content = null;
            await Task.Delay(50); // 短暂延迟确保旧页面已卸载
        }

        // 设置新页面内容
        ContentHost.Content = newPage;

        // 使用 Composition Animation 做页面切换 + 卡片入场动画
        // 延迟到 Render 优先级，确保控件已加入视觉树
        // Avalonia 11.1 使用 Dispatcher.UIThread.Post（12.0 为 Dispatcher.Post）
        Dispatcher.UIThread.Post(() =>
        {
            AnimatePageTransition(newPage);
            AnimateCardsStaggered(newPage);
        }, DispatcherPriority.Render);

        // 切换到侧边栏模式
        SwitchToState(NovaState.Wheel);

        Activate();
    }

    /// <summary>创建页面实例（V34：色轮 3 入口 + 工具箱内嵌 6 工具）</summary>
    private Control CreatePage(string pageKey)
    {
        return pageKey switch
        {
            // V34：色轮 3 入口
            "home" => CreateHomePage(),
            "tools" => CreateToolsHubPage(),
            "settings" => new SettingsView(),

            // V36：安全中心（功能二入口）
            "security" => new SecurityCenterView(),

            // V34：工具箱内嵌 6 工具（点击工具卡片后展开）
            "calculator" => new CalculatorView(),
            "translator" => new TranslatorView(),
            "monitor" => new SystemMonitorView(),
            "fence" => CreateFenceManagerPage(),
            "subisland" => CreateSubIslandPromptPage(),

            // V47：安全中心子功能直达（原 SecurityCenterView 内部导航，现平铺到蜂窝）
            "adblocker" => new AdBlockerSubView(),
            "diskcleanup" => new DiskCleanupSubView(),

            // V34 兼容：保留旧页面键
            "calendar" => new CalendarView(),
            "widgets" => new WidgetCenterView(),

            _ => CreateHomePage(),
        };
    }

    /// <summary>创建工具箱页面（6 宫格 + 点击展开具体工具）</summary>
    private Control CreateToolsHubPage()
    {
        var hub = new ToolsHubView();
        hub.ToolSelected += OnToolSelectedFromHub;
        return hub;
    }

    /// <summary>工具箱点击工具卡片：切换到对应工具页</summary>
    private void OnToolSelectedFromHub(string tag)
    {
        Console.WriteLine($"[MainWindow] 工具箱点击：{tag}");
        // AI 卡片特殊处理：直接打开 AI 输入框
        if (tag == "ai")
        {
            SwitchToState(NovaState.Input);
            return;
        }
        // 附属岛：弹出附属岛
        if (tag == "subisland")
        {
            _subIsland?.Show();
            return;
        }
        // 其他：直接显示对应工具
        ExpandTo(tag);
    }

    /// <summary>桌面分区管理页（V35 工具箱内嵌）</summary>
    private Control CreateFenceManagerPage()
    {
        // V35：不再使用占位提示，直接内嵌完整管理视图
        return new FenceManagerView();
    }

    /// <summary>附属岛提示页（V34 工具箱内嵌）</summary>
    private Control CreateSubIslandPromptPage()
    {
        return new Border
        {
            Background = Avalonia.Media.Brush.Parse("#1C1C1E"),
            Padding = new Avalonia.Thickness(20),
            Child = new StackPanel
            {
                Spacing = 12,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = "📎 附属岛",
                        FontSize = 20,
                        FontWeight = Avalonia.Media.FontWeight.Bold,
                        Foreground = Avalonia.Media.Brush.Parse("#FFFFFF"),
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    },
                    new TextBlock
                    {
                        Text = "直接把文件拖到主岛任何位置\n附属岛会自动出现在右侧\n\n右键文件可固定/打开/定位",
                        FontSize = 13,
                        Foreground = Avalonia.Media.Brush.Parse("#C7C7CC"),
                        TextAlignment = Avalonia.Media.TextAlignment.Center,
                        LineHeight = 22,
                    }
                }
            }
        };
    }

    // ══════════════════════════════════════════════════════════════
    //  Ctrl+K 输入框 + Nova AI 交互
    // ══════════════════════════════════════════════════════════════

    /// <summary>输入框键盘事件：Enter 发送，Esc 收起</summary>
    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            SendAiInput();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            SwitchToState(NovaState.Compact);
            e.Handled = true;
        }
    }

    /// <summary>发送按钮点击</summary>
    private void OnSendInput(object? sender, RoutedEventArgs e)
    {
        SendAiInput();
    }

    /// <summary>
    /// 发送 AI 输入消息（V37 iOS 27 风格）
    /// · V37 改造：从 Input 态直接切换到 Conversation 态
    /// · 由 NovaConversationView 接管消息列表 / 思考指示 / 工具卡片 / 流式文本
    /// · 输入框内容预填到 ConversationView，展开动画结束后自动发送
    /// </summary>
    private async void SendAiInput()
    {
        var text = AiInputBox.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return;

        AiInputBox.Text = "";

        // 切到 Conversation 态（NovaConversationView 接管一切）
        SwitchToState(NovaState.Conversation);

        // 展开动画 400ms + 50ms 缓冲后预填文字并自动发送（AI 功能已移除：ConversationView 控件已删除）
        try
        {
            await Task.Delay(450);
            // 防御：状态可能已切换
            if (_currentState != NovaState.Conversation) return;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SendAiInput] Conversation 态预填失败：{ex.Message}");
        }
    }

    /// <summary>结果态关闭按钮：收回到紧凑态</summary>
    private void OnResultClose(object? sender, RoutedEventArgs e)
    {
        SwitchToState(NovaState.Compact);
    }

    /// <summary>结果态输入框按键处理</summary>
    private void OnResultInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            SendResultInput();
            e.Handled = true;
        }
    }

    /// <summary>发送结果态输入</summary>
    private async void OnSendResultInput(object? sender, RoutedEventArgs e)
    {
        SendResultInput();
    }

    /// <summary>V39：判断用户输入是否为终止对话指令</summary>
    private static bool IsExitCommand(string text)
    {
        var lower = text.ToLowerInvariant();
        var exitWords = new[]
        {
            "退下", "停止", "再见", "拜拜", "关闭", "收起", "结束对话",
            "exit", "stop", "bye", "goodbye", "close", "quit"
        };
        return exitWords.Any(w => lower == w || lower.Contains(w));
    }

    /// <summary>发送结果态输入消息（二次输入）</summary>
    private async void SendResultInput()
    {
        var text = ResultInputBox.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return;

        ResultInputBox.Text = "";

        // V39：本地识别终止指令，直接收起
        if (IsExitCommand(text))
        {
            SwitchToState(NovaState.Compact);
            return;
        }

        SwitchToState(NovaState.Loading);

        try
        {
            // 注意：onChunk 回调传入的 chunk 已经是累计文本（非增量），直接使用即可
            var lastUiUpdate = DateTime.Now;
            var lastChunk = "";

            // AI 流式调用已移除（AiAssistantService 已下线），回复固定为占位
            var reply = "AI 功能已下线";
            ResultText.Text = reply;
            SwitchToState(NovaState.Result);
        }
        catch (Exception ex)
        {
            ResultText.Text = $"⚠️ 请求失败：{ex.Message}";
            SwitchToState(NovaState.Result);
        }
    }

    // ══════════════════════════════════════════════════════════════
    //  全局热键 Ctrl+K
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// V37 全局热键 Ctrl+K 触发：直接进入 Nova 对话态（iOS 27 风格）
    /// · 唤醒音效 + 屏幕跑马灯
    /// · 已在 Conversation 态再按一次 → 收起（回 Compact）
    /// · 其他态（Compact/Input/Loading/Result/VoiceActive/Wheel）→ 进入 Conversation
    /// </summary>
    /// <summary>全局 Ctrl+K 唤起 Nova（V42：从 ClipboardTranslationService 触发）</summary>
    public void OnGlobalCtrlK()
    {
        DiagLog.Write("[MainWindow] OnGlobalCtrlK 被调用");
        Dispatcher.UIThread.Post(() =>
        {
            if (_isCtrlKProcessing) return;
            _isCtrlKProcessing = true;
            try
            {
                DiagLog.Write($"[MainWindow] OnGlobalCtrlK UI 线程执行，当前状态={_currentState}");
                // 如果从隐藏态恢复，先回到正常位置
                if (_isHidden && _currentState == NovaState.Compact)
                {
                    _isHidden = false;
                    CompactMode.Opacity = 0.90;
                    PositionAtTopCenter();
                    UpdateSubIslandPosition();
                }

                // 确保窗口可见并前置，否则输入法无法attach到当前窗口
                Show();
                Activate();
                var hwnd = GetWindowHandle();
                if (hwnd != IntPtr.Zero)
                {
                    if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
                    SetForegroundWindow(hwnd);
                }

                // 已在 Conversation 态：再按一次 → 收起
                if (_currentState == NovaState.Conversation)
                {
                    SwitchToState(NovaState.Compact);
                    return;
                }

                // 播放唤醒音效已移除（WakeupSoundService 已下线）
                // 第一阶段：移除跑马灯动画，只保留极简唤醒（直接进入会话）
                SwitchToState(NovaState.Conversation);

                // 展开动画结束后聚焦输入框（AI 功能已移除：ConversationView 控件已删除）
            }
            finally
            {
                _isCtrlKProcessing = false;
            }
        });
    }

    // ══════════════════════════════════════════════════════════════
    //  全局键盘事件
    // ══════════════════════════════════════════════════════════════

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        // Esc：收起
        if (e.Key == Key.Escape)
        {
            if (_currentState != NovaState.Compact)
            {
                SwitchToState(NovaState.Compact);
                e.Handled = true;
            }
            return;
        }

        // 计算器键盘输入
        if (_currentState == NovaState.Wheel && ContentHost.Content is CalculatorView calcView)
        {
            HandleCalculatorKey(e, calcView.ViewModel);
        }
    }

    // ══════════════════════════════════════════════════════════════
    //  计算器键盘
    // ══════════════════════════════════════════════════════════════

    /// <summary>计算器键盘输入处理</summary>
    private void HandleCalculatorKey(KeyEventArgs e, CalculatorViewModel vm)
    {
        if (e.Key >= Key.D0 && e.Key <= Key.D9)
        {
            vm.InputCommand.Execute((e.Key - Key.D0).ToString());
            e.Handled = true;
            return;
        }
        if (e.Key >= Key.NumPad0 && e.Key <= Key.NumPad9)
        {
            vm.InputCommand.Execute((e.Key - Key.NumPad0).ToString());
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.OemPlus when e.KeyModifiers == KeyModifiers.Shift:
            case Key.Add:
                vm.InputCommand.Execute("+"); e.Handled = true; break;
            case Key.OemMinus:
            case Key.Subtract:
                vm.InputCommand.Execute("-"); e.Handled = true; break;
            case Key.D8 when e.KeyModifiers == KeyModifiers.Shift:
            case Key.Multiply:
                vm.InputCommand.Execute("×"); e.Handled = true; break;
            case Key.Oem2:
            case Key.Divide:
                vm.InputCommand.Execute("÷"); e.Handled = true; break;
            case Key.OemPeriod:
            case Key.Decimal:
                vm.InputCommand.Execute("."); e.Handled = true; break;
            case Key.OemOpenBrackets:
                vm.InputCommand.Execute("("); e.Handled = true; break;
            case Key.OemCloseBrackets:
                vm.InputCommand.Execute(")"); e.Handled = true; break;
            case Key.OemPlus:
            case Key.Enter:
                vm.EqualsCommand.Execute(null); e.Handled = true; break;
            case Key.Back:
                vm.BackspaceCommand.Execute(null); e.Handled = true; break;
            case Key.Escape:
                vm.ClearCommand.Execute(null); e.Handled = true; break;
        }
    }

    // ══════════════════════════════════════════════════════════════
    //  页面请求
    // ══════════════════════════════════════════════════════════════

    private void OnPageRequested(object? sender, PageRequestedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (e.PageKey == "__collapse__")
            {
                SwitchToState(NovaState.Compact);
                return;
            }
            ExpandTo(e.PageKey);
        });
    }

    // ══════════════════════════════════════════════════════════════
    //  失焦收起
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// V37 Conversation 态失焦延迟收起定时器
    /// · 用户在阅读历史消息时不立即收起，给 30 秒缓冲
    /// · 期间任何状态切换（SwitchToState）或窗口激活（OnWindowDeactivated 反向）都会取消定时器
    /// </summary>
    private DispatcherTimer? _conversationDeactivateTimer;

    /// <summary>V52.5：失焦收起守卫标志
    /// · Deactivated 时置 true，Activated 时置 false
    /// · Background Post lambda 内检查此标志，若已被 Activated 取消则跳过收起
    /// · 修复：清理垃圾时 shell 操作触发瞬时失焦，Background Post 被积压，
    ///   到 100% 后 await 让出线程时才执行 → 窗口回缩。此标志阻止过期 Post 触发收起</summary>
    private volatile bool _collapsePending;

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        _collapsePending = true;
        Dispatcher.UIThread.Post(() =>
        {
            // V52.5：若失焦后窗口已重新激活（IsActive），跳过这次过期收起
            // 修复：清理垃圾/回收站 shell 操作会瞬时触发 Deactivated → Activated，
            // 但 Background Post 被积压到后面才执行，此时窗口早已重新激活
            if (IsActive) return;
            if (!_collapsePending) return;

            // V37：Conversation 态下延迟 30 秒再收起（用户可能还在阅读）
            if (_currentState == NovaState.Conversation)
            {
                // 取消旧定时器（避免重复创建）
                _conversationDeactivateTimer?.Stop();
                _conversationDeactivateTimer = null;

                _conversationDeactivateTimer = new DispatcherTimer(DispatcherPriority.Background)
                {
                    Interval = TimeSpan.FromSeconds(30)
                };
                _conversationDeactivateTimer.Tick += (_, _) =>
                {
                    _conversationDeactivateTimer?.Stop();
                    _conversationDeactivateTimer = null;
                    // 30 秒后如果仍在 Conversation 态才收起
                    if (_currentState == NovaState.Conversation)
                        SwitchToState(NovaState.Compact);
                };
                _conversationDeactivateTimer.Start();
                return;
            }

            // 其他态：失焦时收回到紧凑态（加载态/结果态不收起，避免 AI 回复显示一半被关掉）
            if (_currentState != NovaState.Compact &&
                _currentState != NovaState.Loading &&
                _currentState != NovaState.Result)
                SwitchToState(NovaState.Compact);
        }, DispatcherPriority.Background);
    }

    /// <summary>V37：窗口激活时取消 Conversation 态失焦延迟收起定时器
    /// V52.5：同时取消 _collapsePending 标志，让 Deactivated 排队的 Background Post 失效</summary>
    private void OnWindowActivated(object? sender, EventArgs e)
    {
        // V52.5：取消待执行的收起（失焦后重新激活 → 用户还在窗口上，不应收起）
        _collapsePending = false;
        // 用户重新点击窗口 → 取消延迟收起（用户还想继续看）
        _conversationDeactivateTimer?.Stop();
        _conversationDeactivateTimer = null;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        // 注销全局热键
        // V42：不再 Dispose GlobalHotKeyService，由 ClipboardTranslationService 统一管理
        // GlobalHotKeyService.Instance.Dispose();
        StopLoadingAnimation();
        _subIsland?.Close();
        // V51.3：取消附属岛 ItemsChanged 订阅，避免内存泄漏和重复回调
        if (_onSubIslandItemsChanged != null)
            SubIslandService.Instance.ItemsChanged -= _onSubIslandItemsChanged;
        // 第一阶段：删除语音唤醒服务和跑马灯服务的清理调用
        // V15：停止 WPS 监控
        WpsMonitorService.Instance.Stop();
        // V32：停止周期置顶定时器
        StopTopmostEnforcer();
        // V37：停止 Conversation 态失焦延迟收起定时器
        _conversationDeactivateTimer?.Stop();
        _conversationDeactivateTimer = null;

    }


    // ══════════════════════════════════════════════════════════════
    //  位置管理
    // ══════════════════════════════════════════════════════════════

    /// <summary>窗口定位到屏幕顶部居中（带多屏/缩放保护）</summary>
    private void PositionAtTopCenter()
    {
        var screen = Screens.Primary;
        if (screen == null) return;

        // 处理多显示器缩放：使用屏幕的 WorkingArea 而非 Bounds，并做 round 避免半像素
        var workArea = screen.WorkingArea;
        int x = workArea.X + (int)Math.Max(8, (workArea.Width - Width) / 2);
        // 距屏幕顶部 12px（视觉上贴近屏幕边缘，但不贴边）
        int y = workArea.Y + 12;

        // 与当前差异 < 1px 时跳过，避免无谓的 set
        if (Math.Abs(Position.X - x) >= 1 || Math.Abs(Position.Y - y) >= 1)
        {
            Position = new PixelPoint(x, y);
        }
    }

    /// <summary>
    /// V51：更新附属岛位置（显示在主岛右侧，图标呈水平小圆圈排列）
    /// · 默认放在主岛右侧，间距 12px
    /// · 若超出屏幕右边界，则改到主岛左侧
    /// · 若超出屏幕下边界，则向上对齐
    /// </summary>
    private void UpdateSubIslandPosition()
    {
        if (_subIsland == null) return;

        var screen = Screens.Primary;
        var workArea = screen?.WorkingArea ?? default;
        int gap = 12;

        // 默认右侧
        int x = Position.X + (int)Width + gap;
        int y = Position.Y;

        // 右边界溢出则放左侧
        if (x + (int)_subIsland.Width > workArea.X + workArea.Width)
        {
            x = Position.X - (int)_subIsland.Width - gap;
        }

        // 下边界溢出则向上对齐
        if (y + (int)_subIsland.Height > workArea.Y + workArea.Height)
        {
            y = workArea.Y + workArea.Height - (int)_subIsland.Height - gap;
        }

        _subIsland.UpdatePosition(x, y);
    }

    // ══════════════════════════════════════════════════════════════
    //  拖拽接收
    // ══════════════════════════════════════════════════════════════

    private void OnMainDragEnter(object? sender, DragEventArgs e)
    {
        // 拖拽高亮：原 V10 通过改 BackgroundLayer 颜色实现，V9 切换到 AcrylicBorder 后不再修改（亚克力由系统 DWM 负责）
        e.DragEffects = DragDropEffects.Copy;
    }

    private void OnMainDragLeave(object? sender, DragEventArgs e)
    {
        ApplySettings();
    }

    private void OnMainDrop(object? sender, DragEventArgs e)
    {
        ApplySettings();
        // Avalonia 11.1 使用 e.Data.GetFileNames()（12.0 为 e.DataTransfer.TryGetFiles()）
        var files = e.Data.GetFileNames();
        if (files == null) return;
        foreach (var f in files)
            SubIslandService.Instance.AddDropped(f);
    }

    // ══════════════════════════════════════════════════════════════
    //  主页
    // ══════════════════════════════════════════════════════════════

    /// <summary>创建主页内容（纯黑 iOS 风格）</summary>
    private Control CreateHomePage()
    {
        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Brushes.Transparent,
            Padding = new Thickness(4, 4, 4, 4)
        };

        var panel = new StackPanel { Spacing = 10 };

        var accent = (IBrush)Application.Current!.FindResource("AccentBrush")!;
        var glassCard = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));

        // ── 快捷操作列表卡片：玻璃态 + 行式列表（替代圆点列表）──
        var shortcutCard = new Border
        {
            Background = glassCard,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10),
        };
        var shortcutPanel = new StackPanel { Spacing = 0 };

        shortcutPanel.Children.Add(new TextBlock
        {
            Text = "快捷操作",
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = accent,
            Margin = new Thickness(0, 0, 0, 6),
        });

        var shortcuts = new[]
        {
            ("点击时间", "展开 / 收起功能岛"),
            ("拖拽文件", "自动暂存到附属岛"),
            ("滚轮滑动", "旋转色轮切换功能"),
        };
        foreach (var (key, desc) in shortcuts)
        {
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                Margin = new Thickness(0, 4),
            };
            var keyBox = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF)),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = key,
                    FontSize = 10.5,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = Brushes.White,
                },
            };
            Grid.SetColumn(keyBox, 0);
            row.Children.Add(keyBox);
            var descText = new TextBlock
            {
                Text = desc,
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Color.FromRgb(0xC7, 0xC7, 0xCC)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0),
            };
            Grid.SetColumn(descText, 1);
            row.Children.Add(descText);
            shortcutPanel.Children.Add(row);
        }

        shortcutCard.Child = shortcutPanel;
        panel.Children.Add(shortcutCard);

        // ── 底部品牌签名：极简一行 ──
        panel.Children.Add(new TextBlock
        {
            Text = "Task Island · 灵动功能岛",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55)),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
        });

        scroll.Content = panel;
        return scroll;
    }

    // ══════════════════════════════════════════════════════════════
    //  设置应用
    // ══════════════════════════════════════════════════════════════

    /// <summary>应用设置到主窗口：动态更新玻璃态参数与壁纸层</summary>
    private void ApplySettings()
    {
        var s = SettingsService.Instance.Settings;

        // 同步更新任务岛内部玻璃背景画刷（让内容层背景也随滑块实时变化）
        AcrylicHelper.UpdateGlassBackgroundBrushes(s.AcrylicOpacity);

        // P0 修复：透明度滑块拖动时同步刷新 DWM Acrylic 参数
        // · 不重启 DWM，而是直接重新调用 DwmSetWindowAttribute/SET_WINDOW_COMPOSITION_ATTRIBUTE
        // · 这样滑块在 0.3~0.9 拖动时磨砂强度会同步变化
        ApplyNativeAcrylic();

        // 通知其他窗口（副岛、小组件、歌词等）刷新 AcrylicHelper 参数
        AcrylicHelper.RaiseChanged();

        TimeText.Foreground = s.IsDarkMode ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33));

        // 第一阶段：删除语音唤醒开关同步
        // VoiceWakeupService.Instance.IsEnabled = s.VoiceWakeupEnabled;
        // VoiceWakeupService.Instance.OnWakeupWordsChanged();

        // V15：同步 WPS 办公助手监控开关
        if (s.WpsOfficeAssistantEnabled && !WpsMonitorService.Instance.IsMonitoring)
            WpsMonitorService.Instance.Start();
        else if (!s.WpsOfficeAssistantEnabled && WpsMonitorService.Instance.IsMonitoring)
            WpsMonitorService.Instance.Stop();
    }

    // ══════════════════════════════════════════════════════════════
    //  V14 媒体播放检测
    // ══════════════════════════════════════════════════════════════

    /// <summary>媒体检测服务订阅</summary>
    private void InitMediaService()
    {
        MediaService.Instance.Initialize();
        MediaService.Instance.Changed += OnMediaChanged;
        MediaService.Instance.AlbumArtChanged += OnAlbumArtChanged;
        LyricsService.Instance.LyricsChanged += OnLyricsChanged;
    }

    /// <summary>歌词加载完成或当前行变化：刷新岛上歌词显示</summary>
    private void OnLyricsChanged()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (MediaService.Instance.IsPlaying)
                UpdateMusicLyricDisplay(MediaService.Instance.Title, MediaService.Instance.Artist);
        });
    }

    /// <summary>专辑封面变化：更新小药丸右侧封面图</summary>
    private void OnAlbumArtChanged(Bitmap? albumArt)
    {
        Dispatcher.UIThread.Post(() =>
        {
            MusicCoverImage.Source = albumArt;
        });
    }

    /// <summary>媒体状态变化：更新小药丸显示与岛上歌词</summary>
    private void OnMediaChanged(bool isPlaying, string title, string artist)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (isPlaying)
            {
                // 立即重置歌词服务并启动计时器，UI 先显示歌曲名
                LyricsService.Instance.ResetForNewSong(title, artist);
                StartLyricsTimer();
                UpdateMusicLyricDisplay(title, artist);

                // 异步加载歌词，加载完成后通过 LyricsChanged 事件刷新显示
                _ = Task.Run(async () => await LyricsService.Instance.LoadLyricsAsync(title, artist));

                // 音乐开始播放时阻止自动上升隐藏
                OnUserInteraction();
            }
            else
            {
                StopLyricsTimer();
                LyricsService.Instance.ResetForNewSong("", "");
            }

            // 仅在紧凑态下更新小药丸音乐条显示
            if (_currentState != NovaState.Compact) return;

            if (isPlaying)
            {
                MusicWave.IsPlaying = true;
                TimeText.IsVisible = false;
                UpdateMusicLyricDisplay(title, artist);
                // 入场动画：淡入 + 歌词滑入 + 心跳音波弹性放大
                _ = AnimateMusicBarAppearance(true);
            }
            else
            {
                MusicWave.IsPlaying = false;
                TimeText.IsVisible = true;
                // 退场动画：淡出 + 歌词上滑 + 心跳音波缩小
                _ = AnimateMusicBarAppearance(false);
            }

            // 平滑调整窗口宽度（音乐态更宽）
            AnimateSize(MediaService.Instance.IsPlaying ? CollapsedMusicWidth : CollapsedWidth, CollapsedHeight);
        });
    }

    // ═══════════════ 音乐条入场/退场动画 ═══════════════
    // · 入场：MusicBar 透明度 0→0.9（300ms），歌词从 +8px 滑入（300ms），心跳音波弹性放大 0.6→1.0（450ms）
    // · 退场：透明度 0.9→0（220ms），歌词上滑 6px（220ms），音波缩小 1.0→0.6（220ms）
    // · RenderTransform 提前初始化为单例，避免反复创建对象
    private TranslateTransform? _lyricTransform;
    private ScaleTransform? _waveScaleTransform;

    /// <summary>音乐条入场/退场动画（iOS 灵动岛风格）</summary>
    private async Task AnimateMusicBarAppearance(bool appearing)
    {
        // 首次调用时初始化 RenderTransform（不修改 XAML，纯代码注入）
        if (_lyricTransform == null)
        {
            _lyricTransform = new TranslateTransform { Y = 0 };
            MusicLyric.RenderTransform = _lyricTransform;
        }
        if (_waveScaleTransform == null)
        {
            _waveScaleTransform = new ScaleTransform(1.0, 1.0);
            MusicWave.RenderTransform = _waveScaleTransform;
        }

        if (appearing)
        {
            // 入场前重置状态
            MusicBar.Opacity = 0.0;
            _lyricTransform.Y = 8;
            _waveScaleTransform.ScaleX = 0.6;
            _waveScaleTransform.ScaleY = 0.6;
            MusicBar.IsVisible = true;

            // P0 修复：Win10 软渲染下动画时长延长（PerformanceManager 内部按档位缩放）
            //  · Win10 Standard：300ms → 450ms（避免丢帧）
            //  · Win10 Legacy：300ms → 600ms（最大降级）
            var fadeMs = PerformanceManager.ScaleDuration(TimeSpan.FromMilliseconds(300)).TotalMilliseconds;
            var slideMs = PerformanceManager.ScaleDuration(TimeSpan.FromMilliseconds(300)).TotalMilliseconds;
            var scaleMs = PerformanceManager.ScaleDuration(TimeSpan.FromMilliseconds(450)).TotalMilliseconds;

            // 三路动画并行：透明度淡入 + 歌词滑入 + 音波弹性放大
            var fadeTask = AnimationHelper.AnimateAsync(fadeMs, AnimationHelper.FadeEasing, t =>
                MusicBar.Opacity = AnimationHelper.Lerp(0.0, 0.90, t));
            var slideTask = AnimationHelper.AnimateAsync(slideMs, new CubicEaseOut(), t =>
                _lyricTransform.Y = AnimationHelper.Lerp(8.0, 0.0, t));
            var scaleTask = AnimationHelper.AnimateAsync(scaleMs, AnimationHelper.PopEasing, t =>
            {
                var s = AnimationHelper.Lerp(0.6, 1.0, t);
                _waveScaleTransform.ScaleX = s;
                _waveScaleTransform.ScaleY = s;
            });
            await Task.WhenAll(fadeTask, slideTask, scaleTask);
        }
        else
        {
            // 退场：先停掉波形
            MusicWave.IsPlaying = false;

            // P0 修复：退场动画时长也按档位缩放
            var fadeMs = PerformanceManager.ScaleDuration(TimeSpan.FromMilliseconds(220)).TotalMilliseconds;
            var slideMs = PerformanceManager.ScaleDuration(TimeSpan.FromMilliseconds(220)).TotalMilliseconds;
            var scaleMs = PerformanceManager.ScaleDuration(TimeSpan.FromMilliseconds(220)).TotalMilliseconds;

            var fadeTask = AnimationHelper.AnimateAsync(fadeMs, new CubicEaseIn(), t =>
                MusicBar.Opacity = AnimationHelper.Lerp(0.90, 0.0, t));
            var slideTask = AnimationHelper.AnimateAsync(slideMs, new CubicEaseIn(), t =>
                _lyricTransform.Y = AnimationHelper.Lerp(0.0, -6.0, t));
            var scaleTask = AnimationHelper.AnimateAsync(scaleMs, AnimationHelper.FadeEasing, t =>
            {
                var s = AnimationHelper.Lerp(1.0, 0.6, t);
                _waveScaleTransform.ScaleX = s;
                _waveScaleTransform.ScaleY = s;
            });
            await Task.WhenAll(fadeTask, slideTask, scaleTask);
            MusicBar.IsVisible = false;

            // 重置状态以便下次入场从初始位置开始
            _lyricTransform.Y = 8;
            _waveScaleTransform.ScaleX = 0.6;
            _waveScaleTransform.ScaleY = 0.6;
        }
    }

    private DispatcherTimer? _lyricsTimer;

    private void StartLyricsTimer()
    {
        if (_lyricsTimer != null) return;

        _lyricsTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _lyricsTimer.Tick += (_, _) =>
        {
            if (MediaService.Instance.IsPlaying)
            {
                UpdateMusicLyricDisplay(MediaService.Instance.Title, MediaService.Instance.Artist);
            }
        };
        _lyricsTimer.Start();
    }

    private void StopLyricsTimer()
    {
        _lyricsTimer?.Stop();
        _lyricsTimer = null;
    }

    private string _lastLyricText = "";
    private CancellationTokenSource? _lyricAnimCts;

    /// <summary>
    /// 同步刷新歌词显示（每 100ms 由 _lyricsTimer 触发）
    /// · 完全同步执行：避免 async/await 与定时器并发冲突
    /// · 仅当歌词文本实际变化时才触发淡入淡出动画（200ms 内完成，不阻塞下次刷新）
    /// · 使用 CancellationTokenSource 取消前一个未完成的动画，防止多动画叠加
    /// </summary>
    private void UpdateMusicLyricDisplay(string title, string artist)
    {
        // V5.4：根据 LyricsService 状态选择显示内容
        var lyricLine = LyricsService.Instance.GetCurrentLine();
        var hasLyrics = LyricsService.Instance.HasLyrics;
        var isLoading = LyricsService.Instance.IsLoading;
        var searchDone = LyricsService.Instance.SearchCompleted;

        string newText;
        if (!string.IsNullOrWhiteSpace(lyricLine))
        {
            newText = lyricLine;
        }
        else if (isLoading && !searchDone)
        {
            newText = "♪ 加载歌词中…";
        }
        else if (searchDone && !hasLyrics)
        {
            newText = !string.IsNullOrWhiteSpace(title)
                ? $"♪ {title}"
                : "♪ 正在播放";
        }
        else if (hasLyrics)
        {
            newText = !string.IsNullOrWhiteSpace(title)
                ? $"♪ {title}"
                : "♪ 正在播放";
        }
        else
        {
            newText = "—— 暂无歌词 ——";
        }

        if (newText == _lastLyricText) return;
        _lastLyricText = newText;

        // 取消上一次未完成的淡入淡出动画，防止多个动画并发执行
        _lyricAnimCts?.Cancel();
        _lyricAnimCts = new CancellationTokenSource();
        var ct = _lyricAnimCts.Token;

        // 启动一次轻量淡出→换文本→淡入（fire-and-forget，不阻塞定时器）
        _ = AnimateLyricChangeAsync(newText, ct);

        // V5.6：歌词文本变化时同步调整窗口宽度
        AdjustWindowWidthToLyric();
    }

    /// <summary>
    /// V5.6：歌词驱动的动态窗口宽度调整
    /// · 用 FormattedText 测量歌词文本的理想宽度
    /// · 窗口宽度 = 固定装饰 + 歌词宽度（限幅 220~520）
    /// · 调用 AnimateSize 平滑过渡
    /// </summary>
    private void AdjustWindowWidthToLyric()
    {
        try
        {
            var text = MusicLyric.Text ?? "";
            // 强制 MusicLyric 重新测量（基于当前文本和字号）
            MusicLyric.Measure(new Size(double.PositiveInfinity, MusicLyric.DesiredSize.Height));
            var idealTextWidth = Math.Max(MusicLyric.DesiredSize.Width, 60);

            // 固定装饰宽度：音波 22 + 边距 6 + 歌词边距 8 + 封面 28 + 边距 6 + MusicBar Padding 24 = 94
            const double fixedParts = 22 + 6 + 4 + 6 + 28 + 6 + 24;
            const double minWidth = 220;
            const double maxWidth = 520;
            var newWidth = Math.Clamp(idealTextWidth + fixedParts, minWidth, maxWidth);

            // 仅在宽度差异 > 4px 时才触发调整（避免抖动）
            if (Math.Abs(Width - newWidth) < 4) return;
            AnimateSize(newWidth, CollapsedHeight);
        }
        catch
        {
            // 测量失败时静默忽略
        }
    }

    /// <summary>轻量歌词切换动画（200ms 内完成，淡出 80ms + 淡入 120ms）</summary>
    private async Task AnimateLyricChangeAsync(string newText, CancellationToken ct)
    {
        try
        {
            await AnimationHelper.AnimateDoubleAsync(MusicLyric, TextBlock.OpacityProperty, 0.0, 80, AnimationHelper.FadeEasing, ct);
            if (ct.IsCancellationRequested) return;
            MusicLyric.Text = newText;
            await AnimationHelper.AnimateDoubleAsync(MusicLyric, TextBlock.OpacityProperty, 1.0, 120, AnimationHelper.FadeEasing, ct);
        }
        catch (OperationCanceledException)
        {
            // 被新歌词切换取消，忽略
        }
    }

    /// <summary>平滑调整窗口大小（SpringEasing 弹弹过渡）</summary>
    private async void AnimateSize(double toW, double toH)
    {
        if (Math.Abs(Width - toW) < 1 && Math.Abs(Height - toH) < 1) return;

        // V28 优化：预计算目标位置，动画中不重复查询屏幕/不更新子岛
        var screen = Screens.Primary;
        var workArea = screen?.WorkingArea ?? default;
        var fromW = Width;
        var fromH = Height;
        var fromX = (double)Position.X;
        var fromY = (double)Position.Y;
        var targetX = workArea.X + Math.Max(8, (workArea.Width - toW) / 2.0);
        var targetY = workArea.Y + 12;

        // V28：歌词宽度调整也使用 30fps，与展开动画一致
        await AnimationHelper.AnimateAsync(AnimationHelper.SizeDurationMs, AnimationHelper.SizeEasing, t =>
        {
            Width = AnimationHelper.Lerp(fromW, toW, t);
            Height = AnimationHelper.Lerp(fromH, toH, t);
            var x = (int)AnimationHelper.Lerp(fromX, targetX, t);
            var y = (int)AnimationHelper.Lerp(fromY, targetY, t);
            Position = new PixelPoint(x, y);
        }, intervalMs: 33);

        Width = toW;
        Height = toH;
        Position = new PixelPoint((int)targetX, (int)targetY);
        UpdateSubIslandPosition();
    }

    // ══════════════════════════════════════════════════════════════
    //  V14 空闲自动隐藏 + 智能避让
    // ══════════════════════════════════════════════════════════════

    private DispatcherTimer? _idleTimer;
    private DispatcherTimer? _mouseCheckTimer;
    private DateTime _lastInteractionTime = DateTime.UtcNow;
    private const int IdleHideSeconds = 8;         // 8 秒无操作自动隐藏（灵动岛节奏）
    private const int MouseProximityThreshold = 8; // 鼠标距离小药丸 8px 内才显示
    private bool _isHidden;                        // 当前是否处于隐藏态
    private double _normalY;                       // 正常位置 Y
    private double _hiddenY;                       // 隐藏位置 Y（屏幕顶端以上）

    // V14 鼠标位置（由 PointerMoved 事件更新）
    private Avalonia.Point _lastMousePos = new(-100, -100);

    /// <summary>初始化空闲隐藏 + 智能避让</summary>
    private void InitAutoHideAndAvoid()
    {
        // 记录任何鼠标/键盘交互时重置空闲计时
        this.AddHandler(PointerMovedEvent, OnPointerMovedForIdle);
        this.AddHandler(PointerPressedEvent, (_, _) => OnUserInteraction(), Avalonia.Interactivity.RoutingStrategies.Tunnel);
        this.AddHandler(KeyDownEvent, (_, _) => OnUserInteraction(), Avalonia.Interactivity.RoutingStrategies.Tunnel);

        // 空闲计时器：每 1 秒检查一次
        _idleTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _idleTimer.Tick += (_, _) => CheckIdleAndHide();
        _idleTimer.Start();

        // 鼠标位置检查：每 100ms 检测鼠标是否靠近小药丸
        _mouseCheckTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _mouseCheckTimer.Tick += (_, _) => CheckMouseProximity();
        _mouseCheckTimer.Start();
    }

    /// <summary>记录鼠标位置（用于智能避让）</summary>
    private void OnPointerMovedForIdle(object? sender, Avalonia.Input.PointerEventArgs e)
    {
        _lastMousePos = e.GetPosition(this);
        OnUserInteraction();
    }

    private void OnUserInteraction()
    {
        _lastInteractionTime = DateTime.UtcNow;
        if (_isHidden) ShowWindow();
    }

    /// <summary>空闲超时 → 隐藏窗口（向上滑出屏幕）</summary>
    private void CheckIdleAndHide()
    {
        // 仅在紧凑态隐藏（展开态不隐藏）
        if (_currentState != NovaState.Compact) return;

        // 音乐播放时暂停自动上升隐藏，确保用户能看到音乐条
        if (MediaService.Instance.IsPlaying)
        {
            if (_isHidden) ShowWindow();
            return;
        }

        var idle = (DateTime.UtcNow - _lastInteractionTime).TotalSeconds;
        if (idle >= IdleHideSeconds && !_isHidden)
        {
            HideWindow();
        }
    }

    /// <summary>智能避让：鼠标靠近小药丸时下降显示，移开后恢复隐藏</summary>
    private void CheckMouseProximity()
    {
        if (!_isHidden) return;

        // 鼠标在屏幕坐标的位置
        var pos = _lastMousePos;
        // 触发区域：pos.Y < 16（窗口顶部 16px 内）且 pos.X 在 0~Width 范围内
        if (pos.Y < 16 && pos.X >= 0 && pos.X <= Bounds.Width)
        {
            // 鼠标靠近 → 临时显示
            ShowWindow();
            _lastInteractionTime = DateTime.UtcNow; // 延后下次隐藏
        }
    }

    /// <summary>隐藏小药丸（向上滑出屏幕）</summary>
    private void HideWindow()
    {
        if (_isHidden) return;
        _isHidden = true;

        // V5.3：先确保位置已校准到屏幕顶部（避免启动时 _normalY 记录到错误位置）
        PositionAtTopCenter();
        _normalY = Position.Y;

        var screen = Screens.Primary;
        if (screen != null)
        {
            // 隐藏到屏幕顶端以上 60px
            _hiddenY = screen.Bounds.Y - Height + 12;
        }
        else
        {
            _hiddenY = _normalY - Height - 40;
        }
        // 上升动作使用更短的动画（220ms），避免拖沓感
        AnimatePosition(Position.X, _hiddenY, 220);
        // 隐藏后透明度降为 0.3（避免完全消失无法触发避让）
        CompactMode.Opacity = 0.30;
    }

    /// <summary>显示小药丸（向下滑回原位）</summary>
    private void ShowWindow()
    {
        if (!_isHidden) return;
        _isHidden = false;
        // 下降动作使用更短的动画（220ms），与上升对称
        AnimatePosition(Position.X, _normalY, 220);
        // 恢复原始透明度
        CompactMode.Opacity = 0.90;
    }

    /// <summary>平滑移动窗口（SpringEasing 弹弹滑动）</summary>
    /// <param name="durationMs">动画时长（毫秒），留空则使用全局默认值</param>
    private async void AnimatePosition(double toX, double toY, double? durationMs = null)
    {
        var fromX = Position.X;
        var fromY = Position.Y;
        var duration = durationMs ?? AnimationHelper.SlideDurationMs;

        // V28 优化：隐藏/显示时如果距离很小，直接瞬变，避免 220ms 动画产生"粘滞感"
        var dx = Math.Abs(toX - fromX);
        var dy = Math.Abs(toY - fromY);
        if (dx < 2 && dy < 2)
        {
            Position = new PixelPoint((int)toX, (int)toY);
            return;
        }

        await AnimationHelper.AnimateAsync(duration, AnimationHelper.SlideEasing, t =>
        {
            Position = new PixelPoint(
                (int)AnimationHelper.Lerp(fromX, toX, t),
                (int)AnimationHelper.Lerp(fromY, toY, t));
        });

        Position = new PixelPoint((int)toX, (int)toY);
    }

    // ══════════════════════════════════════════════════════════════
    //  语音唤醒（第一阶段：已删除）
    //  · 仅保留 Ctrl+K 全局热键唤醒
    //  · InitVoiceWakeup / OnVoiceWakeup / OnAudioLevelUpdated / OnDialogStateChanged 全部移除
    // ══════════════════════════════════════════════════════════════

    /// <summary>V15 新增：初始化 WPS 办公助手监控</summary>
    private void InitWpsMonitor()
    {
        var settings = SettingsService.Instance.Settings;
        if (settings.WpsOfficeAssistantEnabled)
        {
            WpsMonitorService.Instance.Start();
        }
    }

    #region Win32 IME 强制启用

    [DllImport("imm32.dll")]
    private static extern IntPtr ImmGetContext(IntPtr hWnd);

    [DllImport("imm32.dll")]
    private static extern bool ImmSetOpenStatus(IntPtr hIMC, bool fOpen);

    [DllImport("imm32.dll")]
    private static extern bool ImmAssociateContext(IntPtr hWnd, IntPtr hIMC);

    [DllImport("imm32.dll")]
    private static extern bool ImmReleaseContext(IntPtr hWnd, IntPtr hIMC);

    [DllImport("imm32.dll")]
    private static extern bool ImmSetCompositionWindow(IntPtr hIMC, ref COMPOSITIONFORM lpCompForm);

    [DllImport("imm32.dll")]
    private static extern bool ImmSetConversionStatus(IntPtr hIMC, uint fdwConversion, uint fdwSentence);

    [DllImport("imm32.dll")]
    private static extern bool ImmGetConversionStatus(IntPtr hIMC, out uint fdwConversion, out uint fdwSentence);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(IntPtr idAttach, IntPtr idAttachTo, bool fAttach);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetActiveWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    private const int SW_SHOWNORMAL = 1;
    private const int SW_RESTORE = 9;

    [StructLayout(LayoutKind.Sequential)]
    private struct COMPOSITIONFORM
    {
        public int dwStyle;
        public POINT ptCurrentPos;
        public RECT rcArea;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

    private const uint WM_IME_SETCONTEXT = 0x0281;
    private const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
    private const uint WM_ACTIVATE = 0x0006;

    // IME 转换模式常量
    private const uint IME_CMODE_NATIVE = 0x0001;
    private const uint IME_CMODE_CHINESE = IME_CMODE_NATIVE;
    private const uint IME_CMODE_FULLSHAPE = 0x0008;
    private const uint IME_SMODE_NONE = 0x0000;

    /// <summary>强制启用中文输入法（解决透明窗口 IME 锁定问题）</summary>
    private void ForceEnableIme()
    {
        try
        {
            var hwnd = GetWindowHandle();
            if (hwnd != IntPtr.Zero)
            {
                // 先把窗口拉到前台，输入法才会 attach 到本窗口
                var foregroundWindow = GetForegroundWindow();
                uint currentThreadId = GetCurrentThreadId();
                if (foregroundWindow != hwnd)
                {
                    uint foregroundThreadId = GetWindowThreadProcessId(foregroundWindow, out _);
                    AttachThreadInput((IntPtr)foregroundThreadId, (IntPtr)currentThreadId, true);
                    try
                    {
                        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
                        SetForegroundWindow(hwnd);
                        SetActiveWindow(hwnd);
                    }
                    finally
                    {
                        AttachThreadInput((IntPtr)foregroundThreadId, (IntPtr)currentThreadId, false);
                    }
                }

                PostMessage(hwnd, WM_ACTIVATE, (IntPtr)1, IntPtr.Zero);

                var hIMC = ImmGetContext(hwnd);
                if (hIMC != IntPtr.Zero)
                {
                    // 打开 IME
                    ImmSetOpenStatus(hIMC, true);
                    ImmAssociateContext(hwnd, hIMC);

                    // 强制切换到中文输入模式（保留已有转换模式，避免覆盖用户设置）
                    try
                    {
                        uint conversion = IME_CMODE_CHINESE | IME_CMODE_FULLSHAPE;
                        uint sentence = IME_SMODE_NONE;
                        ImmSetConversionStatus(hIMC, conversion, sentence);
                        Console.WriteLine($"[IME] 已切换到中文输入模式");
                    }
                    catch (Exception convEx)
                    {
                        Console.WriteLine($"[IME] 切换中文模式失败：{convEx.Message}");
                    }

                    // 设置输入法候选窗口位置
                    var inputPoint = AiInputBox.TranslatePoint(new Avalonia.Point(0, AiInputBox.Bounds.Height), this);
                    var compY = inputPoint?.Y ?? 0;
                    var compForm = new COMPOSITIONFORM
                    {
                        dwStyle = 0x0002,
                        ptCurrentPos = new POINT { X = 0, Y = (int)compY },
                        rcArea = new RECT { Left = 0, Top = 0, Right = 100, Bottom = 100 }
                    };
                    ImmSetCompositionWindow(hIMC, ref compForm);

                    PostMessage(hwnd, WM_IME_SETCONTEXT, (IntPtr)1, (IntPtr)1);
                    ImmReleaseContext(hwnd, hIMC);
                }

                Console.WriteLine($"[IME] 强制启用输入法成功，HWND: {hwnd}");
            }
            else
            {
                Console.WriteLine("[IME] 无法获取窗口句柄");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[IME] 强制启用输入法失败：{ex.Message}");
        }
    }

    private IntPtr GetWindowHandle()
    {
        try
        {
            var handle = this.TryGetPlatformHandle();
            if (handle != null)
                return handle.Handle;
        }
        catch { }
        
        try
        {
            var windowImpl = this.GetType().GetProperty("PlatformImpl")?.GetValue(this);
            if (windowImpl != null)
            {
                var handleProp = windowImpl.GetType().GetProperty("Handle");
                if (handleProp != null)
                    return (IntPtr)handleProp.GetValue(windowImpl);
            }
        }
        catch { }
        
        return IntPtr.Zero;
    }

    private void OnAiInputBoxGotFocus(object? sender, GotFocusEventArgs e)
    {
        ForceEnableIme();
        Dispatcher.UIThread.Post(() => ForceEnableIme(), DispatcherPriority.Background);
    }

    // ═══ V36：下载进度条事件处理（功能一收尾） ═══

    /// <summary>
    /// V36：下载事件回调 - 统一刷新下载进度条显示
    /// · 单下载 → 紧凑态显示完整进度条（替换时间）
    /// · 多下载 → 紧凑态显示"下载中 N 项"入口徽标
    /// · 无下载 → 隐藏下载条
    /// · 仅在 Compact 状态下显示，避免与其他模式冲突
    /// </summary>
    private void OnDownloadItemChanged(DownloadItem? item)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_currentState != NovaState.Compact) return;

            var activeCount = DownloadProgressService.Instance.ActiveCount;
            if (activeCount == 0)
            {
                _downloadBar.IsVisible = false;
                _downloadBar.Clear();
                // 恢复时间显示
                if (!MusicBar.IsVisible)
                    TimeText.IsVisible = true;
            }
            else if (activeCount == 1)
            {
                var primary = DownloadProgressService.Instance.GetPrimaryItem();
                if (primary != null)
                {
                    _downloadBar.Update(primary);
                    _downloadBar.IsVisible = true;
                    TimeText.IsVisible = false;
                }
            }
            else
            {
                _downloadBar.ShowListEntry(activeCount);
                _downloadBar.IsVisible = true;
                TimeText.IsVisible = false;
            }
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// V36：点击下载进度条 → 弹出多下载列表弹窗
    /// </summary>
    private void OnDownloadBarClicked()
    {
        try
        {
            // V36：Show() 改名为 ShowList 避免与基类 Window.Show() 冲突
            DownloadListPopupWindow.ShowList();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainWindow] 弹出下载列表失败：{ex.Message}");
        }
    }

    #endregion
}
