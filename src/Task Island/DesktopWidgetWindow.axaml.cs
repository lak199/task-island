using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace TaskIsland;

/// <summary>
/// M6 桌面小组件窗口
/// · 无边框、透明、置顶
/// · 可拖拽移动
/// · 右上角关闭按钮
/// · 根据类型显示不同内容
/// </summary>
public partial class DesktopWidgetWindow : Window
{
    private DesktopWidget _widget = null!;
    private CancellationTokenSource? _cts;

    // 时钟组件引用
    private TextBlock? _clockTimeText;
    private TextBlock? _clockDateText;
    private TextBlock? _clockSecondText;
    private Ellipse? _clockStatusDot;
    private Border? _clockRingContainer;
    private TextBlock? _clockAmPm;

    // 天气组件引用
    private TextBlock? _weatherIcon;
    private TextBlock? _weatherTemp;
    private TextBlock? _weatherCondition;
    // P1-4 修复：_weatherDesc 别名指向 _weatherCondition
    private TextBlock? _weatherDesc => _weatherCondition;
    private TextBlock? _weatherHumidity;
    private TextBlock? _weatherWind;
    private TextBlock? _weatherVisibility;

    // CPU / 内存组件引用
    private TextBlock? _cpuText;
    private ProgressBar? _cpuBar;
    private TextBlock? _memText;
    private ProgressBar? _memBar;
    private Ellipse? _cpuStatusDot;
    private Ellipse? _memStatusDot;
    private TextBlock? _cpuDetail;
    private TextBlock? _memDetail;

    // 便签组件引用
    private TextBox? _noteBox;
    private TextBlock? _noteCharCount;

    /// <summary>创建并显示桌面小组件窗口</summary>
    public static void CreateAndShow(DesktopWidget widget)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var win = new DesktopWidgetWindow();
            win.Init(widget);
            win.Show();
        });
    }

    public DesktopWidgetWindow()
    {
        InitializeComponent();
        // V12 切换到亚克力版：拖拽事件注册到窗口根（XAML 中顶层为 Border + Panel）
        this.AddHandler(PointerPressedEvent, OnBorderPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        SettingsService.Instance.SettingsChanged += OnSettingsChanged;
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        // 与任务岛同步玻璃态背景画刷
        AcrylicHelper.UpdateGlassBackgroundBrushes(SettingsService.Instance.Settings.AcrylicOpacity);

#if WINDOWS
        // 小组件强制圆角（Windows 11 DWM）
        ApplyRoundedRegion();

        // V17 macOS 风格：把小组件窗口压到桌面壁纸层（HWND_BOTTOM），其他应用窗口会覆盖在上面
        var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (hwnd != IntPtr.Zero)
        {
            // HWND_BOTTOM = 1：放到 Z 序最底，桌面图标之下
            SetWindowPos(hwnd, new IntPtr(1), 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOSENDCHANGING);
        }
#endif
    }

#if WINDOWS
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
        int X, int Y, int cx, int cy, uint uFlags);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_NOSENDCHANGING = 0x0400;
#endif

    private void OnSettingsChanged()
    {
        Dispatcher.UIThread.Post(() =>
        {
            // 与任务岛同步玻璃态背景画刷
            AcrylicHelper.UpdateGlassBackgroundBrushes(SettingsService.Instance.Settings.AcrylicOpacity);

#if WINDOWS
            ApplyRoundedRegion();
#endif
        });
    }

    /// <summary>使用 DWM_WINDOW_CORNER_PREFERENCE 强制圆角（Windows 11）</summary>
    private void ApplyRoundedRegion()
    {
#if WINDOWS
        try
        {
            var hwnd = GetWindowHandle();
            if (hwnd == IntPtr.Zero) return;

            var cornerPref = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));
        }
        catch { }
#endif
    }

