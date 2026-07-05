using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// C 盘清理子页面（V36）
/// · 顶部：上次清理时间 + 立即扫描按钮
/// · 扫描结果列表（每项含勾选框 + 显示名 + 描述 + 大小）
/// · 底部：清理选中项按钮（带进度条显示）
/// · 全部使用通俗语言描述文件类型和清理后果
/// · 继承 SecuritySubPageBase，统一返回按钮 + 标题栏
/// </summary>
public class DiskCleanupSubView : SecuritySubPageBase
{
    protected override string PageTitle => "C 盘清理";

    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _cleanCts;
    private bool _isScanning;
    private bool _isCleaning;

    /// <summary>扫描结果：Key=CategoryKey, Value=(Result, IsSelected)</summary>
    private readonly Dictionary<string, (CleanupScanResult Result, bool Selected)> _results = new();

    private Grid? _listContainer;
    private TextBlock? _statusText;
    private Button? _scanButton;
    private Button? _cleanButton;
    private ProgressBar? _progressBar;
    private TextBlock? _progressText;
    private TextBlock? _summaryText;

    protected override Control BuildContent()
    {
        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
        };

        // 第 0 行：上次清理时间 + 扫描按钮
        var topRow = BuildTopRow();
        Grid.SetRow(topRow, 0);
        grid.Children.Add(topRow);

        // 第 1 行：状态/进度
        var statusRow = BuildStatusRow();
        Grid.SetRow(statusRow, 1);
        grid.Children.Add(statusRow);

        // 第 2 行：扫描结果列表（_listContainer 在 BuildListScroll 内部创建并赋值）
        var listScroll = BuildListScroll();
        Grid.SetRow(listScroll, 2);
        grid.Children.Add(listScroll);

        // 第 3 行：清理按钮
        var bottomRow = BuildBottomRow();
        Grid.SetRow(bottomRow, 3);
        grid.Children.Add(bottomRow);

