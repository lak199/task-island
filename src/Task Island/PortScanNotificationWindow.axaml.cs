using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// 异常后台连接守护通知窗口（V34 重新定位）
/// · 旧定位：端口扫描攻击告警（错位，不属于"学习工作"赛道）
/// · 新定位：检测"后台偷偷连接外网的应用"——保护学习/工作专注度
/// · 触发场景：
///   1. 游戏/视频 APP 后台偷偷上传（你专心写代码时偷偷跑流量）
///   2. 未知挖矿木马 / 弹窗广告进程
///   3. 半夜异常外联（设备可能被远程控制）
/// · 文案改写：不再说"端口扫描攻击"，说"发现异常后台连接"
/// </summary>
public partial class PortScanNotificationWindow : Window
{
    private PortScanLogEntry? _logEntry;
    private DispatcherTimer? _autoCloseTimer;
    private DispatcherTimer? _progressTimer;

    /// <summary>自动关闭总时长（秒）</summary>
    private const int AutoCloseSeconds = 15;

    /// <summary>进度条更新间隔（毫秒）</summary>
    private const int ProgressIntervalMs = 50;

    /// <summary>窗口总宽度（用于进度条计算）</summary>
    private const double WindowWidth = 380;

    public PortScanNotificationWindow()
    {
        InitializeComponent();

        // 应用玻璃态参数（与任务岛风格一致）
        ApplyAcrylic();
        AcrylicHelper.Changed += OnAcrylicChanged;
    }

    /// <summary>应用当前玻璃态参数到通知窗口</summary>
    private void OnAcrylicChanged()
    {
        Dispatcher.UIThread.Post(ApplyAcrylic);
    }

    /// <summary>
    /// 从设置读取并应用玻璃态参数到 ExperimentalAcrylicBorder
    /// · 与任务岛主窗口统一材质（V40）
    /// </summary>
    private void ApplyAcrylic()
    {
        try
        {
            AcrylicHelper.ApplyFromSettings(RootAcrylic.Material);
        }
        catch { }
    }

    /// <summary>显示异常后台连接通知（右下角弹出，带淡入动画）</summary>
    /// <param name="remoteIp">可疑连接源 IP</param>
    /// <param name="portCount">涉及的端口数</param>
    /// <param name="scanType">连接类型（远程登录尝试/批量端口扫描/高频漏洞探测）</param>
    /// <param name="blocked">是否已自动拦截（封锁 IP）</param>
    public static void ShowAlert(string remoteIp, int portCount, string scanType, bool blocked)
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                Console.WriteLine($"[Guard] 准备显示后台守护通知：{remoteIp}，{portCount} 端口，{scanType}，拦截={blocked}");

                var window = new PortScanNotificationWindow
                {
                    // 强制置顶，确保不被游戏/全屏应用覆盖
                    Topmost = true,
                    // 不抢焦点，避免打断用户当前操作
                    ShowActivated = false,
                    // 不在任务栏显示独立按钮
                    ShowInTaskbar = false
                };

                // 设置 IP 和端口数信息
                window.IpText.Text = remoteIp;
                window.PortCountText.Text = $"{portCount} 个连接 · {scanType}";

                // V34 重新定位文案：不说"攻击"，说"异常后台连接"
                if (blocked)
                {
                    window.MessageText.Text = $"发现异常后台连接（{remoteIp}）。已自动阻断该 IP 的所有连接 1 小时，保护你的学习/工作不被干扰。";
                }
                else
                {
                    window.MessageText.Text = $"发现异常后台连接（{remoteIp}）。建议以管理员身份运行 Task Island 以启用自动阻断，保护你的学习/工作专注度。";
                }

                // 获取最新日志条目（供"查看详情"使用）
                window._logEntry = PortScanLogService.Instance.GetLatestLog();

                // 先 Show() 让 Avalonia 计算实际尺寸，再定位到右下角
                window.Show();

