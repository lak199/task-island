using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Input;

namespace TaskIsland;

/// <summary>
/// 独立翻译工具 ViewModel
/// · 顶部标题"Aura 翻译"
/// · 设置区：源语言、目标语言、翻译引擎、自动翻译开关
/// · 操作区：整篇翻译按钮
/// · 结果区：双语对照列表
/// </summary>
public class TranslatorViewModel : INotifyPropertyChanged
{
    private string _status = string.Empty;
    private bool _isBusy;
    private string _sourceLang = "自动检测";
    private string _targetLang = "中文";
    private string _engine = "Google";
    private bool _autoTranslate;

    /// <summary>源语言选项</summary>
    public string[] SourceLangs { get; } = new[] { "自动检测", "中文", "英语", "日语", "韩语" };

    /// <summary>目标语言选项</summary>
    public string[] TargetLangs { get; } = new[] { "中文", "英语", "日语", "韩语" };

    /// <summary>翻译引擎选项</summary>
    public string[] Engines { get; } = new[] { "Google", "MyMemory", "AI 翻译" };

    /// <summary>源语言</summary>
    public string SourceLang
    {
        get => _sourceLang;
        set
        {
            if (_sourceLang != value)
            {
                _sourceLang = value;
                SaveSettings();
                OnPropertyChanged();
            }
        }
    }

    /// <summary>目标语言</summary>
    public string TargetLang
    {
        get => _targetLang;
        set
        {
            if (_targetLang != value)
            {
                _targetLang = value;
                SaveSettings();
                OnPropertyChanged();
            }
        }
    }

    /// <summary>翻译引擎</summary>
    public string Engine
    {
        get => _engine;
        set
        {
            if (_engine != value)
            {
                _engine = value;
                SaveSettings();
                OnPropertyChanged();
            }
        }
    }

    /// <summary>检测到英文界面时是否自动翻译</summary>
    public bool AutoTranslate
    {
        get => _autoTranslate;
        set
        {
            if (_autoTranslate != value)
            {
                _autoTranslate = value;
                SaveSettings();
                // 英文界面检测服务在 App 启动后持续运行，
                // 检测时会实时读取本设置决定弹窗还是自动翻译
                OnPropertyChanged();
            }
        }
    }

    /// <summary>状态提示</summary>
    public string Status
    {
        get => _status;
        set { if (_status != value) { _status = value; OnPropertyChanged(); } }
    }

    /// <summary>是否正在翻译中</summary>
    public bool IsBusy
    {
        get => _isBusy;
        set { if (_isBusy != value) { _isBusy = value; OnPropertyChanged(); } }
    }

    /// <summary>双语对照结果列表</summary>
    public ObservableCollection<TranslationItem> Results { get; } = new();

    /// <summary>整篇翻译命令</summary>
    public ICommand TranslateWholePageCommand { get; }

    /// <summary>清空结果命令</summary>
    public ICommand ClearCommand { get; }

    /// <summary>返回首页命令</summary>
    public ICommand BackCommand { get; }

    public TranslatorViewModel()
    {
        LoadSettings();

        TranslateWholePageCommand = new AsyncRelayCommand(TranslateWholePageAsync, () => !IsBusy);
        ClearCommand = new RelayCommand(() =>
        {
            Results.Clear();
            Status = string.Empty;
        });
        BackCommand = new RelayCommand(() => MainViewModel.Instance.RequestPage("home"));
    }

    /// <summary>从应用设置加载翻译选项</summary>
    private void LoadSettings()
    {
        var settings = SettingsService.Instance.Settings;
        _sourceLang = string.IsNullOrWhiteSpace(settings.TranslatorSourceLang) ? "自动检测" : settings.TranslatorSourceLang;
        _targetLang = string.IsNullOrWhiteSpace(settings.TranslatorTargetLang) ? "中文" : settings.TranslatorTargetLang;
        _engine = string.IsNullOrWhiteSpace(settings.TranslatorEngine) ? "Google" : settings.TranslatorEngine;
        _autoTranslate = settings.TranslatorAutoTranslate;
    }

    /// <summary>保存翻译选项到应用设置</summary>
    private void SaveSettings()
    {
        SettingsService.Instance.Update(s =>
        {
            s.TranslatorSourceLang = _sourceLang;
            s.TranslatorTargetLang = _targetLang;
            s.TranslatorEngine = _engine;
            s.TranslatorAutoTranslate = _autoTranslate;
        });
    }

    /// <summary>
    /// 执行整篇翻译
    /// · 捕获当前活动窗口文本
    /// · 按所选引擎一次性翻译
    /// · 结果填充到双语对照列表
    /// </summary>
    public async Task TranslateWholePageAsync()
    {
        IsBusy = true;
        Status = "正在捕获界面文本…";
        Results.Clear();

        try
        {
            var result = await TranslateService.Instance.TranslateWholePageAsync(Engine, TargetLang);

            if (result.Status == TranslationStatus.NoText)
            {
                Status = "未捕获到可翻译文本";
                return;
            }

            if (result.Status == TranslationStatus.NetworkError || result.Status == TranslationStatus.ApiError)
            {
                Status = result.ErrorMessage;
                return;
            }

            foreach (var item in result.Items)
                Results.Add(item);

            Status = $"翻译完成，共 {Results.Count} 条";

            // V52.5：不再弹出独立翻译窗口，直接在 TranslatorView 内部显示
        }
        catch (Exception ex)
        {
            Status = $"翻译失败：{ex.Message}";
            Console.WriteLine($"[TranslatorViewModel] 整篇翻译失败：{ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
