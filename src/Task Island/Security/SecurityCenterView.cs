using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// 安全中心主页（V36）
/// · 3 个大卡片入口：网络安全 / 广告拦截 / C 盘清理
/// · 顶栏概览：状态摘要（端口扫描次数 / 拦截广告数 / 上次清理时间）
/// · 通过静态 NavigateToSub(key) 切换到子页面
/// · 不修改任何既有 .axaml 样式，全部用 C# 代码构建
/// </summary>
public class SecurityCenterView : UserControl
{
    /// <summary>当前内容宿主（用于路由切换）</summary>
    private static ContentControl? _contentHost;

    /// <summary>当前主页实例（用于状态更新）</summary>
    private static SecurityCenterView? _mainInstance;

    /// <summary>主页内容引用（用于刷新顶栏统计）</summary>
    private static Border? _mainView;

    public SecurityCenterView()
    {
        var root = new Grid();
        root.RowDefinitions = new RowDefinitions("Auto,*");

        // 顶栏概览（标题 + 状态摘要）
        var header = BuildHeader();
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        // 内容宿主
        _contentHost = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        var mainView = BuildMainView();
        _contentHost.Content = mainView;
        _mainView = mainView as Border;
        Grid.SetRow(_contentHost, 1);
        root.Children.Add(_contentHost);

        Content = root;
    }

    /// <summary>路由跳转到子页面（由 SecuritySubPageBase.NavigateBack() 调用）</summary>
    /// <param name="key">"main"=主页 / "adblocker"=广告拦截 / "diskcleanup"=C盘清理</param>
    public static void NavigateToSub(string key)
    {
        if (_contentHost == null) return;
        _contentHost.Content = key switch
        {
            "adblocker" => new AdBlockerSubView(),
            "diskcleanup" => new DiskCleanupSubView(),
            _ => BuildMainViewStatic(),
        };
    }