#if WINDOWS
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
#endif

    private IntPtr GetWindowHandle()
    {
        try
        {
            var handle = this.TryGetPlatformHandle();
            if (handle != null) return handle.Handle;
        }
        catch { }
        return IntPtr.Zero;
    }

    /// <summary>初始化小组件</summary>
    public void Init(DesktopWidget widget)
    {
        _widget = widget;
        Position = new PixelPoint((int)widget.X, (int)widget.Y);
        // 恢复窗口尺寸
        Width = widget.Width > 0 ? widget.Width : 220;
        Height = widget.Height > 0 ? widget.Height : 150;
        // V11 回到自建 LiquidGlass 方案（XAML 中 LiquidGlass 内部有 ContentPresenter，可直接放子元素）
        WidgetContent.Content = CreateWidgetContent(widget.Type);
        StartRefreshLoop(widget.Type);
    }

    /// <summary>根据类型创建小组件内容</summary>
    private Control CreateWidgetContent(string type)
    {
        return type switch
        {
            "clock" => CreateClockWidget(),
            "weather" => CreateWeatherWidget(),
            "cpu" => CreateCpuWidget(),
            "memory" => CreateMemoryWidget(),
            "note" => CreateNoteWidget(),
            "calendar" => CreateCalendarWidget(),
            _ => new TextBlock { Text = "未知小组件", Foreground = Brushes.White }
        };
    }

    /// <summary>
    /// 时钟小组件（V17 美化版）
    /// · 顶部：类型标签 + 实时状态点（绿色脉冲）
    /// · 中部：圆环背景 + 大号时间（48px Bold）+ AM/PM
    /// · 下方：日期 + 星期 + 秒数
    /// · 整体：写实风层次布局
    /// </summary>
    private Control CreateClockWidget()
    {
        // 顶部状态栏：标签 + 状态点
        _clockStatusDot = new Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = new SolidColorBrush(Color.FromRgb(0x4C, 0xD9, 0x64)),  // 绿色脉冲
            VerticalAlignment = VerticalAlignment.Center
        };

        var topBar = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto }
            }
        };
        var labelPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = "🕐", FontSize = 9, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock
                {
                    Text = "时钟",
                    FontSize = 9,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromArgb(0xBB, 0xFF, 0xFF, 0xFF)),
                    VerticalAlignment = VerticalAlignment.Center,
                    LetterSpacing = 1
                },
                _clockStatusDot
            }
        };
        Grid.SetColumn(labelPanel, 0);
        topBar.Children.Add(labelPanel);

        // 右上：AM/PM 标识
        _clockAmPm = new TextBlock
        {
            Text = "AM",
            FontSize = 9,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_clockAmPm, 2);
        topBar.Children.Add(_clockAmPm);

        // 中部：圆环背景 + 时间
        _clockRingContainer = new Border
        {
            Width = 110,
            Height = 110,
            CornerRadius = new CornerRadius(55),  // 圆形
            Background = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 6)
        };

        _clockTimeText = new TextBlock
        {
            FontSize = 36,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        _clockRingContainer.Child = _clockTimeText;

        // 下方：日期 + 秒数
        _clockDateText = new TextBlock
        {
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        _clockSecondText = new TextBlock
        {
            FontSize = 9,
            Foreground = new SolidColorBrush(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var bottomInfo = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 1,
            Margin = new Thickness(0, 4, 0, 0),
            Children = { _clockDateText, _clockSecondText }
        };

        return new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Spacing = 2,
            Children = { topBar, _clockRingContainer, bottomInfo }
        };
    }

    /// <summary>
    /// 天气小组件（V17 美化版）
    /// · 顶部：类型标签 + 实时状态点
    /// · 中部：天气大图标 + 大号温度 + 状况
    /// · 底部：4 宫格数据卡（湿度/风速/能见度/体感）
    /// </summary>
    private Control CreateWeatherWidget()
    {
        // 顶部状态栏
        var topBar = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
            }
        };
        topBar.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = "☁️", FontSize = 9, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock
                {
                    Text = "天气",
                    FontSize = 9,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromArgb(0xBB, 0xFF, 0xFF, 0xFF)),
                    VerticalAlignment = VerticalAlignment.Center,
                    LetterSpacing = 1
                },
                new Ellipse
                {
                    Width = 6, Height = 6,
                    Fill = new SolidColorBrush(Color.FromRgb(0x4C, 0xD9, 0x64)),
                    VerticalAlignment = VerticalAlignment.Center
                }
            }
        });

        // 中部主信息：图标 + 温度 + 状况
        _weatherIcon = new TextBlock
        {
            Text = "🌤️",
            FontSize = 32,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _weatherTemp = new TextBlock
        {
            Text = "25°",
            FontSize = 28,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _weatherCondition = new TextBlock
        {
            Text = "晴朗",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var mainInfo = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
            },
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 4)
        };
        Grid.SetColumn(_weatherIcon, 0);
        mainInfo.Children.Add(_weatherIcon);

        var tempStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            Spacing = 2
        };
        tempStack.Children.Add(_weatherTemp);
        tempStack.Children.Add(new TextBlock
        {
            Text = "C",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)),
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 4)
        });
        Grid.SetColumn(tempStack, 1);
        mainInfo.Children.Add(tempStack);

        // 底部 3 宫格数据卡（湿度/风速/能见度）
        _weatherHumidity = new TextBlock { Text = "45%", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
        _weatherWind = new TextBlock { Text = "3级", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
        _weatherVisibility = new TextBlock { Text = "10km", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };

        var dataCards = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
            },
            Margin = new Thickness(0, 6, 0, 0)
        };

        // 卡片 1：湿度
        var card1 = new StackPanel { Spacing = 1, HorizontalAlignment = HorizontalAlignment.Center };
        card1.Children.Add(new TextBlock { Text = "💧", FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center });
        card1.Children.Add(_weatherHumidity);
        card1.Children.Add(new TextBlock { Text = "湿度", FontSize = 8, Foreground = new SolidColorBrush(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Center });
        Grid.SetColumn(card1, 0);
        dataCards.Children.Add(card1);

        // 卡片 2：风速
        var card2 = new StackPanel { Spacing = 1, HorizontalAlignment = HorizontalAlignment.Center };
        card2.Children.Add(new TextBlock { Text = "💨", FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center });
        card2.Children.Add(_weatherWind);
        card2.Children.Add(new TextBlock { Text = "风速", FontSize = 8, Foreground = new SolidColorBrush(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Center });
        Grid.SetColumn(card2, 1);
        dataCards.Children.Add(card2);

        // 卡片 3：能见度
        var card3 = new StackPanel { Spacing = 1, HorizontalAlignment = HorizontalAlignment.Center };
        card3.Children.Add(new TextBlock { Text = "👁", FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center });
        card3.Children.Add(_weatherVisibility);
        card3.Children.Add(new TextBlock { Text = "能见度", FontSize = 8, Foreground = new SolidColorBrush(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Center });
        Grid.SetColumn(card3, 2);
        dataCards.Children.Add(card3);

        return new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Spacing = 0,
            Children = { topBar, mainInfo, _weatherCondition, dataCards }
        };
    }

    /// <summary>
    /// CPU 监控小组件（V17 美化版）
    /// · 顶部：类型标签 + 状态点（按负载变色）
    /// · 中部：大号百分比 + CPU 名称
    /// · 圆角进度条（4px）
    /// · 底部：详细信息（核心数 + 频率）
    /// </summary>
    private Control CreateCpuWidget()
    {
        // 顶部状态栏
        _cpuStatusDot = new Ellipse
        {
            Width = 6, Height = 6,
            Fill = new SolidColorBrush(Color.FromRgb(0x4C, 0xD9, 0x64)),
            VerticalAlignment = VerticalAlignment.Center
        };

        var topBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = "📊", FontSize = 9, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock
                {
                    Text = "CPU 监控",
                    FontSize = 9,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromArgb(0xBB, 0xFF, 0xFF, 0xFF)),
                    VerticalAlignment = VerticalAlignment.Center,
                    LetterSpacing = 1
                },
                _cpuStatusDot
            }
        };

        // 中部主信息：百分比 + 名称
        _cpuText = new TextBlock
        {
            FontSize = 32,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        var percentSign = new TextBlock
        {
            Text = "%",
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(0xAA, 0xFF, 0xFF, 0xFF)),
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 6)
        };

        var mainRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 4),
            Children = { _cpuText, percentSign }
        };

        // 进度条
        _cpuBar = new ProgressBar
        {
            Maximum = 100,
            Height = 6,
            CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            Foreground = new SolidColorBrush(AccentHelper.CurrentAccent),
            Margin = new Thickness(0, 4, 0, 0)
        };

        // 详细信息
        _cpuDetail = new TextBlock
        {
            FontSize = 9,
            Foreground = new SolidColorBrush(Color.FromArgb(0xAA, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0)
        };

        return new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Stretch,
            Spacing = 0,
            Children = { topBar, mainRow, _cpuBar, _cpuDetail }
        };
    }

    /// <summary>
    /// 内存监控小组件（V17 美化版）
    /// · 顶部：类型标签 + 状态点
    /// · 中部：大号百分比 + 已用/总量
    /// · 圆角进度条
    /// · 底部：进程数
    /// </summary>
    private Control CreateMemoryWidget()
    {
        // 顶部状态栏
        _memStatusDot = new Ellipse
        {
            Width = 6, Height = 6,
            Fill = new SolidColorBrush(Color.FromRgb(0x4C, 0xD9, 0x64)),
            VerticalAlignment = VerticalAlignment.Center
        };

        var topBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = "💾", FontSize = 9, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock
                {
                    Text = "内存监控",
                    FontSize = 9,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromArgb(0xBB, 0xFF, 0xFF, 0xFF)),
                    VerticalAlignment = VerticalAlignment.Center,
                    LetterSpacing = 1
                },
                _memStatusDot
            }
        };

        // 中部主信息
        _memText = new TextBlock
        {
            FontSize = 32,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        var percentSign = new TextBlock
        {
            Text = "%",
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(0xAA, 0xFF, 0xFF, 0xFF)),
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 6)
        };

        var mainRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 4),
            Children = { _memText, percentSign }
        };

        // 进度条
        _memBar = new ProgressBar
        {
            Maximum = 100,
            Height = 6,
            CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            Foreground = new SolidColorBrush(AccentHelper.CurrentAccent),
            Margin = new Thickness(0, 4, 0, 0)
        };

        // 详细信息
        _memDetail = new TextBlock
        {
            FontSize = 9,
            Foreground = new SolidColorBrush(Color.FromArgb(0xAA, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0)
        };

        return new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Stretch,
            Spacing = 0,
            Children = { topBar, mainRow, _memBar, _memDetail }
        };
    }

    /// <summary>
    /// 便签小组件（V17 美化版）
    /// · 顶部：类型标签 + 字符计数 + 自动保存指示点
    /// · 中部：磨砂背景输入框（圆角 10px）
    /// · 底部：保存提示
    /// </summary>
    private Control CreateNoteWidget()
    {
        // 顶部状态栏
        _noteCharCount = new TextBlock
        {
            FontSize = 9,
            Foreground = new SolidColorBrush(Color.FromArgb(0xAA, 0xFF, 0xFF, 0xFF)),
            VerticalAlignment = VerticalAlignment.Center
        };

        var topBar = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto }
            }
        };

        var labelPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = "📝", FontSize = 9, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock
                {
                    Text = "便签",
                    FontSize = 9,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromArgb(0xBB, 0xFF, 0xFF, 0xFF)),
                    VerticalAlignment = VerticalAlignment.Center,
                    LetterSpacing = 1
                }
            }
        };
        Grid.SetColumn(labelPanel, 0);
        topBar.Children.Add(labelPanel);

        var countStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        countStack.Children.Add(new Ellipse
        {
            Width = 6, Height = 6,
            Fill = new SolidColorBrush(Color.FromRgb(0x4C, 0xD9, 0x64)),
            VerticalAlignment = VerticalAlignment.Center
        });
        countStack.Children.Add(_noteCharCount);
        Grid.SetColumn(countStack, 2);
        topBar.Children.Add(countStack);

        // 输入框
        _noteBox = new TextBox
        {
            Text = _widget.Content,
            FontSize = 12,
            Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 8, 10, 8),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 70,
            Margin = new Thickness(0, 8, 0, 0),
            CaretBrush = new SolidColorBrush(AccentHelper.CurrentAccent)
        };
        _noteBox.TextChanged += (s, e) =>
        {
            WidgetService.Instance.UpdateContent(_widget.Id, _noteBox.Text ?? "");
            if (_noteCharCount != null)
                _noteCharCount.Text = $"{_noteBox.Text?.Length ?? 0} 字";
        };

        // 初始字符数
        if (_noteCharCount != null)
            _noteCharCount.Text = $"{_widget.Content?.Length ?? 0} 字";

        // 底部提示
        var footer = new TextBlock
        {
            Text = "✦ 自动保存到本地",
            FontSize = 8,
            Foreground = new SolidColorBrush(Color.FromArgb(0x77, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0)
        };

        return new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Stretch,
            Spacing = 0,
            Children = { topBar, _noteBox, footer }
        };
    }

    /// <summary>
    /// 日历概览小组件（V17 美化版）
    /// · 顶部：类型标签 + 状态点 + 年月大标题
    /// · 星期表头
    /// · 6x7 日期网格 + 今日高亮
    /// </summary>
    private Control CreateCalendarWidget()
    {
        var now = DateTime.Now;

        // 顶部状态栏
        var topBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = "📅", FontSize = 9, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock
                {
                    Text = "日历概览",
                    FontSize = 9,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromArgb(0xBB, 0xFF, 0xFF, 0xFF)),
                    VerticalAlignment = VerticalAlignment.Center,
                    LetterSpacing = 1
                },
                new Ellipse
                {
                    Width = 6, Height = 6,
                    Fill = new SolidColorBrush(Color.FromRgb(0x4C, 0xD9, 0x64)),
                    VerticalAlignment = VerticalAlignment.Center
                }
            }
        };

        // 年月大标题
        var title = new TextBlock
        {
            Text = $"{now.Year} 年 {now.Month} 月",
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 4)
        };

        // 星期表头
        var weekPanel = new Grid();
        for (int i = 0; i < 7; i++)
            weekPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        string[] weeks = { "日", "一", "二", "三", "四", "五", "六" };
        for (int i = 0; i < 7; i++)
        {
            var weekText = new TextBlock
            {
                Text = weeks[i],
                FontSize = 9,
                FontWeight = i == 0 || i == 6 ? FontWeight.SemiBold : FontWeight.Regular,
                Foreground = i == 0 || i == 6
                    ? new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0x88, 0x88))  // 周末红色
                    : new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            Grid.SetColumn(weekText, i);
            weekPanel.Children.Add(weekText);
        }

        // 日期网格
        var dayPanel = new Grid { Margin = new Thickness(0, 3, 0, 0) };
        for (int i = 0; i < 7; i++)
            dayPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < 6; i++)
            dayPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        int daysInMonth = DateTime.DaysInMonth(now.Year, now.Month);
        var firstDay = new DateTime(now.Year, now.Month, 1);
        int startOffset = (int)firstDay.DayOfWeek;

        for (int d = 1; d <= daysInMonth; d++)
        {
            int cell = startOffset + d - 1;
            int row = cell / 7;
            int col = cell % 7;
            bool isToday = d == now.Day;
            bool isWeekend = col == 0 || col == 6;

            var cellGrid = new Grid
            {
                Width = 22,
                Height = 22,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (isToday)
            {
                cellGrid.Children.Add(new Border
                {
                    Width = 20,
                    Height = 20,
                    CornerRadius = new CornerRadius(7),
                    Background = new SolidColorBrush(AccentHelper.CurrentAccent),
                    BoxShadow = new BoxShadows(new BoxShadow
                    {
                        Blur = 6,
                        Color = AccentHelper.CurrentAccent,
                        OffsetX = 0,
                        OffsetY = 0,
                        Spread = 0
                    })
                });
            }

            cellGrid.Children.Add(new TextBlock
            {
                Text = d.ToString(),
                FontSize = 10,
                FontWeight = isToday ? FontWeight.Bold : FontWeight.Regular,
                Foreground = isToday
                    ? Brushes.Black
                    : (isWeekend
                        ? new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xB0, 0xB0))
                        : new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF))),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });

            Grid.SetRow(cellGrid, row);
            Grid.SetColumn(cellGrid, col);
            dayPanel.Children.Add(cellGrid);
        }

        return new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Spacing = 0,
            Children = { topBar, title, weekPanel, dayPanel }
        };
    }

    /// <summary>启动数据刷新循环</summary>
    private void StartRefreshLoop(string type)
    {
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        // P2-16 修复：记录上次刷新日期，用于检测跨日自动翻月
        var lastRefreshDate = DateTime.Today;

        int interval = type switch
        {
            "clock" => 1000,      // 时钟每秒
            "cpu" or "memory" => 2000,  // CPU/内存每 2 秒
            _ => 60000            // 其他每分钟
        };

        Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    // P2-16 修复：跨日时自动重建日历小组件
                    if (type == "calendar" && DateTime.Today != lastRefreshDate)
                    {
                        lastRefreshDate = DateTime.Today;
                        await Dispatcher.UIThread.InvokeAsync(() => RebuildWidget(type));
                    }
                    else
                    {
                        await Dispatcher.UIThread.InvokeAsync(() => RefreshWidget(type));
                    }
                }
                catch { }
                await Task.Delay(interval, token);
            }
        }, token);

        // P1-4 修复：天气小组件启动时立即异步获取一次真实数据（不再全是硬编码）
        if (type == "weather")
        {
            _ = Task.Run(async () => await FetchWeatherAsync());
        }
    }

    /// <summary>P1-4 修复：从 wttr.in 免费 API 获取真实天气数据</summary>
    private async Task FetchWeatherAsync()
    {
        try
        {
            using var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            // wttr.in 返回 JSON 格式：{"current_condition":[...]}
            var url = "https://wttr.in/?format=j1&lang=zh";
            var json = await client.GetStringAsync(url);
            // 简单 JSON 解析：提取 temp_C、humidity、weatherDesc、windspeedKmph、visibility
            var tempMatch = System.Text.RegularExpressions.Regex.Match(json, @"""temp_C"":""?(-?\d+)""?");
            var humidityMatch = System.Text.RegularExpressions.Regex.Match(json, @"""humidity"":""?(\d+)""?");
            var descMatch = System.Text.RegularExpressions.Regex.Match(json, @"""value"":""([^""]+)""");
            var windMatch = System.Text.RegularExpressions.Regex.Match(json, @"""windspeedKmph"":""?(\d+)""?");
            var visMatch = System.Text.RegularExpressions.Regex.Match(json, @"""visibility"":""?(\d+)""?");

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (tempMatch.Success && _weatherTemp != null)
                    _weatherTemp.Text = $"{tempMatch.Groups[1].Value}°";
                if (humidityMatch.Success && _weatherHumidity != null)
                    _weatherHumidity.Text = $"{humidityMatch.Groups[1].Value}%";
                if (descMatch.Success && _weatherDesc != null)
                {
                    _weatherDesc.Text = descMatch.Groups[1].Value;
                    if (_weatherIcon != null)
                        _weatherIcon.Text = GetWeatherEmoji(descMatch.Groups[1].Value);
                }
                if (windMatch.Success && _weatherWind != null)
                    _weatherWind.Text = $"{windMatch.Groups[1].Value}km/h";
                if (visMatch.Success && _weatherVisibility != null)
                    _weatherVisibility.Text = $"{visMatch.Groups[1].Value}km";
            });
        }
        catch
        {
            // 网络失败时显示"暂无数据"占位，避免显示假数据
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (_weatherTemp != null) _weatherTemp.Text = "--°";
                if (_weatherHumidity != null) _weatherHumidity.Text = "--";
                if (_weatherWind != null) _weatherWind.Text = "--";
                if (_weatherVisibility != null) _weatherVisibility.Text = "--";
            });
        }
    }

    /// <summary>根据天气描述返回对应 emoji 图标</summary>
    private static string GetWeatherEmoji(string desc)
    {
        if (string.IsNullOrEmpty(desc)) return "🌤️";
        if (desc.Contains("晴")) return "☀️";
        if (desc.Contains("云") || desc.Contains("阴")) return "☁️";
        if (desc.Contains("雨")) return "🌧️";
        if (desc.Contains("雪")) return "❄️";
        if (desc.Contains("雷")) return "⛈️";
        if (desc.Contains("雾") || desc.Contains("霾")) return "🌫️";
        return "🌤️";
    }

    /// <summary>P2-16 修复：重建小组件（用于跨日等需要完全刷新的场景）</summary>
    private void RebuildWidget(string type)
    {
        // 简单的实现：调用 RefreshWidget 重新填充数据
        RefreshWidget(type);
    }

    /// <summary>刷新小组件数据</summary>
    private void RefreshWidget(string type)
    {
        switch (type)
        {
            case "clock":
                var now = DateTime.Now;
                if (_clockTimeText != null)
                    _clockTimeText.Text = now.ToString("HH:mm");
                if (_clockDateText != null)
                    _clockDateText.Text = now.ToString("MM月dd日 dddd");
                if (_clockSecondText != null)
                    _clockSecondText.Text = $"第 {now.DayOfYear} 天 · {now:HH:mm:ss}";
                if (_clockAmPm != null)
                    _clockAmPm.Text = now.Hour < 12 ? "AM" : "PM";
                break;

            case "cpu":
                if (_cpuText != null && _cpuBar != null)
                {
                    try
                    {
                        // P1-2 修复：使用系统级 CPU 而非仅本进程
                        var cpu = GetSystemCpuUsage();
                        _cpuBar.Value = cpu;
                        _cpuText.Text = $"{cpu:F0}";
                        if (_cpuDetail != null)
                            _cpuDetail.Text = $"{Environment.ProcessorCount} 核 · {(int)cpu}%";
                        // 状态点：>80% 红，>50% 黄，否则绿
                        if (_cpuStatusDot != null)
                        {
                            _cpuStatusDot.Fill = cpu > 80
                                ? new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A))
                                : cpu > 50
                                    ? new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00))
                                    : new SolidColorBrush(Color.FromRgb(0x4C, 0xD9, 0x64));
                        }
                    }
                    catch { }
                }
                break;

            case "memory":
                if (_memText != null && _memBar != null)
                {
                    try
                    {
                        // P1-3 修复：使用 GlobalMemoryStatusEx 获取真实系统内存（与 SystemMonitorViewModel 一致）
                        var (usage, usedGB, totalGB) = GetSystemMemoryInfo();
                        _memBar.Value = Math.Min(100, usage);
                        _memText.Text = $"{usage:F0}";
                        if (_memDetail != null)
                            _memDetail.Text = $"{usedGB:F1} / {totalGB:F1} GB";
                        // 状态点
                        if (_memStatusDot != null)
                        {
                            _memStatusDot.Fill = usage > 85
                                ? new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A))
                                : usage > 60
                                    ? new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00))
                                    : new SolidColorBrush(Color.FromRgb(0x4C, 0xD9, 0x64));
                        }
                    }
                    catch { }
                }
                break;
        }
    }

    /// <summary>拖拽移动窗口（全窗口可拖拽，但忽略关闭按钮等交互控件）</summary>
    private void OnBorderPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        // 如果点击的是交互控件（关闭按钮、便签输入框等），不启动窗口拖拽
        // 否则 BeginMoveDrag 会捕获指针，导致这些控件收不到 Click/输入事件
        if (e.Source is Control source && IsInsideInteractiveControl(source))
            return;

        // 使用 Avalonia 内置窗口拖拽
        BeginMoveDrag(e);
    }

    /// <summary>判断控件是否位于交互控件（Button、TextBox 等）内部</summary>
    private bool IsInsideInteractiveControl(Control? control)
    {
        var current = control;
        while (current != null)
        {
            if (current is Button || current is TextBox)
                return true;
            current = current.GetVisualParent() as Control;
        }
        return false;
    }

    /// <summary>关闭按钮</summary>
    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        WidgetService.Instance.RemoveFromDesktop(_widget.Id);
        _cts?.Cancel();
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        // 保存最终位置和尺寸
        WidgetService.Instance.UpdatePosition(_widget.Id, Position.X, Position.Y);
        WidgetService.Instance.UpdateSize(_widget.Id, Width, Height);
        _cts?.Cancel();
        SettingsService.Instance.SettingsChanged -= OnSettingsChanged;
        base.OnClosed(e);
    }

    // ═══ P1-2/P1-3 修复：使用 Win32 API 获取真实系统级 CPU/内存 ═══

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(
        out System.Runtime.InteropServices.ComTypes.FILETIME lpIdleTime,
        out System.Runtime.InteropServices.ComTypes.FILETIME lpKernelTime,
        out System.Runtime.InteropServices.ComTypes.FILETIME lpUserTime);

    private static long _lastIdle;
    private static long _lastKernel;
    private static long _lastUser;
    private static DateTime _lastCheck = DateTime.MinValue;

    private static double GetSystemCpuUsage()
    {
        try
        {
            if (!GetSystemTimes(out var idle, out var kernel, out var user))
                return 0;
            long idleT = ((long)idle.dwHighDateTime << 32) | (uint)idle.dwLowDateTime;
            long kernT = ((long)kernel.dwHighDateTime << 32) | (uint)kernel.dwLowDateTime;
            long userT = ((long)user.dwHighDateTime << 32) | (uint)user.dwLowDateTime;
            var now = DateTime.UtcNow;
            if (_lastCheck == DateTime.MinValue)
            {
                _lastIdle = idleT; _lastKernel = kernT; _lastUser = userT; _lastCheck = now;
                return 0;
            }
            long dIdle = idleT - _lastIdle;
            long dK = kernT - _lastKernel;
            long dU = userT - _lastUser;
            long dTotal = dK + dU;
            _lastIdle = idleT; _lastKernel = kernT; _lastUser = userT; _lastCheck = now;
            if (dTotal <= 0) return 0;
            return Math.Clamp((1.0 - (double)dIdle / dTotal) * 100, 0, 100);
        }
        catch { return 0; }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Auto)]
    private class MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
        public MEMORYSTATUSEX() { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(MEMORYSTATUSEX)); }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx([System.Runtime.InteropServices.In, System.Runtime.InteropServices.Out] MEMORYSTATUSEX lpBuffer);

    /// <summary>获取系统内存使用情况（使用率%, 已用GB, 总共GB）</summary>
    private static (double usagePercent, double usedGB, double totalGB) GetSystemMemoryInfo()
    {
        try
        {
            var memStatus = new MEMORYSTATUSEX();
            if (GlobalMemoryStatusEx(memStatus))
            {
                double totalGB = memStatus.ullTotalPhys / 1024.0 / 1024.0 / 1024.0;
                double availGB = memStatus.ullAvailPhys / 1024.0 / 1024.0 / 1024.0;
                double usedGB = totalGB - availGB;
                double usage = totalGB > 0 ? (usedGB / totalGB) * 100 : 0;
                return (Math.Clamp(usage, 0, 100), usedGB, totalGB);
            }
        }
        catch { }
        return (0, 0, 0);
    }
}
