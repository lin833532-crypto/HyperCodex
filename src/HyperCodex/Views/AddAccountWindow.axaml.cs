using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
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
        ClientSize = new Size(660, 416);
        Hint.Text = mock ? "示例模式：按钮不执行真实操作" : "登录态文件：" + mgr.LiveAuth;

        // 关停 Codex 需要约 1.5 秒，放后台线程执行，弹窗不冻结、提示文字随进度刷新
        BtnStart.Click += async (s, e) =>
        {
            if (mock) { Hint.Text = "示例模式：不执行真实操作"; return; }
            BtnStart.IsEnabled = false;
            BtnFinish.IsEnabled = false;
            Hint.Text = "正在关闭 Codex…";
            try
            {
                await Task.Run(() => mgr.StartLoginMode(t => Dispatcher.UIThread.Post(() => Hint.Text = t)));
            }
            catch (Exception ex) { Hint.Text = "启动失败：" + ex.Message; }
            finally
            {
                BtnStart.IsEnabled = true;
                BtnFinish.IsEnabled = true;
            }
        };
        BtnFinish.Click += async (s, e) =>
        {
            if (mock) { Hint.Text = "示例模式：不执行真实操作"; return; }
            BtnStart.IsEnabled = false;
            BtnFinish.IsEnabled = false;
            Hint.Text = "正在收录当前登录的账号…";
            try
            {
                var msg = await Task.Run(() => mgr.CollectCurrent(t => Dispatcher.UIThread.Post(() => Hint.Text = t)));
                Close(msg);
            }
            catch (Exception ex)
            {
                Hint.Text = "收录失败：" + ex.Message;
                BtnStart.IsEnabled = true;
                BtnFinish.IsEnabled = true;
            }
        };
        BtnCancel.Click += (s, e) => Close(null);

        Opened += (s, e) =>
        {
            ClientSize = new Size(660, 416);
            WindowsChrome.DarkTitleBar(this);
        };
    }
}