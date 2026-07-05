using System;
using System.Diagnostics;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace TaskIslandInstaller;

/// <summary>安装完成页</summary>
public partial class FinishPage : InstallerPageBase
{
    public override string Title => "安装完成";
    public override string Subtitle => "Task Island 已准备就绪";
    public override bool CanGoBack => false;
    public override string NextButtonText => "完成";

    public FinishPage()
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
        if (InstallContext != null)
        {
            var desc = this.FindControl<TextBlock>("FinishDescription");
            if (desc != null)
            {
                desc.Text = InstallContext.InstallSucceeded
                    ? $"已安装到：{InstallContext.InstallPath}"
                    : InstallContext.InstallMessage;
            }

            var pathText = this.FindControl<TextBlock>("InstallPathText");
            if (pathText != null) pathText.Text = InstallContext.InstallPath;
        }
    }

    private void OnOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        if (InstallContext == null) return;
        try
        {
            if (Directory.Exists(InstallContext.InstallPath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = InstallContext.InstallPath,
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Installer] 打开安装目录失败：{ex.Message}");
        }
    }

    public override bool ValidateBeforeNext()
    {
        if (InstallContext?.InstallSucceeded == true)
        {
            var launch = this.FindControl<CheckBox>("LaunchCheckBox")?.IsChecked ?? true;
            if (launch)
            {
                try
                {
                    var exePath = Path.Combine(InstallContext.InstallPath, "TaskIsland.exe");
                    if (File.Exists(exePath))
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = exePath,
                            UseShellExecute = true
                        });
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Installer] 启动主程序失败：{ex.Message}");
                }
            }
        }
        return true;
    }
}