                try
                {
                    var screens = window.Screens;
                    var screen = screens?.Primary ?? (screens?.All?.Count > 0 ? screens.All[0] : null);
                    if (screen != null)
                    {
                        var workArea = screen.WorkingArea;
                        // 使用窗口实际渲染尺寸，若未就绪则回退设计尺寸
                        double w = double.IsNaN(window.Bounds.Width) || window.Bounds.Width <= 0 ? WindowWidth : window.Bounds.Width;
                        double h = double.IsNaN(window.Bounds.Height) || window.Bounds.Height <= 0 ? window.Height : window.Bounds.Height;

                        // 优先尝试右下角
                        double x = workArea.X + workArea.Width - w - 20;
                        double y = workArea.Y + workArea.Height - h - 20;

                        // 兜底：如果右下角算出屏幕外（多显示器/DPI 问题），改为屏幕中心
                        bool isOffScreen = x < workArea.X || y < workArea.Y || x + w > workArea.X + workArea.Width || y + h > workArea.Y + workArea.Height;
                        if (isOffScreen)
                        {
                            x = workArea.X + (workArea.Width - w) / 2;
                            y = workArea.Y + (workArea.Height - h) / 2;
                            Console.WriteLine($"[PortScan] 右下角超出屏幕，改为屏幕中心显示");
                        }

                        window.Position = new PixelPoint((int)x, (int)y);
                        Console.WriteLine($"[PortScan] 告警窗口定位：屏幕={workArea}，尺寸={w:F0}x{h:F0}，位置=({x:F0},{y:F0})");
                    }
                    else
                    {
                        Console.WriteLine("[PortScan] 未找到可用屏幕，告警窗口使用默认位置");
                    }
                }
                catch (Exception locEx)
                {
                    Console.WriteLine($"[PortScan] 告警窗口定位异常：{locEx.Message}");
                }

                // 兜底通知：同时触发系统托盘气泡，确保用户不会错过告警
                try
                {
                    string balloonTitle = $"检测到{scanType}";
                    string balloonMsg = $"来源：{remoteIp}，涉及 {portCount} 个端口" + (blocked ? "，已自动拦截。" : "，建议以管理员身份运行以启用拦截。");
                    TrayBalloonHelper.Show(balloonTitle, balloonMsg, isError: true);
                }
                catch (Exception balloonEx)
                {
                    Console.WriteLine($"[PortScan] 托盘气泡兜底失败：{balloonEx.Message}");
                }

                // V20：播放危险告警音（短促下行双音，蹬~ 警示）
                try
                {
                    AlertSoundService.Instance.PlayAlertSound();
                }
                catch (Exception soundEx)
                {
                    Console.WriteLine($"[PortScan] 播放告警音失败：{soundEx.Message}");
                }

                // 触发入场动画：淡入（Opacity:0 → 1）
                window.RootBorder.Opacity = 1;

                // V21：抖动动画（弹窗出现时左右抖动 4 次，强化紧迫感）
                window.PlayShakeAnimation();

                // 启动倒计时进度条动画
                window.StartProgressBar();

