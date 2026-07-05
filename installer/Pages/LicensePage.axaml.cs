using System;
using System.IO;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace TaskIslandInstaller;

/// <summary>
/// 许可协议与隐私政策页：加载外部 EulaAndPrivacy.txt
/// </summary>
public partial class LicensePage : InstallerPageBase
{
    public override string Title => "许可协议";
    public override string Subtitle => "请阅读并同意以下条款";
    public override bool CanGoNext => InstallContext?.LicenseAccepted ?? false;

    public LicensePage()
    {
        InitializeComponent();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnNavigatedTo()
    {
        base.OnNavigatedTo();
        LoadAgreementText();
    }

    /// <summary>从内嵌资源或文件加载协议文本</summary>
    private void LoadAgreementText()
    {
        var textBlock = this.FindControl<TextBlock>("AgreementText");
        if (textBlock == null) return;

        try
        {
            // 优先尝试从文件读取（开发/发布目录）
            var filePath = Path.Combine(AppContext.BaseDirectory, "Assets", "EulaAndPrivacy.txt");
            if (File.Exists(filePath))
            {
                textBlock.Text = File.ReadAllText(filePath);
                return;
            }

            // 回退到内嵌资源
            var assembly = Assembly.GetExecutingAssembly();
            var resourceName = "TaskIslandInstaller.Assets.EulaAndPrivacy.txt";
            using var stream = assembly.GetManifestResourceStream(resourceName);
            if (stream != null)
            {
                using var reader = new StreamReader(stream);
                textBlock.Text = reader.ReadToEnd();
                return;
            }

            textBlock.Text = "未能加载许可协议与隐私政策内容。请重新下载安装程序或联系技术支持。";
        }
        catch (Exception ex)
        {
            if (textBlock != null)
                textBlock.Text = $"加载协议内容时出错：{ex.Message}";
        }
    }

    private void OnCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (InstallContext != null)
        {
            var cb = this.FindControl<CheckBox>("AcceptCheckBox");
            InstallContext.LicenseAccepted = cb?.IsChecked ?? false;

            // 通知主窗口刷新按钮状态
            var mainWindow = VisualRoot as MainWindow;
            mainWindow?.UpdateButtons();
        }
    }
}
