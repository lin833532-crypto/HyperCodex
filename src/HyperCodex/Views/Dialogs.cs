using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HyperCodex.Core;

namespace HyperCodex.Views;

// 深色小弹窗（替代 MessageBox）：Alert 单按钮 / Confirm 是否两按钮
public static class Dialogs
{
    public static Task Alert(Window owner, string title, string text)
        => Show(owner, title, text, false);

    public static Task<bool> Confirm(Window owner, string title, string text)
        => Show(owner, title, text, true);

    static async Task<bool> Show(Window owner, string title, string text, bool confirm)
    {
        var tcs = new TaskCompletionSource<bool>();
        var win = new Window
        {
            Title = title,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = UiTheme.BgB,
            FontFamily = UiTheme.Font,
            FontSize = UiTheme.FontBase,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            MinHeight = 150
        };

        var panel = new StackPanel { Margin = new Thickness(24, 20) };
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = UiTheme.FontDialogTitle,
            FontWeight = FontWeight.Bold,
            Foreground = UiTheme.TextB,
            Margin = new Thickness(0, 0, 0, 12)
        });
        panel.Children.Add(new TextBlock
        {
            Text = text,
            Foreground = UiTheme.Brush(UiTheme.DialogBody),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 400
        });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0),
            Spacing = 12
        };
        if (confirm)
        {
            var no = new Button { Content = "否", Width = 90, Height = 34 };
            no.Click += (s, e) => { tcs.TrySetResult(false); win.Close(); };
            buttons.Children.Add(no);
        }
        var yes = new Button
        {
            Content = confirm ? "是" : "确定",
            Width = 90,
            Height = 34
        };
        if (confirm) yes.Classes.Add("primary");
        yes.Click += (s, e) => { tcs.TrySetResult(true); win.Close(); };
        buttons.Children.Add(yes);
        panel.Children.Add(buttons);
        win.Content = panel;

        win.Closed += (s, e) => tcs.TrySetResult(false);
        win.Opened += (s, e) => WindowsChrome.DarkTitleBar(win);
        await win.ShowDialog(owner);
        return await tcs.Task;
    }
}