using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>
/// M1 核心 ViewModel
/// · 单例持有全局状态
/// · 时间刷新（HH:mm，每秒）
/// · 展开/收起状态
/// · 页面路由事件（供 M2-M7 订阅）
/// </summary>
public class MainViewModel : INotifyPropertyChanged
{
    public static MainViewModel Instance { get; } = new();

    private bool _isExpanded;
    private string _time = string.Empty;
    private object? _currentPage;
    private double _pageHeight;

    /// <summary>是否已展开</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded != value)
            {
                _isExpanded = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>顶部时间文字 HH:mm</summary>
    public string Time
    {
        get => _time;
        set { if (_time != value) { _time = value; OnPropertyChanged(); } }
    }

    /// <summary>当前页面内容（UserControl）</summary>
    public object? CurrentPage
    {
        get => _currentPage;
        set { if (_currentPage != value) { _currentPage = value; OnPropertyChanged(); } }
    }

    /// <summary>展开面板内容区高度</summary>
    public double PageHeight
    {
        get => _pageHeight;
        set { if (_pageHeight != value) { _pageHeight = value; OnPropertyChanged(); } }
    }

    public ICommand ToggleExpandCommand { get; }

    private MainViewModel()
    {
        UpdateTime();
        _ = StartClockAsync();

        ToggleExpandCommand = new RelayCommand(() =>
        {
            if (_isExpanded)
                RequestPage("__collapse__");
            else
                RequestPage("home");
        });
    }

    /// <summary>每秒刷新时间</summary>
    private async Task StartClockAsync()
    {
        while (true)
        {
            await Task.Delay(1000);
            await Dispatcher.UIThread.InvokeAsync(UpdateTime, DispatcherPriority.Background);
        }
    }

    private void UpdateTime()
    {
        Time = DateTime.Now.ToString("HH:mm");
    }

    /// <summary>请求主窗口切换页面</summary>
    public void RequestPage(string pageKey)
    {
        PageRequested?.Invoke(this, new PageRequestedEventArgs(pageKey));
    }

    public event EventHandler<PageRequestedEventArgs>? PageRequested;
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>页面切换事件参数</summary>
public class PageRequestedEventArgs : EventArgs
{
    public string PageKey { get; }
    public PageRequestedEventArgs(string pageKey) { PageKey = pageKey; }
}

/// <summary>基础命令实现</summary>
public class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<bool>? _canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute) { }

    public RelayCommand(Action<object?> execute, Func<bool>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;
    public void Execute(object? parameter) => _execute(parameter);
    public event EventHandler? CanExecuteChanged { add { } remove { } }
}

/// <summary>异步命令实现（用于 async Task 方法）</summary>
public class AsyncRelayCommand : ICommand
{
    private readonly Func<Task> _execute;
    private readonly Func<bool>? _canExecute;

    public AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;
    public async void Execute(object? parameter)
    {
        try { await _execute(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[AsyncRelayCommand] {ex.Message}"); }
    }
    public event EventHandler? CanExecuteChanged { add { } remove { } }
}
