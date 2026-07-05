using Avalonia.Controls;

namespace TaskIsland;

/// <summary>
/// M2 计算器视图
/// · 在 MainWindow 展开面板内显示
/// · DataContext 绑定到 CalculatorViewModel
/// · 键盘输入由 MainWindow 统一处理
/// </summary>
public partial class CalculatorView : UserControl
{
    public CalculatorView()
    {
        InitializeComponent();
        DataContext = new CalculatorViewModel();
    }

    /// <summary>获取当前绑定的 ViewModel</summary>
    public CalculatorViewModel ViewModel => (CalculatorViewModel)DataContext!;
}
