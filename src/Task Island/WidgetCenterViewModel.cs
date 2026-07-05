using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace TaskIsland;

/// <summary>
/// M6 小组件中心 ViewModel
/// · 展示可用小组件列表
/// · 按类别筛选
/// · 添加小组件到桌面
/// </summary>
public class WidgetCenterViewModel : INotifyPropertyChanged
{
    private string _selectedCategory = "全部";

    /// <summary>所有可用小组件</summary>
    public ObservableCollection<WidgetItem> AllWidgets { get; }

    /// <summary>筛选后显示的小组件</summary>
    public ObservableCollection<WidgetItem> FilteredWidgets { get; } = new();

    /// <summary>类别列表</summary>
    public ObservableCollection<string> Categories { get; } = new() { "全部", "效率", "信息", "工具" };

    /// <summary>当前选中类别</summary>
    public string SelectedCategory
    {
        get => _selectedCategory;
        set { _selectedCategory = value; OnPropertyChanged(); ApplyFilter(); }
    }

    /// <summary>返回主菜单命令</summary>
    public ICommand BackCommand { get; }

    public WidgetCenterViewModel()
    {
        AllWidgets = new ObservableCollection<WidgetItem>(WidgetService.Instance.AvailableWidgets);
        BackCommand = new RelayCommand(() => MainViewModel.Instance.RequestPage("home"));

        ApplyFilter();
    }

    /// <summary>按类别筛选</summary>
    private void ApplyFilter()
    {
        FilteredWidgets.Clear();
        var filtered = _selectedCategory == "全部"
            ? AllWidgets.AsEnumerable()
            : AllWidgets.Where(w => w.Category == _selectedCategory);

        foreach (var w in filtered)
            FilteredWidgets.Add(w);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
