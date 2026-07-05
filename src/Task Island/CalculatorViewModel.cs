using System;
using System.ComponentModel;
using System.Data;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace TaskIsland;

/// <summary>
/// M2 计算器 ViewModel
/// · 表达式输入（支持 + - × ÷ ( ) . 数字）
/// · DataTable.Compute() 求值（支持括号和优先级）
/// · 上方显示表达式，下方显示结果
/// </summary>
public class CalculatorViewModel : INotifyPropertyChanged
{
    private string _expression = "";
    private string _result = "";

    /// <summary>输入的表达式（上方显示）</summary>
    public string Expression
    {
        get => _expression;
        set { if (_expression != value) { _expression = value; OnPropertyChanged(); } }
    }

    /// <summary>计算结果（下方显示）</summary>
    public string Result
    {
        get => _result;
        set { if (_result != value) { _result = value; OnPropertyChanged(); } }
    }

    // 按钮命令
    public ICommand InputCommand { get; }   // 数字/运算符/括号/小数点
    public ICommand ClearCommand { get; }    // C 清空
    public ICommand BackspaceCommand { get; } // ⌫ 退格
    public ICommand EqualsCommand { get; }   // = 等于
    public ICommand BackCommand { get; }     // 返回主菜单

    public CalculatorViewModel()
    {
        InputCommand = new RelayCommand(param =>
        {
            if (param is string s) AppendInput(s);
        });

        ClearCommand = new RelayCommand(() =>
        {
            Expression = "";
            Result = "";
        });

        BackspaceCommand = new RelayCommand(() =>
        {
            if (Expression.Length > 0)
                Expression = Expression[..^1];
        });

        EqualsCommand = new RelayCommand(Calculate);

        BackCommand = new RelayCommand(() =>
        {
            MainViewModel.Instance.RequestPage("home");
        });
    }

    /// <summary>追加输入字符</summary>
    private void AppendInput(string s)
    {
        Expression += s;
    }

    /// <summary>使用 DataTable.Compute 求值</summary>
    private void Calculate()
    {
        if (string.IsNullOrWhiteSpace(Expression))
        {
            Result = "";
            return;
        }

        try
        {
            // 把 × ÷ 替换为 DataTable 支持的 * /
            string expr = Expression.Replace("×", "*").Replace("÷", "/");

            var dt = new DataTable();
            var value = dt.Compute(expr, null);

            // 整数结果去掉小数位
            if (value is double d && d == Math.Floor(d) && !double.IsInfinity(d))
                Result = ((long)d).ToString();
            else
                Result = value?.ToString() ?? "错误";
        }
        catch
        {
            Result = "错误";
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
