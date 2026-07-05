using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace TaskIslandInstaller;

/// <summary>
/// 安装程序页面基类
/// · 所有向导页都继承此类
/// · 提供进入/离开动画的生命周期钩子
/// </summary>
public abstract class InstallerPageBase : UserControl
{
    /// <summary>页面标题</summary>
    public abstract string Title { get; }

    /// <summary>页面副标题</summary>
    public abstract string Subtitle { get; }

    /// <summary>是否允许点击「上一步」</summary>
    public virtual bool CanGoBack => true;

    /// <summary>是否允许点击「下一步」</summary>
    public virtual bool CanGoNext { get; set; } = true;

    /// <summary>「下一步」按钮文字</summary>
    public virtual string NextButtonText { get; set; } = "下一步";

    /// <summary>共享安装上下文</summary>
    public InstallContext? InstallContext { get; set; }

    /// <summary>页面即将显示时调用（可做动画初始化）</summary>
    public virtual void OnNavigatedTo()
    {
    }

    /// <summary>页面即将隐藏时调用</summary>
    public virtual void OnNavigatedFrom()
    {
    }

    /// <summary>导航按钮点击前校验</summary>
    /// <returns>true 表示可以导航，false 阻止</returns>
    public virtual bool ValidateBeforeNext() => true;

    /// <summary>进入动画：从右侧淡入</summary>
    public async void PlayEnterAnimation(bool fromRight)
    {
        // 初始状态：偏移 + 透明
        RenderTransform = new TranslateTransform(fromRight ? 40 : -40, 0);
        Opacity = 0;

        var transformAnim = new Avalonia.Animation.Animation
        {
            Duration = TimeSpan.FromMilliseconds(350),
            Easing = new Avalonia.Animation.Easings.CubicEaseOut(),
            FillMode = Avalonia.Animation.FillMode.Forward,
            Children =
            {
                new Avalonia.Animation.KeyFrame
                {
                    Cue = new Avalonia.Animation.Cue(0.0),
                    Setters = { new Setter(OpacityProperty, 0.0), new Setter(TranslateTransform.XProperty, fromRight ? 40.0 : -40.0) }
                },
                new Avalonia.Animation.KeyFrame
                {
                    Cue = new Avalonia.Animation.Cue(1.0),
                    Setters = { new Setter(OpacityProperty, 1.0), new Setter(TranslateTransform.XProperty, 0.0) }
                }
            }
        };

        try
        {
            await transformAnim.RunAsync(this);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Enter animation failed: {ex.Message}");
        }

        // 兜底：动画结束后确保可见
        Opacity = 1;
        RenderTransform = new TranslateTransform(0, 0);
    }

    /// <summary>离开动画：向左侧/右侧淡出</summary>
    public async Task PlayLeaveAnimation(bool toLeft)
    {
        var transformAnim = new Avalonia.Animation.Animation
        {
            Duration = TimeSpan.FromMilliseconds(250),
            Easing = new Avalonia.Animation.Easings.CubicEaseIn(),
            FillMode = Avalonia.Animation.FillMode.Forward,
            Children =
            {
                new Avalonia.Animation.KeyFrame
                {
                    Cue = new Avalonia.Animation.Cue(0.0),
                    Setters = { new Setter(OpacityProperty, 1.0), new Setter(TranslateTransform.XProperty, 0.0) }
                },
                new Avalonia.Animation.KeyFrame
                {
                    Cue = new Avalonia.Animation.Cue(1.0),
                    Setters = { new Setter(OpacityProperty, 0.0), new Setter(TranslateTransform.XProperty, toLeft ? -40.0 : 40.0) }
                }
            }
        };
        await transformAnim.RunAsync(this);
    }
}
