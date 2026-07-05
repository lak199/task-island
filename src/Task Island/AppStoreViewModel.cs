using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace TaskIsland;

/// <summary>
/// M7 应用商店 ViewModel
/// · 展示软件列表
/// · 返回主菜单
/// </summary>
public class AppStoreViewModel : INotifyPropertyChanged
{
    /// <summary>软件列表</summary>
    public ObservableCollection<AppItem> Apps { get; }

    /// <summary>返回主菜单命令</summary>
    public ICommand BackCommand { get; }

    public AppStoreViewModel()
    {
        Apps = new ObservableCollection<AppItem>(AppStoreService.Instance.Apps);
        BackCommand = new RelayCommand(() => MainViewModel.Instance.RequestPage("home"));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