    /// <summary>构建顶栏概览（标题 + 状态摘要）</summary>
    private Border BuildHeader()
    {
        var grid = new Grid
        {
            Margin = new Thickness(16, 14, 16, 8),
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        };

        var titleStack = new StackPanel
        {
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
        };
        titleStack.Children.Add(new TextBlock
        {
            Text = "🛡 安全中心",
            FontSize = 18,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = "实时保护您的电脑与隐私",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
        });
        Grid.SetColumn(titleStack, 0);
        grid.Children.Add(titleStack);

        // 右侧状态徽标（绿色 = 运行中）
        var statusBadge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0x30, 0xD1, 0x58)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 4),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    new Avalonia.Controls.Shapes.Ellipse
                    {
                        Width = 8, Height = 8,
                        Fill = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)),
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                    new TextBlock
                    {
                        Text = "防护中",
                        FontSize = 11,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)),
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                },
            }
        };
        Grid.SetColumn(statusBadge, 1);
        grid.Children.Add(statusBadge);

        return new Border { Child = grid };
    }

    /// <summary>构建主页（3 个大卡片）</summary>
    private Border BuildMainView()
    {
        var border = new Border
        {
            Padding = new Thickness(16, 0, 16, 16),
        };

        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };

        var stack = new StackPanel
        {
            Spacing = 12,
        };

        // 卡片 1：广告拦截
        stack.Children.Add(BuildLargeCard(
            "🛡 广告拦截",
            "自动关闭网页/软件弹窗广告，还您清爽的办公环境",
            AdBlockerService.Instance.RecentRecords.Count > 0
                ? $"已拦截 {AdBlockerService.Instance.RecentRecords.Count} 个广告窗口"
                : "尚未触发拦截",
            "管理拦截规则 →",
            "adblocker"));

        // 卡片 2：C 盘清理
        var lastCleanup = SettingsService.Instance.Settings.LastDiskCleanupAt;
        var cleanupText = lastCleanup == null
            ? "从未清理"
            : $"上次清理：{lastCleanup:MM-dd HH:mm}";
        stack.Children.Add(BuildLargeCard(
            "🧹 C 盘清理",
            "智能识别可安全删除的大体积缓存文件，通俗易懂",
            cleanupText,
            "立即扫描 →",
            "diskcleanup"));

        // 卡片 3：端口扫描防护
        var scanCount = PortScanLogService.Instance.RecentRecords.Count;
        stack.Children.Add(BuildLargeCard(
            "🛡 端口扫描防护",
            "检测 Nmap 等扫描工具，实时拦截 + 告警（已集成现有 PortScanDetector）",
            scanCount > 0
                ? $"已检测 {scanCount} 次扫描活动"
                : "暂无扫描活动",
            "查看历史记录 →",
            "portscan"));

        // V38：NMAP 指纹识别专项模块（评审/演示核心展示项）
        stack.Children.Add(BuildNmapSpecialtyCard());

        // V38：Kali 工具识别总览（覆盖 10 类 Kali 工具：Nmap/Masscan/Nikto/Sqlmap/Wpscan/Dirb/Burp/Hydra 等）
        stack.Children.Add(BuildKaliToolOverviewCard());

        scroll.Content = stack;
        border.Child = scroll;
        return border;
    }

    /// <summary>静态版本，供路由回到主页时使用</summary>
    private static Border BuildMainViewStatic()
    {
        var inst = new SecurityCenterView();
        // 不重复构建（会覆盖 _mainView），仅返回 main view
        return inst.BuildMainView();
    }

    /// <summary>构建大卡片</summary>
    private Border BuildLargeCard(string title, string subtitle, string status, string actionText, string navigateKey)
    {
        var border = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 14),
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
        };

        // V36：悬停反馈
        border.Transitions = new Avalonia.Animation.Transitions
        {
            new Avalonia.Animation.BrushTransition { Property = Border.BackgroundProperty, Duration = System.TimeSpan.FromMilliseconds(150) },
        };
        border.PointerEntered += (_, _) =>
        {
            border.Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
        };
        border.PointerExited += (_, _) =>
        {
            border.Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
        };

        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
        };

        // 标题
        var titleBlock = new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
        };
        Grid.SetRow(titleBlock, 0);
        grid.Children.Add(titleBlock);

        // 副标题
        var subBlock = new TextBlock
        {
            Text = subtitle,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0xC7, 0xC7, 0xCC)),
            Margin = new Thickness(0, 4, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        };
        Grid.SetRow(subBlock, 1);
        grid.Children.Add(subBlock);

        // 状态 + 操作
        var bottomGrid = new Grid
        {
            Margin = new Thickness(0, 8, 0, 0),
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        };
        var statusBlock = new TextBlock
        {
            Text = status,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(statusBlock, 0);
        bottomGrid.Children.Add(statusBlock);

        var actionBtn = new Button
        {
            Content = actionText,
            FontSize = 11,
            Padding = new Thickness(10, 4),
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0x00, 0xD4, 0xFF)),
            Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0xD4, 0xFF)),
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
        };
        // 点击 → 跳到对应子页面
        var key = navigateKey;
        actionBtn.Click += (_, _) =>
        {
            if (key == "portscan")
            {
                // 端口扫描历史：直接弹出 PortScanLogService 记录
                PortScanHistoryPopup.ShowHistory();
            }
            else
            {
                NavigateToSub(key);
            }
        };
        Grid.SetColumn(actionBtn, 1);
        bottomGrid.Children.Add(actionBtn);

        Grid.SetRow(bottomGrid, 2);
        grid.Children.Add(bottomGrid);

        // 整张卡片也可点击
        border.PointerPressed += (_, _) =>
        {
            if (key == "portscan")
                PortScanHistoryPopup.ShowHistory();
            else
                NavigateToSub(key);
        };

        border.Child = grid;
        return border;
    }

    /// <summary>
    /// V38：构建 NMAP 指纹识别专项模块
    /// · 实时拉取 PortScanDetector.GetDetectedNmapIps() 数据
    /// · 顶部：NMAP 徽标 + 检测原理说明（4 类指纹）
    /// · 列表：已识别 NMAP 扫描源 IP（带分数、首末次时间）
    /// · 无检测时显示"暂无 NMAP 活动"占位
    /// · 整块玻璃态风格，嵌入 BuildMainView 的 StackPanel
    /// · 颜色采用琥珀色 #FF9F0A，与色轮安全中心图标一致
    /// </summary>
    private Border BuildNmapSpecialtyCard()
    {
#if WINDOWS
        var border = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0x9F, 0x0A)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0x9F, 0x0A)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 14),
            Margin = new Thickness(0, 4, 0, 0),
        };

        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
        };

        // 标题行：图标 + 标题 + 实时计数徽标
        var titleRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
        };
        var titleText = new TextBlock
        {
            Text = "🛰 NMAP 指纹识别",
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(titleText, 0);
        titleRow.Children.Add(titleText);

        // 实时 NMAP 识别数（从 PortScanDetector 拉取）
        var nmapIps = PortScanDetector.Instance.GetDetectedNmapIps();
        var badge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x44, 0xFF, 0x9F, 0x0A)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = nmapIps.Count == 0
                    ? "0 项"
                    : $"{nmapIps.Count} 项 NMAP",
                FontSize = 10,
                FontWeight = FontWeight.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)),
            }
        };
        Grid.SetColumn(badge, 2);
        titleRow.Children.Add(badge);
        Grid.SetRow(titleRow, 0);
        grid.Children.Add(titleRow);

        // 副标题：检测原理
        var subtitle = new TextBlock
        {
            Text = "通过 4 类指纹特征识别：TCP Window Size 异常 · TTL=64 · 高位源端口 · 探测常用服务端口；多特征叠加评分（≥3 分即判为 NMAP）",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0xC7, 0xC7, 0xCC)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 8),
        };
        Grid.SetRow(subtitle, 1);
        grid.Children.Add(subtitle);

        // NMAP IP 列表
        if (nmapIps.Count == 0)
        {
            var emptyText = new TextBlock
            {
                Text = "✓ 暂无 NMAP 活动",
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)),
                Margin = new Thickness(0, 4, 0, 0),
            };
            Grid.SetRow(emptyText, 2);
            grid.Children.Add(emptyText);
        }
        else
        {
            var listPanel = new StackPanel { Spacing = 4, Margin = new Thickness(0, 4, 0, 0) };
            int shown = 0;
            foreach (var ip in nmapIps)
            {
                if (shown++ >= 3) break;  // 最多显示 3 条
                var fp = PortScanDetector.Instance.GetNmapFingerprint(ip);
                if (fp == null) continue;

                var row = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0x9F, 0x0A)),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 4),
                    Child = new StackPanel
                    {
                        Spacing = 2,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = $"🚨 {ip}",
                                FontSize = 11,
                                FontWeight = FontWeight.SemiBold,
                                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)),
                            },
                            new TextBlock
                            {
                                Text = $"可疑分 {fp.SuspiciousScore} · 可疑包 {fp.SuspiciousPackets} · 首检 {fp.FirstSeen:HH:mm:ss}",
                                FontSize = 10,
                                Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
                            },
                        },
                    },
                };
                listPanel.Children.Add(row);
            }
            if (nmapIps.Count > 3)
            {
                listPanel.Children.Add(new TextBlock
                {
                    Text = $"…及其他 {nmapIps.Count - 3} 个 NMAP 源",
                    FontSize = 10,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                });
            }
            Grid.SetRow(listPanel, 2);
            grid.Children.Add(listPanel);
        }

        // 底部：查看详细历史
        var viewMore = new Button
        {
            Content = "查看端口扫描完整历史 →",
            FontSize = 11,
            Padding = new Thickness(0, 6, 0, 0),
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)),
            HorizontalAlignment = HorizontalAlignment.Right,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
        };
        viewMore.Click += (_, _) => PortScanHistoryPopup.ShowHistory();
        Grid.SetRow(viewMore, 3);
        grid.Children.Add(viewMore);

        border.Child = grid;
        return border;