                // 15 秒后自动关闭
                window._autoCloseTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(AutoCloseSeconds)
                };
                window._autoCloseTimer.Tick += (s, e) =>
                {
                    window._autoCloseTimer?.Stop();
                    try { window.Close(); } catch { }
                };
                window._autoCloseTimer.Start();

                Console.WriteLine("[PortScan] 告警窗口已显示");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[PortScan] 显示告警窗口失败：{ex}");
            }
        });
    }

    /// <summary>启动顶部倒计时进度条动画（从满到空）</summary>
    private void StartProgressBar()
    {
        var totalMs = AutoCloseSeconds * 1000.0;
        var elapsedMs = 0.0;
        var startWidth = WindowWidth;

        _progressTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(ProgressIntervalMs)
        };
        _progressTimer.Tick += (s, e) =>
        {
            elapsedMs += ProgressIntervalMs;
            var ratio = 1.0 - (elapsedMs / totalMs);
            if (ratio <= 0)
            {
                _progressTimer.Stop();
                return;
            }
            // 进度条从右向左收缩
            ProgressBar.Width = startWidth * ratio;
        };
        _progressTimer.Start();
    }

    /// <summary>"查看详情"按钮：弹出详情窗口（V20 加大尺寸 + 专业内容）</summary>
    private void OnViewDetails(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _autoCloseTimer?.Stop();
        _progressTimer?.Stop();

        try
        {
            // 创建玻璃态详情窗口（V23：进一步加大高度 + 统一深色背景，确保所有内容首屏显示完整）
            var detailWindow = new Window
            {
                Title = "端口扫描威胁分析详情",
                Width = 700,
                Height = 900, // V23：从 720 加大到 900，让大部分内容首屏显示
                MinWidth = 600,
                MinHeight = 600,
                CanResize = true,
                ShowInTaskbar = false,
                Topmost = true,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                // V21：完全不透明深色背景，避免任何透明/半透明白底导致看不清
                Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)),
            };

            var rootScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                Padding = new Thickness(20, 14, 20, 14), // V23：缩紧内边距
            };

            var contentPanel = new StackPanel { Spacing = 10 }; // V23：缩紧章节间距（14→10）

            // ── 标题行：图标 + 标题 + 威胁等级徽章 ──
            var titleRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto")
            };
            titleRow.Children.Add(new TextBlock
            {
                Text = "🛡",
                FontSize = 22,
                VerticalAlignment = VerticalAlignment.Center,
                [Grid.ColumnProperty] = 0
            });
            titleRow.Children.Add(new TextBlock
            {
                Text = "端口扫描威胁分析",
                FontSize = 18,
                FontWeight = FontWeight.SemiBold,
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
                [Grid.ColumnProperty] = 1
            });

            // 威胁等级徽章
            string threatLevel = GetThreatLevel(_logEntry);
            var threatBadge = new Border
            {
                Background = new SolidColorBrush(GetThreatColor(threatLevel)),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 4, 10, 4),
                [Grid.ColumnProperty] = 2
            };
            threatBadge.Child = new TextBlock
            {
                Text = $"● {threatLevel}",
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = Brushes.White
            };
            titleRow.Children.Add(threatBadge);
            contentPanel.Children.Add(titleRow);

            // 分隔线
            contentPanel.Children.Add(new Border
            {
                Height = 1,
                Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
                Margin = new Thickness(0, 2, 0, 4)
            });

            // ── 基础信息卡片 ──
            if (_logEntry != null)
            {
                contentPanel.Children.Add(BuildSectionTitle("📋 基础信息"));
                contentPanel.Children.Add(BuildKeyValueCard(new Dictionary<string, string>
                {
                    ["检测时间"] = _logEntry.Time.ToString("yyyy-MM-dd HH:mm:ss"),
                    ["扫描源 IP"] = _logEntry.RemoteIp,
                    ["扫描类型"] = _logEntry.ScanType,
                    ["涉及端口数"] = $"{_logEntry.PortCount} 个",
                    ["采样窗口"] = "3 秒",
                }));

                // ── 攻击特征 ──
                contentPanel.Children.Add(BuildSectionTitle("🔍 攻击特征分析"));
                contentPanel.Children.Add(BuildKeyValueCard(GetAttackCharacteristics(_logEntry)));

                // ── 被扫描端口（前 20 个） ──
                if (_logEntry.ScannedPorts.Count > 0)
                {
                    contentPanel.Children.Add(BuildSectionTitle($"🎯 被扫描端口（显示前 {Math.Min(20, _logEntry.ScannedPorts.Count)} 个）"));
                    var portCard = new Border
                    {
                        Background = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)),
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(14, 12, 14, 12)
                    };
                    var portText = new TextBlock
                    {
                        Text = string.Join(",  ", _logEntry.ScannedPorts.Take(20).Select(p => GetPortName(p))),
                        FontSize = 12,
                        Foreground = new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD)),
                        TextWrapping = TextWrapping.Wrap,
                        LineHeight = 20,
                    };
                    portCard.Child = portText;
                    contentPanel.Children.Add(portCard);
                }

                // ── 防御建议 ──
                contentPanel.Children.Add(BuildSectionTitle("💡 防御建议"));
                contentPanel.Children.Add(BuildAdviceCard());

                // ── 已采取的措施 ──
                contentPanel.Children.Add(BuildSectionTitle("✅ 已采取的防御措施"));
                contentPanel.Children.Add(BuildActionCard(_logEntry));
            }
            else
            {
                contentPanel.Children.Add(new TextBlock
                {
                    Text = "暂无详细日志信息。",
                    FontSize = 13,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xAA, 0xAA, 0xAA)),
                });
            }

            // ── 近期告警记录 ──
            var recentLogs = PortScanLogService.Instance.GetRecentLogs(8);
            if (recentLogs.Count > 0)
            {
                contentPanel.Children.Add(BuildSectionTitle($"📊 近期告警记录（最近 {recentLogs.Count} 条）"));
                var historyPanel = new StackPanel { Spacing = 6 };
                foreach (var log in recentLogs)
                {
                    historyPanel.Children.Add(BuildHistoryRow(log));
                }
                contentPanel.Children.Add(historyPanel);
            }

            // ── 已封锁 IP ──
            var blockedIps = PortScanDetector.Instance.GetBlockedIps();
            if (blockedIps.Count > 0)
            {
                contentPanel.Children.Add(BuildSectionTitle($"🔒 已自动封锁的 IP（{blockedIps.Count} 个）"));
                var blockPanel = new StackPanel { Spacing = 6 };
                foreach (var (ip, blockedTime) in blockedIps)
                {
                    var remain = TimeSpan.FromSeconds(3600) - (DateTime.Now - blockedTime);
                    var remainText = remain.TotalSeconds > 0 ? $"{(int)remain.TotalMinutes} 分钟后解除" : "即将解除";
                    blockPanel.Children.Add(BuildBlockedIpRow(ip, blockedTime, remainText));
                }
                contentPanel.Children.Add(blockPanel);
            }

            rootScroll.Content = contentPanel;
            detailWindow.Content = rootScroll;
            detailWindow.Show();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[PortScan] 显示详情失败：{ex.Message}");
        }

        Close();
    }

    /// <summary>构建分区标题</summary>
    private static Border BuildSectionTitle(string title)
    {
        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 4, 10, 4), // V23：上下 padding 6→4
            Child = new TextBlock
            {
                Text = title,
                FontSize = 12,
                FontWeight = FontWeight.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
            }
        };
    }

    /// <summary>构建键值对卡片</summary>
    private static Border BuildKeyValueCard(Dictionary<string, string> data)
    {
        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 8, 14, 8), // V23：上下 padding 12→8
        };
        var stack = new StackPanel { Spacing = 4 }; // V23：行间距 6→4
        foreach (var kv in data)
        {
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("110,*")
            };
            row.Children.Add(new TextBlock
            {
                Text = kv.Key,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
                [Grid.ColumnProperty] = 0
            });
            row.Children.Add(new TextBlock
            {
                Text = kv.Value,
                FontSize = 12,
                FontWeight = FontWeight.Medium,
                Foreground = new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xEE)),
                TextWrapping = TextWrapping.Wrap,
                [Grid.ColumnProperty] = 1
            });
            stack.Children.Add(row);
        }
        card.Child = stack;
        return card;
    }

    /// <summary>构建历史记录行</summary>
    private static Border BuildHistoryRow(PortScanLogEntry log)
    {
        var row = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 8)
        };
        var rowGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto")
        };
        rowGrid.Children.Add(new TextBlock
        {
            Text = $"[{log.Time:HH:mm:ss}]",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
            VerticalAlignment = VerticalAlignment.Center,
            [Grid.ColumnProperty] = 0
        });
        rowGrid.Children.Add(new TextBlock
        {
            Text = log.RemoteIp,
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)),
            FontWeight = FontWeight.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            [Grid.ColumnProperty] = 1
        });
        rowGrid.Children.Add(new TextBlock
        {
            Text = $"{log.ScanType} · {log.PortCount} 端口",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99)),
            VerticalAlignment = VerticalAlignment.Center,
            [Grid.ColumnProperty] = 2
        });
        row.Child = rowGrid;
        return row;
    }

    /// <summary>构建已封锁 IP 行</summary>
    private static Border BuildBlockedIpRow(string ip, DateTime blockedTime, string remainText)
    {
        var row = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0x45, 0x3A)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 8)
        };
        var rowGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto")
        };
        rowGrid.Children.Add(new TextBlock
        {
            Text = $"🔒 {ip}",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x88, 0x88)),
            FontWeight = FontWeight.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            [Grid.ColumnProperty] = 0
        });
        rowGrid.Children.Add(new TextBlock
        {
            Text = $"封锁于 {blockedTime:HH:mm}，{remainText}",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99)),
            VerticalAlignment = VerticalAlignment.Center,
            [Grid.ColumnProperty] = 1
        });
        row.Child = rowGrid;
        return row;
    }

    /// <summary>构建防御建议卡片</summary>
    private Border BuildAdviceCard()
    {
        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x14, 0x00, 0xD4, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0x00, 0xD4, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 12, 14, 12),
        };
        var stack = new StackPanel { Spacing = 6 };
        var advices = new[]
        {
            "• 立即检查该 IP 是否在您的可信设备列表中",
            "• 如非可信设备，建议保留防火墙拦截（1 小时）",
            "• 检查 Windows 防火墙规则：netsh advfirewall firewall show rule name=all",
            "• 关注后续是否有其他 IP 发起类似扫描（可能是协同攻击）",
            "• 如确认是攻击者，可在防火墙中永久封锁该 IP",
        };
        foreach (var advice in advices)
        {
            stack.Children.Add(new TextBlock
            {
                Text = advice,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(0xCC, 0xEE, 0xFF)),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18,
            });
        }
        card.Child = stack;
        return card;
    }

    /// <summary>构建已采取措施卡片</summary>
    private Border BuildActionCard(PortScanLogEntry log)
    {
        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x14, 0x34, 0xC7, 0x59)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0x34, 0xC7, 0x59)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 12, 14, 12),
        };
        var stack = new StackPanel { Spacing = 6 };
        var actions = new List<string>
        {
            "✓ 已在右下角弹出告警通知",
            "✓ 已在系统托盘显示气泡提醒",
        };
        if (PortScanDetector.IsAdministrator)
        {
            actions.Add($"✓ 已自动通过 Windows 防火墙拦截该 IP（1 小时）");
            actions.Add($"✓ 防火墙规则名：TaskIsland_Block_{log.RemoteIp}");
        }
        else
        {
            actions.Add("⚠ 当前未以管理员运行，未能添加防火墙规则");
            actions.Add("→ 建议以管理员身份重新启动任务岛以启用自动拦截");
        }
        foreach (var action in actions)
        {
            stack.Children.Add(new TextBlock
            {
                Text = action,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(0xCC, 0xFF, 0xDD)),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18,
            });
        }
        card.Child = stack;
        return card;
    }

    /// <summary>根据扫描特征评估威胁等级</summary>
    private static string GetThreatLevel(PortScanLogEntry? log)
    {
        if (log == null) return "低";
        if (log.PortCount >= 20) return "高危";
        if (log.PortCount >= 10) return "中高";
        if (log.ScanType.Contains("SYN")) return "中";
        return "低";
    }

    /// <summary>威胁等级对应颜色</summary>
    private static Color GetThreatColor(string level)
    {
        return level switch
        {
            "高危" => Color.FromRgb(0xFF, 0x3B, 0x30),
            "中高" => Color.FromRgb(0xFF, 0x95, 0x00),
            "中" => Color.FromRgb(0xFF, 0xC1, 0x07),
            _ => Color.FromRgb(0x34, 0xC7, 0x59),
        };
    }

    /// <summary>分析攻击特征</summary>
    private static Dictionary<string, string> GetAttackCharacteristics(PortScanLogEntry log)
    {
        var chars = new Dictionary<string, string>();
        chars["行为模式"] = log.ScanType switch
        {
            var s when s.Contains("SYN") => "SYN 半开扫描（不发完整握手，速度快，不易被记录）",
            var s when s.Contains("连接") => "全连接扫描（建立完整 TCP 连接）",
            _ => "端口探测行为",
        };
        chars["可能工具"] = log.ScanType.Contains("SYN") ? "Nmap / Masscan / Zmap 等专业扫描工具" : "通用端口扫描器";
        chars["采样速率"] = $"{log.PortCount} 端口 / 3 秒（{(log.PortCount / 3.0):F1} pps）";
        chars["意图判断"] = log.PortCount >= 10 ? "可疑 — 可能在探测可利用的服务" : "低风险 — 单点测试";
        chars["风险等级"] = GetThreatLevel(log);
        return chars;
    }

    /// <summary>端口号转名称（常见服务）</summary>
    private static string GetPortName(int port)
    {
        return port switch
        {
            21 => $"{port} (FTP)",
            22 => $"{port} (SSH)",
            23 => $"{port} (Telnet)",
            25 => $"{port} (SMTP)",
            53 => $"{port} (DNS)",
            80 => $"{port} (HTTP)",
            110 => $"{port} (POP3)",
            135 => $"{port} (RPC)",
            139 => $"{port} (NetBIOS)",
            143 => $"{port} (IMAP)",
            443 => $"{port} (HTTPS)",
            445 => $"{port} (SMB)",
            1433 => $"{port} (MSSQL)",
            3306 => $"{port} (MySQL)",
            3389 => $"{port} (RDP)",
            5432 => $"{port} (PostgreSQL)",
            6379 => $"{port} (Redis)",
            8080 => $"{port} (HTTP-Alt)",
            8443 => $"{port} (HTTPS-Alt)",
            27017 => $"{port} (MongoDB)",
            _ => $"{port}",
        };
    }

    /// <summary>"忽略"按钮：关闭告警窗口</summary>
    private void OnIgnore(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _autoCloseTimer?.Stop();
        _progressTimer?.Stop();
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        AcrylicHelper.Changed -= OnAcrylicChanged;
        _autoCloseTimer?.Stop();
        _progressTimer?.Stop();
        _shakeTimer?.Stop();
    }

    // ── V21：抖动动画（左右抖动 4 次，强化紧迫感） ──
    private DispatcherTimer? _shakeTimer;
    private int _shakeStep = 0;
    // 抖动序列：左、右、左、右、回到中间（像素偏移）
    private static readonly double[] ShakeOffsets = { -10, 10, -8, 8, -5, 5, -2, 2, 0 };

    /// <summary>V21：播放抖动动画（约 500ms，左右抖动 4 次后归位）</summary>
    public void PlayShakeAnimation()
    {
        _shakeStep = 0;

        // 用 RenderTransform 控制水平偏移
        var transform = new Avalonia.Media.TranslateTransform(0, 0);
        RootBorder.RenderTransform = transform;

        _shakeTimer?.Stop();
        _shakeTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(55) // 55ms 每步，9 步 ≈ 500ms
        };
        _shakeTimer.Tick += (s, e) =>
        {
            if (_shakeStep >= ShakeOffsets.Length)
            {
                _shakeTimer?.Stop();
                transform.X = 0;
                return;
            }
            transform.X = ShakeOffsets[_shakeStep];
            _shakeStep++;
        };
        _shakeTimer.Start();
    }
}
