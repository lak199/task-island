using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using System;
using System.Collections.Generic;

namespace TaskIsland;

public partial class LyricsControl : UserControl
{
    private readonly List<TextBlock> _lineTexts = new();
    private DispatcherTimer? _scrollTimer;
    private int _lastActiveIndex = -1;
    private double _currentScrollOffset;
    private double _targetScrollOffset;

    public LyricsControl()
    {
        InitializeComponent();
        LyricsService.Instance.LyricsChanged += OnLyricsChanged;

        // 使用 60fps Render 优先级定时器，保证歌词滚动与音波动画同步流畅
        _scrollTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _scrollTimer.Tick += (_, _) => TickScroll();
        _scrollTimer.Start();
    }

    private void OnLyricsChanged()
    {
        Dispatcher.UIThread.Post(BuildLyrics);
    }

    private void BuildLyrics()
    {
        _lineTexts.Clear();
        if (LyricsContainer == null) return;

        // 保留顶部和底部占位，移除中间的歌词行
        while (LyricsContainer.Children.Count > 2)
        {
            LyricsContainer.Children.RemoveAt(1);
        }

        var lyrics = LyricsService.Instance.Lyrics;
        for (int i = 0; i < lyrics.Count; i++)
        {
            var textBlock = new TextBlock
            {
                Text = lyrics[i].Text,
                Classes = { "lyric-line" },
                Tag = i
            };
            textBlock.PointerPressed += OnLinePointerPressed;
            LyricsContainer.Children.Insert(LyricsContainer.Children.Count - 1, textBlock);
            _lineTexts.Add(textBlock);
        }

        _lastActiveIndex = -1;
        _currentScrollOffset = 0;
        _targetScrollOffset = 0;
        TickScroll();
    }

    private void TickScroll()
    {
        if (_lineTexts.Count == 0) return;

        var activeIndex = LyricsService.Instance.GetCurrentLineIndex();
        if (activeIndex < 0) activeIndex = 0;
        if (activeIndex >= _lineTexts.Count) activeIndex = _lineTexts.Count - 1;

        // 更新样式（高亮当前行）
        if (_lastActiveIndex != activeIndex)
        {
            if (_lastActiveIndex >= 0 && _lastActiveIndex < _lineTexts.Count)
            {
                _lineTexts[_lastActiveIndex].Classes.Remove("active");
            }
            _lineTexts[activeIndex].Classes.Add("active");
            _lastActiveIndex = activeIndex;
        }

        // 计算目标滚动偏移：让当前行上升至视图中央
        var target = _lineTexts[activeIndex];
        if (Scroller != null && target.Bounds.Height > 0 && Scroller.Bounds.Height > 0)
        {
            _targetScrollOffset = target.Bounds.Y + target.Bounds.Height / 2 - Scroller.Bounds.Height / 2;
            _targetScrollOffset = Math.Max(0, _targetScrollOffset);
        }

        // 平滑插值滚动偏移（60fps，响应延迟约 80ms）
        if (Scroller != null)
        {
            _currentScrollOffset += (_targetScrollOffset - _currentScrollOffset) * 0.18;
            if (Math.Abs(_currentScrollOffset - _targetScrollOffset) < 0.3)
                _currentScrollOffset = _targetScrollOffset;

            Scroller.Offset = new Vector(Scroller.Offset.X, _currentScrollOffset);
        }
    }

    private void OnLinePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not TextBlock textBlock || textBlock.Tag is not int index) return;

        var lyrics = LyricsService.Instance.Lyrics;
        if (index < 0 || index >= lyrics.Count) return;

        var targetTime = lyrics[index].Time;
        LyricsService.Instance.Seek(targetTime);

        // 尝试通过 SMTC 控制播放器（如果可用）
        TrySeekMediaPlayer(targetTime);

        TickScroll();
    }

    private void TrySeekMediaPlayer(TimeSpan position)
    {
        // SMTC 控制需要 WinRT API，这里通过反射尝试调用，避免强依赖
        try
        {
            var asm = System.Reflection.Assembly.Load("Microsoft.Windows.SDK.NET");
            var type = asm?.GetType("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager");
            // 反射调用过于复杂，暂不实现
        }
        catch
        {
            // 忽略：无法控制第三方播放器
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _scrollTimer?.Stop();
        _scrollTimer = null;
        LyricsService.Instance.LyricsChanged -= OnLyricsChanged;
    }
}