#else
        // 非 WINDOWS 平台：NMAP 检测不可用，返回占位
        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0x9F, 0x0A)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0x9F, 0x0A)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 14),
            Margin = new Thickness(0, 4, 0, 0),
            Child = new TextBlock
            {
                Text = "🛰 NMAP 指纹识别 - 仅支持 Windows 平台",
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)),
            }
        };
#endif
    }

    /// <summary>
    /// V38：构建 Kali 工具识别总览卡片
    /// · 覆盖 10 类 Kali 工具（Nmap/Masscan/Zmap/Nikto/Sqlmap/Wpscan/Dirb/Burp/Hydra/Metasploit）
    /// · 顶部：工具图标 + 标题 + 实时计数
    /// · 内容：按工具类型统计（图标 + 名称 + 数量徽标）
    /// · 颜色：紫色 #AF52DE 区分于 NMAP 卡片的琥珀色
    /// </summary>
    private Border BuildKaliToolOverviewCard()
    {
#if WINDOWS
        var border = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x22, 0xAF, 0x52, 0xDE)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xAF, 0x52, 0xDE)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 14),
            Margin = new Thickness(0, 4, 0, 0),
        };

        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
        };

        // 标题行：图标 + 标题 + 计数徽标
        var titleRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
        };
        var titleText = new TextBlock
        {
            Text = "⚔ Kali 工具识别",
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xAF, 0x52, 0xDE)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(titleText, 0);
        titleRow.Children.Add(titleText);

        // 实时 Kali 工具识别总数
        var stats = PortScanDetector.Instance.GetKaliToolStatistics();
        var totalDetections = stats.Values.Sum();
        var badge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x44, 0xAF, 0x52, 0xDE)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = totalDetections == 0
                    ? "0 项"
                    : $"{totalDetections} 项",
                FontSize = 10,
                FontWeight = FontWeight.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0xAF, 0x52, 0xDE)),
            }
        };
        Grid.SetColumn(badge, 2);
        titleRow.Children.Add(badge);
        Grid.SetRow(titleRow, 0);
        grid.Children.Add(titleRow);

        // 副标题：检测范围
        var subtitle = new TextBlock
        {
            Text = "覆盖 10 类 Kali Linux 安全工具：Nmap / Masscan / Zmap / Nikto / Sqlmap / WPScan / Dirb / Burp / Hydra / Metasploit",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0xC7, 0xC7, 0xCC)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 8),
        };
        Grid.SetRow(subtitle, 1);
        grid.Children.Add(subtitle);

        // 工具统计网格：2 列布局，每列 5 个工具
        var toolGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            Margin = new Thickness(0, 4, 0, 0),
        };

        // 工具图标 + 中文名
        var tools = new (PortScanDetector.KaliToolType Type, string Icon, string Name)[]
        {
            (PortScanDetector.KaliToolType.Nmap, "🎯", "Nmap"),
            (PortScanDetector.KaliToolType.Masscan, "⚡", "Masscan"),
            (PortScanDetector.KaliToolType.Zmap, "🌐", "Zmap"),
            (PortScanDetector.KaliToolType.Nikto, "🕷", "Nikto"),
            (PortScanDetector.KaliToolType.Sqlmap, "💉", "Sqlmap"),
            (PortScanDetector.KaliToolType.Wpscan, "🔐", "WPScan"),
            (PortScanDetector.KaliToolType.Dirb, "📁", "Dirb"),
            (PortScanDetector.KaliToolType.BurpSuite, "🔓", "Burp"),
            (PortScanDetector.KaliToolType.Hydra, "🔨", "Hydra"),
            (PortScanDetector.KaliToolType.Metasploit, "💣", "Metasploit"),
        };

        for (int i = 0; i < tools.Length; i++)
        {
            var (toolType, icon, name) = tools[i];
            int count = stats.GetValueOrDefault(toolType, 0);
            int col = i % 2;
            int row = i / 2;

            toolGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var toolRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                Margin = new Thickness(0, 2, 4, 2),
            };

            // 图标
            var iconBlock = new TextBlock
            {
                Text = icon,
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(iconBlock, 0);
            toolRow.Children.Add(iconBlock);

            // 工具名
            var nameBlock = new TextBlock
            {
                Text = name,
                FontSize = 11,
                Foreground = count > 0
                    ? new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF))
                    : new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
                FontWeight = count > 0 ? FontWeight.SemiBold : FontWeight.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0),
            };
            Grid.SetColumn(nameBlock, 1);
            toolRow.Children.Add(nameBlock);

            // 数量徽标
            if (count > 0)
            {
                var countBadge = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0x44, 0xFF, 0x6B, 0x6B)),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(6, 1),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = count.ToString(),
                        FontSize = 10,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)),
                    }
                };
                Grid.SetColumn(countBadge, 2);
                toolRow.Children.Add(countBadge);
            }

            Grid.SetRow(toolRow, row);
            Grid.SetColumn(toolRow, col);
            toolGrid.Children.Add(toolRow);
        }

        Grid.SetRow(toolGrid, 2);
        grid.Children.Add(toolGrid);

        border.Child = grid;
        return border;
