using System;
using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using HyperCodex.Core;
using HyperCodex.Views;

namespace HyperCodex;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            var mgr = new Manager(root);
            // 调试/截图：--dialog 直接显示「添加账号」弹窗（配合 HYPERCODEX_MOCK=1 为示例模式）
            if (Environment.GetCommandLineArgs().Contains("--dialog"))
                desktop.MainWindow = new AddAccountWindow(mgr, Environment.GetEnvironmentVariable("HYPERCODEX_MOCK") == "1");
            else
                desktop.MainWindow = new MainWindow(mgr);
        }

        base.OnFrameworkInitializationCompleted();
    }
}