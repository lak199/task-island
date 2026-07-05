using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// 广告拦截子页面（V36）
/// · 总开关（绑定到 SettingsService.Settings.AdBlockerEnabled）
/// · 拦截统计（最近 24h 拦截数 / 总拦截数）
/// · 最近拦截记录列表（最多 30 条）
/// · 继承 SecuritySubPageBase，统一返回按钮 + 标题栏
/// </summary>
public class AdBlockerSubView : SecuritySubPageBase, INotifyPropertyChanged
{
    private bool _isEnabled;
    private int _todayCount;
    private int _totalCount;

    protected override string PageTitle => "广告拦截";

    public new event PropertyChangedEventHandler? PropertyChanged;

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled != value)
            {
                _isEnabled = value;
                SettingsService.Instance.Update(s => s.AdBlockerEnabled = value);
                AdBlockerService.Instance.ApplyEnabled(value);
                OnPropertyChanged();
            }
        }
    }

    public int TodayCount
    {
        get => _todayCount;
        set { _todayCount = value; OnPropertyChanged(); }
    }

    public int TotalCount
    {
        get => _totalCount;
        set { _totalCount = value; OnPropertyChanged(); }
    }

    public AdBlockerSubView()
    {
        // 初始值
        _isEnabled = SettingsService.Instance.Settings.AdBlockerEnabled;
        RefreshCounts();

        // 订阅拦截事件，实时更新计数
        AdBlockerService.Instance.AdClosed += _ =>
        {
            Dispatcher.UIThread.Post(() => RefreshCounts());
        };
    }

    protected override Control BuildContent()
    {
        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };

        var stack = new StackPanel
        {
            Margin = new Thickness(16, 0, 16, 16),
            Spacing = 12,
        };

        // 1) 总开关卡片
        stack.Children.Add(BuildToggleCard());

        // 2) 统计卡片
        stack.Children.Add(BuildStatsCard());

        // 3) 最近记录标题
        stack.Children.Add(new TextBlock
        {
            Text = "📜 最近拦截记录",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
            Margin = new Thickness(0, 8, 0, 0),
        });

        // 4) 记录列表
        var records = AdBlockerService.Instance.RecentRecords;
        if (records.Count == 0)
        {
            stack.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16, 20),
                Child = new TextBlock
                {
                    Text = "📭 暂无拦截记录",
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                },
            });
        }
        else
        {
            foreach (var r in records.Take(20))
            {
                stack.Children.Add(BuildRecordRow(r));
            }
        }

        scroll.Content = stack;
        return scroll;
    }

    private Border BuildToggleCard()
    {
        var border = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 14),
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        };

        var info = new StackPanel
        {
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
        };
        info.Children.Add(new TextBlock
        {
            Text = "🛡 广告拦截总开关",
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
        });
        info.Children.Add(new TextBlock
        {
            Text = "开启后自动关闭网页/软件弹窗广告，1.5 秒扫描一次",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
            TextWrapping = TextWrapping.Wrap,
        });
        Grid.SetColumn(info, 0);
        grid.Children.Add(info);

        // 简易 Toggle 按钮（避免依赖 ToggleSwitch）
        var toggle = new Button
        {
            Content = IsEnabled ? "● 开" : "○ 关",
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(14, 6),
            Background = new SolidColorBrush(IsEnabled
                ? Color.FromArgb(0x44, 0x30, 0xD1, 0x58)
                : Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            Foreground = IsEnabled
                ? new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58))
                : new SolidColorBrush(Color.FromRgb(0xC7, 0xC7, 0xCC)),
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(8),
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
        };
        toggle.Click += (_, _) =>
        {
            IsEnabled = !IsEnabled;
            toggle.Content = IsEnabled ? "● 开" : "○ 关";
            toggle.Background = new SolidColorBrush(IsEnabled
                ? Color.FromArgb(0x44, 0x30, 0xD1, 0x58)
                : Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
            toggle.Foreground = IsEnabled
                ? new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58))
                : new SolidColorBrush(Color.FromRgb(0xC7, 0xC7, 0xCC));
        };
        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);

        border.Child = grid;
        return border;
    }

    private Border BuildStatsCard()
    {
        var border = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 14),
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
        };

        // 今日拦截
        var todayBlock = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 4,
        };
        todayBlock.Children.Add(new TextBlock
        {
            Text = TodayCount.ToString(),
            FontSize = 24,
            FontWeight = FontWeight.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0xD4, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        todayBlock.Children.Add(new TextBlock
        {
            Text = "今日拦截",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        Grid.SetColumn(todayBlock, 0);
        grid.Children.Add(todayBlock);

        // 总会话拦截
        var totalBlock = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 4,
        };
        totalBlock.Children.Add(new TextBlock
        {
            Text = TotalCount.ToString(),
            FontSize = 24,
            FontWeight = FontWeight.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)),
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        totalBlock.Children.Add(new TextBlock
        {
            Text = "总会话拦截",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        Grid.SetColumn(totalBlock, 1);
        grid.Children.Add(totalBlock);

        border.Child = grid;
        return border;
    }

    private Border BuildRecordRow(AdCloseRecord record)
    {
        var border = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8),
        };

        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto"),
        };

        var titleBlock = new TextBlock
        {
            Text = record.WindowTitle,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
        };
        Grid.SetRow(titleBlock, 0);
        grid.Children.Add(titleBlock);

        var metaBlock = new TextBlock
        {
            Text = $"进程：{record.ProcessName} · {record.RelativeTime}",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
            Margin = new Thickness(0, 2, 0, 0),
        };
        Grid.SetRow(metaBlock, 1);
        grid.Children.Add(metaBlock);

        border.Child = grid;
        return border;
    }

    private void RefreshCounts()
    {
        var records = AdBlockerService.Instance.RecentRecords;
        TotalCount = records.Count;
        TodayCount = records.Count(r => r.ClosedAt.Date == DateTime.Today);
    }

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