#else
        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x18, 0xAF, 0x52, 0xDE)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xAF, 0x52, 0xDE)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 14),
            Margin = new Thickness(0, 4, 0, 0),
            Child = new TextBlock
            {
                Text = "⚔ Kali 工具识别 - 仅支持 Windows 平台",
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(0xAF, 0x52, 0xDE)),
            }
        };
#endif
    }
}

/// <summary>
/// 端口扫描历史弹窗（V36）
/// · 复用现有 PortScanLogService
/// · 显示最近 20 条端口扫描告警
/// </summary>
public class PortScanHistoryPopup : Window
{
    private static PortScanHistoryPopup? _current;

    /// <summary>V36：改名为 ShowHistory 避免与基类 Window.Show() 冲突</summary>
    public static void ShowHistory()
    {
        if (_current != null && _current.IsVisible)
        {
            _current.Activate();
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _current = new PortScanHistoryPopup();
                // 显式调用 Window.Show()（避免与我们的 static ShowHistory 冲突）
                ((Window)_current).Show();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[PortScanHistory] 弹窗失败：{ex.Message}");
            }
        }, DispatcherPriority.Background);
    }

    public PortScanHistoryPopup()
    {
        Title = "端口扫描历史";
        Width = 460;
        Height = 420;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Topmost = true;
        ShowInTaskbar = false;
        SystemDecorations = SystemDecorations.None;
        Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1C, 0x1C, 0x1E));

        var root = new Border
        {
            CornerRadius = new CornerRadius(16),
            ClipToBounds = true,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
        };

        var grid = new Grid();
        grid.RowDefinitions = new RowDefinitions("Auto,*");

        // 标题栏
        var titleBar = new Grid
        {
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0x00, 0xD4, 0xFF)),
            Margin = new Thickness(0),
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        };
        var titleText = new TextBlock
        {
            Text = "🛡 端口扫描历史",
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(titleText, 0);
        titleBar.Children.Add(titleText);
        var closeBtn = new Button
        {
            Content = "✕",
            FontSize = 14,
            Background = Avalonia.Media.Brushes.Transparent,
            BorderBrush = Avalonia.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)),
            Padding = new Thickness(8, 2),
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
        };
        closeBtn.Click += (_, _) => Close();
        Grid.SetColumn(closeBtn, 1);
        titleBar.Children.Add(closeBtn);
        Grid.SetRow(titleBar, 0);
        grid.Children.Add(titleBar);

        // 列表
        var list = new StackPanel
        {
            Margin = new Thickness(12, 12, 12, 12),
            Spacing = 6,
        };

        var records = PortScanLogService.Instance.RecentRecords;
        if (records == null || records.Count == 0)
        {
            list.Children.Add(new TextBlock
            {
                Text = "📭 暂无扫描记录",
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 80, 0, 0),
            });
        }
        else
        {
            int count = 0;
            foreach (var r in records)
            {
                if (count++ >= 20) break;

                // V38：构建"已识别工具"标签行（紫色）
                var toolBadges = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    Margin = new Thickness(0, 2, 0, 0),
                };

                if (r.DetectedToolsList != null && r.DetectedToolsList.Count > 0)
                {
                    foreach (var toolName in r.DetectedToolsList)
                    {
                        toolBadges.Children.Add(new Border
                        {
                            Background = new SolidColorBrush(Color.FromArgb(0x33, 0xAF, 0x52, 0xDE)),
                            CornerRadius = new CornerRadius(4),
                            Padding = new Thickness(6, 1),
                            Child = new TextBlock
                            {
                                Text = toolName,
                                FontSize = 9,
                                FontWeight = FontWeight.SemiBold,
                                Foreground = new SolidColorBrush(Color.FromRgb(0xAF, 0x52, 0xDE)),
                            }
                        });
                    }
                }
                else
                {
                    // 未识别具体工具时显示通用标签
                    toolBadges.Children.Add(new TextBlock
                    {
                        Text = "通用扫描器",
                        FontSize = 9,
                        Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
                    });
                }

                var children = new List<Control>
                {
                    new TextBlock
                    {
                        Text = $"🚨 {r.RemoteIp} （{r.ScanType}）",
                        FontSize = 12,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = Brushes.White,
                    },
                    new TextBlock
                    {
                        // V36：PortScanLogEntry 字段名为 Time 而非 Timestamp；Blocked 信息不可用，省略
                        Text = $"命中 {r.PortCount} 个端口 · {r.Time:MM-dd HH:mm:ss}",
                        FontSize = 10,
                        Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
                    },
                    toolBadges,
                };

                // 构建 StackPanel 并逐个 Add（不能用 Children = { ... } 初始化器）
                var sp = new StackPanel { Spacing = 4 };
                foreach (var c in children) sp.Children.Add(c);

                var row = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 8),
                    Child = sp,
                };
                list.Children.Add(row);
            }
        }

        var scroller = new ScrollViewer
        {
            Content = list,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        Grid.SetRow(scroller, 1);
        grid.Children.Add(scroller);

        root.Child = grid;
        Content = root;

        Closed += (_, _) => _current = null;
    }
}
