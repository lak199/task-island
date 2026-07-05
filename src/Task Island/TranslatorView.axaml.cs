using Avalonia.Controls;

namespace TaskIsland;

/// <summary>
/// 独立翻译工具视图
/// · 数据上下文绑定到 TranslatorViewModel
/// · 返回首页由 ViewModel 的 BackCommand 处理
/// </summary>
public partial class TranslatorView : UserControl
{
    public TranslatorView()
    {
        InitializeComponent();
        DataContext = new TranslatorViewModel();
    }

    /// <summary>获取当前绑定的 ViewModel</summary>
    public TranslatorViewModel ViewModel => (TranslatorViewModel)DataContext!;
}
