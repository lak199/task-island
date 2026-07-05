using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// 翻译结果气泡（V42）
/// · 右下角弹出，磨砂玻璃风格
/// · 加载中显示 spinner，完成显示译文
/// · 8 秒无操作自动淡出
/// · 鼠标悬停暂停淡出计时
/// · 点击展开全屏对照窗口
/// </summary>
public partial class TranslationBubbleWindow : Window
{
    private static TranslationBubbleWindow? _current;

    private DispatcherTimer? _fadeTimer;
    private bool _hovered;
    private bool _isTranslating;
    private string _sourceText = "";
    private CancellationTokenSource? _cts;

    /// <summary>气泡自动淡出秒数（从 Settings 读取）</summary>
    private int FadeOutSeconds => Math.Max(3, (int)SettingsService.Instance.Settings.TranslationBubbleTimeoutSec);

    public TranslationBubbleWindow()
    {
        InitializeComponent();
    }

    /// <summary>显示翻译气泡（单例：同一时刻最多一个气泡）</summary>
    public static void Show(string sourceText, string? targetText = null)
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                // 单例：已有气泡则更新内容；否则新建
                if (_current != null && _current.IsVisible)
                {
                    _current.UpdateContent(sourceText, targetText);
                    _current.ResetFadeTimer();
                    return;
                }

                _current?.Close();
                _current = null;

                var window = new TranslationBubbleWindow
                {
                    Topmost = true,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                };
                _current = window;

                window.UpdateContent(sourceText, targetText);
                window.Show();
                window.PositionToBottomRight();

                // 淡入
                window.RootBorder.Opacity = 1;

                // 自动淡出
                window.ResetFadeTimer();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TranslationBubble] 显示失败：{ex.Message}");
            }
        });
    }

    /// <summary>更新气泡内容</summary>
    public void UpdateContent(string sourceText, string? targetText)
    {
        _sourceText = sourceText;
        SourceText.Text = sourceText;

        if (string.IsNullOrEmpty(targetText))
        {
            // 翻译中
            _isTranslating = true;
            EngineText.Text = "翻译中…";
            TargetText.Text = "";
            StatusText.Text = "后台翻译引擎正在处理…";
            CopyButton.IsVisible = false;
            ExpandButton.IsVisible = false;
        }
        else
        {
            _isTranslating = false;
            EngineText.Text = "✓ 已翻译";
            TargetText.Text = targetText;
            StatusText.Text = "点击展开查看完整对照";
            CopyButton.IsVisible = true;
            ExpandButton.IsVisible = true;
        }
    }

    /// <summary>异步翻译并显示</summary>
    public static void ShowAndTranslate(string sourceText)
    {
        Show(sourceText, null);

        // 异步翻译
        _ = Task.Run(async () =>
        {
            try
            {
                var result = await ClipboardTranslationService.Instance.TranslateAsync(sourceText);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (_current != null && _current.IsVisible)
                    {
                        _current.UpdateContent(sourceText, result);
                        _current.ResetFadeTimer();
                    }
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TranslationBubble] 翻译异常：{ex.Message}");
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (_current != null && _current.IsVisible)
                    {
                        _current.EngineText.Text = "翻译失败";
                        _current.StatusText.Text = ex.Message;
                    }
                });
            }
        });
    }

    /// <summary>定位到屏幕右下角</summary>
    private void PositionToBottomRight()
    {
        try
        {
            var screens = Screens;
            var screen = screens?.Primary ?? (screens?.All.Count > 0 ? screens.All[0] : null);
            if (screen == null) return;

            var workArea = screen.WorkingArea;
            // 等待布局完成
            double w = Width > 0 ? Width : 360;
            double h = Height > 0 ? Height : 180;

            int x = workArea.X + workArea.Width - (int)w - 20;
            int y = workArea.Y + workArea.Height - (int)h - 20;
            if (x < workArea.X) x = workArea.X + 20;
            if (y < workArea.Y) y = workArea.Y + 20;

            Position = new PixelPoint(x, y);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[TranslationBubble] 定位失败：{ex.Message}");
        }
    }

    /// <summary>重置自动淡出计时器</summary>
    public void ResetFadeTimer()
    {
        _fadeTimer?.Stop();
        _fadeTimer = null;

        if (_isTranslating) return; // 翻译中不淡出

        _fadeTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(FadeOutSeconds)
        };
        _fadeTimer.Tick += (_, _) =>
        {
            _fadeTimer?.Stop();
            if (!_hovered)
            {
                FadeOutAndClose();
            }
        };
        _fadeTimer.Start();
    }

    /// <summary>淡出并关闭</summary>
    private void FadeOutAndClose()
    {
        try
        {
            // V42 简化：直接动画化 Opacity（250ms CubicEaseOut），完成后关闭
            var animation = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(250),
                FillMode = FillMode.Forward,
                Easing = new CubicEaseOut(),
                Children =
                {
                    new KeyFrame
                    {
                        Setters = { new Setter { Property = OpacityProperty, Value = 0.0 } },
                        Cue = new Cue(1.0)
                    }
                }
            };
            _ = animation.RunAsync(RootBorder);
            // 延迟关闭（避免动画未完成时窗口已被释放）
            var dispatcherTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(280)
            };
            dispatcherTimer.Tick += (_, _) =>
            {
                dispatcherTimer.Stop();
                try { Close(); } catch { }
                if (_current == this) _current = null;
            };
            dispatcherTimer.Start();
        }
        catch
        {
            try { Close(); } catch { }
        }
    }

    // ═══════════════ 事件 ═══════════════

    private void OnPointerEnter(object? sender, PointerEventArgs e)
    {
        _hovered = true;
        _fadeTimer?.Stop();
    }

    private void OnPointerExit(object? sender, PointerEventArgs e)
    {
        _hovered = false;
        if (!_isTranslating) ResetFadeTimer();
    }

    private void OnBubbleClick(object? sender, PointerPressedEventArgs e)
    {
        // 阻止冒泡到关闭按钮
        if (e.Source is Button) return;
        if (_isTranslating) return;
        OnExpandClick(this, new RoutedEventArgs());
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            _cts?.Cancel();
            Close();
            if (_current == this) _current = null;
        }
        catch { }
    }

    private void OnCopyClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var text = TargetText.Text ?? "";
            if (string.IsNullOrEmpty(text)) return;

            var thread = new System.Threading.Thread(() =>
            {
                try
                {
                    if (WinClipboard.SetText(text))
                    {
                        StatusText.Text = "✓ 已复制到剪贴板";
                    }
                    else
                    {
                        StatusText.Text = "复制失败";
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[TranslationBubble] 复制异常：{ex.Message}");
                }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[TranslationBubble] 复制失败：{ex.Message}");
        }
    }

    private void OnExpandClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            // 关闭气泡，展开全屏对照窗口
            var text = TargetText.Text ?? "";
            TranslateOverlayWindow.Show(_sourceText, text);
            Close();
            if (_current == this) _current = null;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[TranslationBubble] 展开失败：{ex.Message}");
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _fadeTimer?.Stop();
        _fadeTimer = null;
        _cts?.Dispose();
        _cts = null;
        if (_current == this) _current = null;
        base.OnClosed(e);
    }
}
