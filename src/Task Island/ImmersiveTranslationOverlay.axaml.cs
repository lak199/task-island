using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// 沉浸式翻译覆盖层（V41）
/// · 全屏透明窗口，直接在原文字下方渲染译文
/// · 类似浏览器翻译插件的原生体验
/// </summary>
public partial class ImmersiveTranslationOverlay : Window
{
    private static ImmersiveTranslationOverlay? _current;

    public ImmersiveTranslationOverlay()
    {
        InitializeComponent();
        KeyDown += OnKeyDown;
    }

    /// <summary>显示沉浸式翻译覆盖层</summary>
    public static void Show(List<ScreenTextBlock> blocks)
    {
        // V41 修复：避免在调用方出现线程模型混乱，
        // ShowAsync 提供真正的 await 能力，Show 保留同步入口供旧代码使用
        _ = ShowAsync(blocks);
    }

    /// <summary>异步显示沉浸式翻译覆盖层（V41 真正异步版）</summary>
    public static async Task ShowAsync(List<ScreenTextBlock> blocks)
    {
        // 先在 UI 线程上完成创建 + Show，然后再异步渲染译文，避免跨线程访问 Window
        ImmersiveTranslationOverlay? window = null;
        try
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                try
                {
                    // 关闭已有的覆盖层
                    _current?.Close();
                    _current = null;

                    if (blocks == null || blocks.Count == 0) return;

                    window = new ImmersiveTranslationOverlay
                    {
                        Topmost = true,
                        ShowActivated = false,
                        ShowInTaskbar = false,
                    };

                    // 先创建窗口才能访问 Screens
                    window.Show();
                    var screens = window.Screens;
                    var screen = screens?.Primary ?? (screens?.All.Count > 0 ? screens.All[0] : null);
                    if (screen == null)
                    {
                        window.Close();
                        window = null;
                        return;
                    }

                    var workArea = screen.WorkingArea;
                    window.Width = workArea.Width;
                    window.Height = workArea.Height;
                    window.Position = new PixelPoint(workArea.X, workArea.Y);

                    _current = window;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[ImmersiveTranslationOverlay] 创建窗口失败：{ex.Message}");
                }
            });

            if (window == null) return;
            await window.RenderBlocksAsync(blocks);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ImmersiveTranslationOverlay] 显示失败：{ex.Message}");
        }
    }

    /// <summary>
    /// V42 新增：仅显示译文覆盖层（用于手动输入/剪贴板翻译）
    /// · 不依赖 OCR，传入原文 → 异步翻译 → 紧贴原文下方渲染译文
    /// </summary>
    public static void ShowText(string sourceText, double screenX, double screenY)
    {
        if (string.IsNullOrWhiteSpace(sourceText)) return;
        _ = ShowTextAsync(sourceText, screenX, screenY);
    }

    /// <summary>异步版本：手动输入/剪贴板翻译</summary>
    public static async Task ShowTextAsync(string sourceText, double screenX, double screenY)
    {
        try
        {
            // 关闭旧覆盖层
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _current?.Close();
                _current = null;
            });

            // 翻译
            var translated = await ClipboardTranslationService.Instance.TranslateAsync(sourceText);
            if (string.IsNullOrWhiteSpace(translated)) return;

            // 创建覆盖层
            ImmersiveTranslationOverlay? window = null;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                try
                {
                    window = new ImmersiveTranslationOverlay
                    {
                        Topmost = true,
                        ShowActivated = false,
                        ShowInTaskbar = false,
                    };
                    window.Show();
                    window.Width = 1; // 几乎不可见的覆盖层（仅用于承载 Canvas）
                    window.Height = 1;
                    window.Position = new PixelPoint((int)screenX, (int)screenY);
                    _current = window;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[ImmersiveTranslationOverlay] V42 窗口创建失败：{ex.Message}");
                }
            });

            if (window == null) return;

            // 直接渲染一个译文气泡在指定位置
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var block = new ScreenTextBlock
                {
                    Text = sourceText,
                    Translation = translated,
                    Bounds = new Rect(screenX, screenY, 200, 24),
                };
                window!.RenderSingleBlock(block);
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ImmersiveTranslationOverlay] V42 ShowText 失败：{ex.Message}");
        }
    }

    /// <summary>在 Canvas 上渲染单个文本块的译文</summary>
    private void RenderSingleBlock(ScreenTextBlock block)
    {
        try
        {
            RootCanvas.Children.Clear();
            var container = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(220, 0x20, 0x20, 0x20)),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 4, 8, 4),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(0.5),
                Child = new TextBlock
                {
                    Text = block.Translation,
                    FontSize = 13,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = new SolidColorBrush(Colors.White),
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 360,
                }
            };
            // 定位到 (0, 0) 相对 Canvas（窗口已定位到目标位置）
            Canvas.SetLeft(container, 0);
            Canvas.SetTop(container, 0);
            RootCanvas.Children.Add(container);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ImmersiveTranslationOverlay] RenderSingleBlock 失败：{ex.Message}");
        }
    }

    /// <summary>关闭当前覆盖层</summary>
    public static void CloseCurrent()
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _current?.Close();
                _current = null;
            }
            catch { }
        });
    }

    /// <summary>异步翻译并渲染文本块</summary>
    private async Task RenderBlocksAsync(List<ScreenTextBlock> blocks)
    {
        var settings = SettingsService.Instance.Settings;
        var sourceCode = settings.TranslatorSourceLang;
        var targetCode = settings.TranslatorTargetLang;
        var engine = settings.TranslatorEngine;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        // 过滤掉过短/无效的文本块
        var validBlocks = blocks
            .Where(b => !string.IsNullOrWhiteSpace(b.Text) && b.Text.Length >= 2)
            .Take(60) // 限制数量，避免性能问题
            .ToList();

        // 并发翻译（限制并发数）
        var semaphore = new SemaphoreSlim(4);
        var tasks = validBlocks.Select(async block =>
        {
            await semaphore.WaitAsync(cts.Token);
            try
            {
                var translated = await TranslateService.Instance.TranslateWithRetryAndFallbackAsync(
                    block.Text, sourceCode, targetCode, engine, cts.Token);
                if (!string.IsNullOrWhiteSpace(translated))
                {
                    block.Translation = translated;
                    block.IsTranslated = !translated.StartsWith("[");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ImmersiveTranslationOverlay] 翻译失败：{ex.Message}");
            }
            finally
            {
                semaphore.Release();
            }
        }).ToList();

        await Task.WhenAll(tasks);

        // 在 UI 线程渲染
        Dispatcher.UIThread.Post(() =>
        {
            RenderOnCanvas(validBlocks);
        });
    }

    /// <summary>在 Canvas 上绘制原文和译文</summary>
    private void RenderOnCanvas(List<ScreenTextBlock> blocks)
    {
        RootCanvas.Children.Clear();

        foreach (var block in blocks)
        {
            if (string.IsNullOrWhiteSpace(block.Translation)) continue;

            var bounds = block.Bounds;

            // 译文容器：紧贴原文下方，半透明背景
            var container = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(200, 0x20, 0x20, 0x20)),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 2),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(0.5),
                Child = new TextBlock
                {
                    Text = block.Translation,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Colors.White),
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = Math.Max(bounds.Width * 1.5, 120),
                }
            };

            // 位置：原文正下方，左对齐
            var left = bounds.X;
            var top = bounds.Y + bounds.Height + 2;

            // 确保不超出屏幕右边界
            var maxRight = Position.X + Width;
            if (left + container.Width > maxRight)
            {
                left = maxRight - container.Width - 10;
                if (left < Position.X) left = Position.X + 5;
            }

            Canvas.SetLeft(container, left - Position.X);
            Canvas.SetTop(container, top - Position.Y);

            RootCanvas.Children.Add(container);
        }
    }

    /// <summary>点击覆盖层任意位置关闭</summary>
    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        Close();
    }

    /// <summary>按 ESC 关闭</summary>
    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (_current == this)
        {
            _current = null;
        }
    }
}