        return grid;
    }

    private Border BuildTopRow()
    {
        var lastCleanup = SettingsService.Instance.Settings.LastDiskCleanupAt;
        var lastText = lastCleanup == null
            ? "从未清理"
            : $"上次清理：{lastCleanup:yyyy-MM-dd HH:mm}";

        var border = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 12),
            Margin = new Thickness(16, 12, 16, 4),
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        };

        var info = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
        };
        info.Children.Add(new TextBlock
        {
            Text = "🧹 扫描 C 盘可清理项",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
        });
        info.Children.Add(new TextBlock
        {
            Text = lastText,
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
        });
        Grid.SetColumn(info, 0);
        grid.Children.Add(info);

        _scanButton = new Button
        {
            Content = "立即扫描",
            FontSize = 12,
            Padding = new Thickness(14, 6),
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0x00, 0xD4, 0xFF)),
            Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0xD4, 0xFF)),
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(8),
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
        };
        _scanButton.Click += async (_, _) => await DoScanAsync();
        Grid.SetColumn(_scanButton, 1);
        grid.Children.Add(_scanButton);

        border.Child = grid;
        return border;
    }

    private Border BuildStatusRow()
    {
        var border = new Border
        {
            Margin = new Thickness(16, 4, 16, 4),
        };

        var stack = new StackPanel
        {
            Spacing = 4,
        };

        _statusText = new TextBlock
        {
            Text = "点击「立即扫描」开始分析可清理空间",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        stack.Children.Add(_statusText);

        _progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Height = 4,
            CornerRadius = new CornerRadius(2),
            Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0xD4, 0xFF)),
            Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
            IsVisible = false,
        };
        stack.Children.Add(_progressBar);

        _progressText = new TextBlock
        {
            Text = "",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
            HorizontalAlignment = HorizontalAlignment.Center,
            IsVisible = false,
        };
        stack.Children.Add(_progressText);

        border.Child = stack;
        return border;
    }

    private ScrollViewer BuildListScroll()
    {
        var scroll = new ScrollViewer
        {
            Margin = new Thickness(16, 4, 16, 4),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };

        var stack = new StackPanel
        {
            Spacing = 8,
        };

        // 初始空状态
        var emptyState = new TextBlock
        {
            Text = "扫描后将显示可清理项",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 60, 0, 0),
        };
        stack.Children.Add(emptyState);

        _listContainer = new Grid { Children = { stack } };
        scroll.Content = _listContainer;
        return scroll;
    }

    private Border BuildBottomRow()
    {
        var border = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(16, 10),
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        };

        _summaryText = new TextBlock
        {
            Text = "请先扫描",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(_summaryText, 0);
        grid.Children.Add(_summaryText);

        _cleanButton = new Button
        {
            Content = "清理选中项",
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(14, 6),
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0x9F, 0x0A)),
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)),
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(8),
            IsEnabled = false,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
        };
        _cleanButton.Click += async (_, _) => await DoCleanAsync();
        Grid.SetColumn(_cleanButton, 1);
        grid.Children.Add(_cleanButton);

        border.Child = grid;
        return border;
    }

    /// <summary>执行扫描
    /// · 使用 DiskCleanupService.ScanAsync 的真实进度报告（按分类数计算 0~100）
    /// · 扫描期间禁用清理按钮，避免状态冲突</summary>
    private async Task DoScanAsync()
    {
        if (_isScanning) return;
        _isScanning = true;
        _scanButton!.IsEnabled = false;
        _scanButton.Content = "扫描中...";
        _cleanButton!.IsEnabled = false;  // 扫描期间禁用清理按钮
        _statusText!.Text = "正在扫描磁盘，请稍候...";
        _progressBar!.IsVisible = true;
        _progressText!.IsVisible = true;
        _progressBar.Value = 0;
        _progressText.Text = "0%";

        _scanCts?.Cancel();
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;

        try
        {
            // 真实进度：DiskCleanupService.ScanAsync 按已完成分类数报告 0~100
            var progress = new Progress<int>(p =>
            {
                _progressBar.Value = p;
                _progressText.Text = $"{p}%";
            });

            var results = await DiskCleanupService.Instance.ScanAsync(ct, progress);

            _results.Clear();
            foreach (var kv in results)
            {
                _results[kv.Key] = (kv.Value, true);  // 默认全部勾选
            }

            RenderResults();
            UpdateSummary();
        }
        catch (OperationCanceledException)
        {
            _statusText.Text = "扫描已取消";
        }
        catch (Exception ex)
        {
            _statusText.Text = $"扫描失败：{ex.Message}";
            Console.WriteLine($"[DiskCleanup] 扫描异常：{ex.Message}");
        }
        finally
        {
            _isScanning = false;
            _scanButton.IsEnabled = true;
            _scanButton.Content = "立即扫描";
            _progressBar.IsVisible = false;
            _progressText.IsVisible = false;
            // 恢复清理按钮可用状态（取决于是否有选中的扫描结果）
            UpdateSummary();
        }
    }

    /// <summary>渲染扫描结果列表</summary>
    private void RenderResults()
    {
        if (_listContainer == null) return;
        if (_listContainer.Children.FirstOrDefault() is not StackPanel stack)
            return;

        stack.Children.Clear();

        if (_results.Count == 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "🎉 没有发现可清理项",
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 60, 0, 0),
            });
            _statusText!.Text = "扫描完成，无需清理";
            return;
        }

        foreach (var kv in _results)
        {
            stack.Children.Add(BuildResultRow(kv.Key, kv.Value.Result, kv.Value.Selected));
        }

        _statusText!.Text = $"扫描完成，发现 {_results.Count} 类可清理项";
    }

    private Border BuildResultRow(string key, CleanupScanResult result, bool isSelected)
    {
        var checkBox = new CheckBox
        {
            IsChecked = isSelected,
            VerticalAlignment = VerticalAlignment.Top,
        };
        var capturedKey = key;
        var capturedResult = result;
        checkBox.IsCheckedChanged += (_, _) =>
        {
            _results[capturedKey] = (capturedResult, checkBox.IsChecked ?? false);
            UpdateSummary();
        };

        var content = new StackPanel
        {
            Spacing = 4,
        };
        content.Children.Add(new TextBlock
        {
            Text = result.DisplayName,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
        });
        content.Children.Add(new TextBlock
        {
            Text = result.Description,
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.FromRgb(0xC7, 0xC7, 0xCC)),
            TextWrapping = TextWrapping.Wrap,
        });
        var meta = new TextBlock
        {
            Text = result.FileCount >= 0
                ? $"可释放 {result.SizeText} · {result.FileCount} 个文件"
                : $"可释放 {result.SizeText}",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0xD4, 0xFF)),
            Margin = new Thickness(0, 2, 0, 0),
        };
        content.Children.Add(meta);

        if (result.RiskLevel == "caution")
        {
            content.Children.Add(new TextBlock
            {
                Text = "⚠️ 谨慎：此项目有少量风险",
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)),
            });
        }

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
        };
        Grid.SetColumn(checkBox, 0);
        grid.Children.Add(checkBox);
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);

        var border = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10),
        };
        border.Child = grid;
        return border;
    }

    private void UpdateSummary()
    {
        var total = _results.Where(kv => kv.Value.Selected).Sum(kv => kv.Value.Result.TotalSize);
        var count = _results.Count(kv => kv.Value.Selected);
        _summaryText!.Text = $"已选 {count} 项 · 预计可释放 {DownloadItem.FormatBytes(total)}";
        _cleanButton!.IsEnabled = count > 0 && !_isCleaning;
    }

    /// <summary>执行清理
    /// · 真实进度计算：整体进度 = (已完成分类数 + 当前分类内进度) / 总分类数 * 100
    /// · 当前分类内进度 = 已删除文件数 / 该分类扫描到的总文件数（来自 _results）
    /// · 回收站分类（FileCount &lt; 0）不计算分类内进度，按整个分类完成处理
    /// · 清理期间禁用扫描按钮，避免状态冲突
    /// · 清理完成后不递归调用 DoScanAsync（避免 finally 块互相覆盖 UI 状态），改为直接刷新列表</summary>
    private async Task DoCleanAsync()
    {
        if (_isCleaning) return;
        var selectedKeys = _results.Where(kv => kv.Value.Selected).Select(kv => kv.Key).ToList();
        if (selectedKeys.Count == 0) return;

        _isCleaning = true;
        _cleanButton!.IsEnabled = false;
        _cleanButton.Content = "清理中...";
        _scanButton!.IsEnabled = false;  // 清理期间禁用扫描按钮
        _statusText!.Text = $"正在清理 {selectedKeys.Count} 项...";
        _progressBar!.IsVisible = true;
        _progressText!.IsVisible = true;
        _progressBar.Value = 0;
        _progressText.Text = "0%";

        _cleanCts?.Cancel();
        _cleanCts = new CancellationTokenSource();
        var ct = _cleanCts.Token;

        // 预读每个分类的总文件数（来自扫描结果），用于计算分类内进度
        // 注意：必须在 foreach 之前捕获，避免闭包在异步回调中读到变化的值
        var categoryTotalFiles = selectedKeys.ToDictionary(
            k => k,
            k => _results[k].Result.FileCount);  // 回收站为 -1，表示未知

        try
        {
            int totalCleaned = 0;
            int totalCategories = selectedKeys.Count;

            for (int i = 0; i < selectedKeys.Count; i++)
            {
                if (ct.IsCancellationRequested) break;
                var key = selectedKeys[i];
                var displayName = _results[key].Result.DisplayName;
                _statusText.Text = $"清理中 ({i + 1}/{totalCategories})：{displayName}";

                // 捕获当前分类的索引和总文件数，供异步进度回调使用
                int categoryIndex = i;
                int categoryFiles = categoryTotalFiles[key];
                int basePct = (int)(categoryIndex * 100.0 / totalCategories);  // 该分类起始百分比
                int categorySpan = 100 / totalCategories;  // 每个分类占的百分比跨度

                var progress = new Progress<int>(deletedCount =>
                {
                    // 分类内进度：回收站（FileCount < 0）无法算，用 50% 占位
                    double intraPct = categoryFiles > 0
                        ? Math.Min(1.0, (double)deletedCount / categoryFiles)
                        : 0.5;
                    int overall = basePct + (int)(categorySpan * intraPct);
                    overall = Math.Clamp(overall, 0, 99);  // 上限 99%，最后一个分类完成时才到 100%
                    _progressBar.Value = overall;
                    _progressText.Text = $"{overall}%";
                });

                var cleaned = await DiskCleanupService.Instance.CleanupAsync(key, progress, ct);
                totalCleaned += cleaned;
            }

            // 更新最后清理时间
            SettingsService.Instance.Update(s => s.LastDiskCleanupAt = DateTime.Now);

            _progressBar.Value = 100;
            _progressText.Text = "100%";
            _statusText.Text = $"清理完成，共处理 {totalCleaned} 个文件";

            // 清理完成后局部刷新列表（不递归调用 DoScanAsync，避免 finally 互相覆盖）
            // 把已清理的分类从结果列表中移除（或标记大小为 0）
            await RefreshAfterCleanupAsync(ct);
        }
        catch (OperationCanceledException)
        {
            _statusText.Text = "清理已取消";
        }
        catch (Exception ex)
        {
            _statusText.Text = $"清理失败：{ex.Message}";
            Console.WriteLine($"[DiskCleanup] 清理异常：{ex.Message}");
        }
        finally
        {
            _isCleaning = false;
            _cleanButton.Content = "清理选中项";
            _progressBar.IsVisible = false;
            _progressText.IsVisible = false;
            _scanButton.IsEnabled = true;
            UpdateSummary();
        }
    }

    /// <summary>清理完成后局部刷新：重新扫描以更新各分类大小，但不重置按钮状态
    /// · 在后台静默执行，不显示进度条（避免和 DoCleanAsync 的 finally 冲突）
    /// · 扫描完成后保留用户的勾选状态</summary>
    private async Task RefreshAfterCleanupAsync(CancellationToken ct)
    {
        try
        {
            // 静默重新扫描（不显示进度条，不改按钮状态）
            var freshResults = await DiskCleanupService.Instance.ScanAsync(ct, null);

            // 保留用户原本勾选的分类（已清理的分类大小会变为 0 或减小）
            var preservedSelections = _results.ToDictionary(kv => kv.Key, kv => kv.Value.Selected);

            _results.Clear();
            foreach (var kv in freshResults)
            {
                bool wasSelected = preservedSelections.TryGetValue(kv.Key, out var sel) && sel;
                _results[kv.Key] = (kv.Value, wasSelected);
            }

            RenderResults();
            UpdateSummary();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DiskCleanup] 清理后刷新失败：{ex.Message}");
        }
    }
}
