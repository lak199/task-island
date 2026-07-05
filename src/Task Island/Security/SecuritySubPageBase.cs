using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace TaskIsland;

/// <summary>
/// 安全中心子页面抽象基类（V36）
/// · 统一子页面风格：28x28 圆形高斯模糊返回按钮 + 标题栏 + 内容区
/// · 提供 NavigateBack() 跳回安全中心主页
/// · 子类只需实现 PageTitle 和 BuildContent()
/// </summary>
public abstract class SecuritySubPageBase : UserControl
{
    /// <summary>页面标题（显示在顶部）</summary>
    protected abstract string PageTitle { get; }

    /// <summary>构建页面内容区（子类实现具体 UI）</summary>
    protected abstract Control BuildContent();

    protected override void OnInitialized()
    {
        base.OnInitialized();

        var root = new Grid();
        root.RowDefinitions = new RowDefinitions("Auto,*");

        // 顶部标题栏：左返回按钮 + 标题
        var titleBar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Margin = new Thickness(16, 12, 16, 8),
        };

        var backBtn = CreateBackButton();
        backBtn.Click += (_, _) => NavigateBack();
        Grid.SetColumn(backBtn, 0);
        titleBar.Children.Add(backBtn);

        var title = new TextBlock
        {
            Text = PageTitle,
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };
        Grid.SetColumn(title, 1);
        titleBar.Children.Add(title);

        Grid.SetRow(titleBar, 0);
        root.Children.Add(titleBar);

        // 内容区
        var content = BuildContent();
        Grid.SetRow(content, 1);
        root.Children.Add(content);

        Content = root;
    }

    /// <summary>创建统一的 28x28 圆形高斯模糊返回按钮</summary>
    /// <remarks>
    /// · 半透明白底 #33FFFFFF + 12px 模糊（由父级 Acrylic 提供）+ 柔和投影
    /// · 与全局其他返回按钮风格一致（满足用户硬约束的"统一风格"）
    /// </remarks>
    private Button CreateBackButton()
    {
        var btn = new Button
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = new Cursor(StandardCursorType.Hand),
            Padding = new Thickness(0),
            Content = new TextBlock
            {
                Text = "←",
                FontSize = 14,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            }
        };
        return btn;
    }

    /// <summary>返回安全中心主页（由 SecurityCenterView 静态路由处理）</summary>
    protected void NavigateBack()
    {
        SecurityCenterView.NavigateToSub("main");
    }
}
