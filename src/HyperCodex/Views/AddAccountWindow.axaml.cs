using System;
using Avalonia;
using Avalonia.Controls;
using HyperCodex.Core;

namespace HyperCodex.Views;

public partial class AddAccountWindow : Window
{
    readonly Manager mgr;

    public AddAccountWindow(Manager m) : this(m, false) { }

    public AddAccountWindow(Manager m, bool mock)
    {
        mgr = m;
        InitializeComponent();
        ClientSize = new Size(660, 356);
        Hint.Text = mock ? "示例模式：按钮不执行真实操作" : "登录态文件：" + mgr.LiveAuth;

        BtnStart.Click += (s, e) =>
        {
            if (mock) { Hint.Text = "示例模式：不执行真实操作"; return; }
            try { mgr.StartLoginMode(t => Hint.Text = t); }
            catch (Exception ex) { Hint.Text = "启动失败：" + ex.Message; }
        };
        BtnFinish.Click += (s, e) =>
        {
            if (mock) { Hint.Text = "示例模式：不执行真实操作"; return; }
            try { Close(mgr.CollectCurrent()); }
            catch (Exception ex) { Hint.Text = "收录失败：" + ex.Message; }
        };
        BtnCancel.Click += (s, e) => Close(null);

        Opened += (s, e) =>
        {
            ClientSize = new Size(660, 356);
            WindowsChrome.DarkTitleBar(this);
        };
    }
}