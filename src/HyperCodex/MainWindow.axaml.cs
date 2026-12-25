using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using HyperCodex.Core;

namespace HyperCodex.Views;

public partial class MainWindow : Window
{
    static readonly string VersionLabel = "V" + typeof(MainWindow).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion;
    readonly Manager mgr;
    SidebarCaptureWatcher sidebarWatcher;
    static bool IsMock => Environment.GetEnvironmentVariable("HYPERCODEX_MOCK") == "1";
    DispatcherTimer autoTimer;
    DispatcherTimer watchdog;
    int refreshSeconds = 60;
    volatile bool busy;
    volatile bool paused;
    volatile bool switching;        // 切换账号流程进行中（后台线程执行 Manager.Switch，界面不冻结）
    volatile bool collecting;       // 收录当前登录账号流程进行中（后台线程执行 Manager.CollectCurrent，界面不冻结）
    volatile bool pendingRefresh;   // 忙时收到的强制刷新请求（收录/切换后）：等当前轮结束立刻补一轮，不丢请求
    volatile bool pendingCollect;   // 忙时点的「收录当前登录的账号」：本轮结束后自动执行
    string pendingSwitchSlot;       // 忙时点的「切换并使用选中账号」：本轮结束后自动执行
    int runSeq;
    DateTime lastRefresh = DateTime.MinValue;
    DateTime busySince = DateTime.MinValue;

    public MainWindow(Manager m)
    {
        mgr = m;
        InitializeComponent();
        Title = "HyperCodex " + VersionLabel;
        SidebarStatus.Text = VersionLabel + " · " + SidebarStatus.Text;

        var pngPath = Path.Combine(mgr.Root, "assets", "app-72.png");
        try { if (File.Exists(pngPath)) IconBox.Source = new Bitmap(pngPath); } catch { }
        var icoPath = Path.Combine(mgr.Root, "assets", "app.ico");
        try { if (File.Exists(icoPath)) Icon = new WindowIcon(icoPath); } catch { }

        PathLabel.Text = IsMock
            ? "Codex 目录：C:\\Users\\You\\.codex  (点击更改)"
            : "Codex 目录：" + mgr.CodexHome + "  (点击更改)";

        BtnRefresh.Click += (s, e) => Safe(() => RefreshAsync(false));
        BtnAdd.Click += async (s, e) =>
        {
            paused = true;   // 弹窗期间暂停自动刷新
            try
            {
                var dlg = new AddAccountWindow(mgr, IsMock);
                var result = await dlg.ShowDialog<string>(this);
                if (result != null)
                {
                    RefreshAsync(false, true);
                    SetStatus(result);
                }
            }
            finally { paused = false; }
        };
        PathBox.PointerPressed += async (s, e) => await PickCodexHome();
        BtnOpen.Click += (s, e) =>
        {
            if (IsMock) { SetStatus("示例模式：不执行真实操作"); return; }
            try { mgr.StartCodex(); SetStatus("已请求启动 Codex"); }
            catch (Exception ex) { SetStatus("启动失败：" + ex.Message); }
        };
        BtnCollect.Click += (s, e) => DoCollect();
        BtnSwitch.Click += (s, e) =>
        {
            if (IsMock) { SetStatus("示例模式：不执行真实操作"); return; }
            var row = List.SelectedRow;
            if (row == null) { SetStatus("请先在列表里选中一个账号"); return; }
            if (switching) return;
            if (busy || pendingCollect || collecting)
            {
                pendingSwitchSlot = row.Slot;
                SetStatus((collecting ? "正在收录账号" : "正在刷新用量") + "，完成后自动切换到 " + row.Email + "…");
                return;
            }
            _ = BeginSwitchAsync(row.Slot);
        };

        Opened += (s, e) =>
        {
            WindowsChrome.DarkTitleBar(this);
            StartAutoTimer();
            StartWatchdog();
            StartSidebarWatcher();
            RefreshAsync(false);
        };
        Activated += (s, e) => MaybeRefreshOnOpen();
        Closed += (s, e) => sidebarWatcher?.Dispose();
    }

    void StartSidebarWatcher()
    {
        if (IsMock) return;
        sidebarWatcher = new SidebarCaptureWatcher(mgr, message =>
            Dispatcher.UIThread.Post(() => SidebarStatus.Text = VersionLabel + " · " + message));
        sidebarWatcher.Start();
    }

    // 收录当前登录的账号；若正好有一轮刷新/切换在跑，排队等当前操作结束自动执行（不再让用户白等 60 秒）
    void DoCollect()
    {
        if (IsMock) { SetStatus("示例模式：不执行真实操作"); return; }
        if (collecting) return;
        if (busy || switching)
        {
            pendingCollect = true;
            SetStatus(switching ? "正在切换账号，完成后自动收录当前登录的账号…" : "正在刷新用量，本轮结束后自动收录当前登录的账号…");
            return;
        }
        collecting = true;
        paused = true;
        BtnCollect.IsEnabled = false;
        SetStatus("正在收录当前登录的账号…");
        Task.Run(() =>
        {
            string res = null;
            string err = null;
            try { res = mgr.CollectCurrent(s => Dispatcher.UIThread.Post(() => SetStatus(s))); }
            catch (Exception ex) { err = ex.Message; }
            Dispatcher.UIThread.Post(() =>
            {
                collecting = false;
                paused = false;
                BtnCollect.IsEnabled = true;
                if (err != null)
                {
                    SetStatus("收录失败：" + err);
                    _ = Dialogs.Alert(this, "收录失败", err);
                }
                else
                {
                    SetStatus(res);
                    if (pendingSwitchSlot != null) RunPendingAfterRound();
                    else RefreshAsync(false, true);
                }
            });
        });
    }

    // 切换账号：关停 Codex、回写登录态、写 auth.json、携带项目归属、重启 Codex 都在后台线程做，
    // 避免关进程的 1.5 秒 + token 续期网络请求把窗口卡成「未响应」。
    async Task BeginSwitchAsync(string slot)
    {
        if (switching) return;
        switching = true;
        paused = true;
        BtnSwitch.IsEnabled = false;
        BtnRefresh.IsEnabled = false;
        BtnCollect.IsEnabled = false;
        BtnAdd.IsEnabled = false;
        try
        {
            SetStatus("正在切换账号…");
            var email = await Task.Run(() => mgr.Switch(slot, s => Dispatcher.UIThread.Post(() => SetStatus(s))));
            var note = string.IsNullOrEmpty(mgr.LastSwitchNote) ? "" : " · " + mgr.LastSwitchNote;
            SetStatus("已切换到 " + email + "，Codex 正在启动" + note);
        }
        catch (Exception ex)
        {
            SetStatus("切换失败：" + ex.Message);
            await Dialogs.Alert(this, "切换失败", ex.Message);
        }
        finally
        {
            switching = false;
            BtnSwitch.IsEnabled = true;
            BtnRefresh.IsEnabled = true;
            BtnCollect.IsEnabled = true;
            BtnAdd.IsEnabled = true;
            paused = false;
            RefreshAsync(false, true);
        }
    }

    // 轮次收尾后统一处理排队中的用户操作（切换 > 收录 > 强制刷新）
    void RunPendingAfterRound()
    {
        var ps = pendingSwitchSlot;
        pendingSwitchSlot = null;
        if (ps != null)
        {
            pendingRefresh = false;
            _ = BeginSwitchAsync(ps);
            return;
        }
        if (pendingCollect)
        {
            pendingCollect = false;
            pendingRefresh = false;
            DoCollect();
            return;
        }
        if (pendingRefresh)
        {
            pendingRefresh = false;
            RefreshAsync(false, true);
        }
    }

    async Task PickCodexHome()
    {
        if (IsMock) { SetStatus("示例模式：不执行真实操作"); return; }
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "选择 Codex 数据目录（里面有 auth.json 的那个文件夹，通常是 用户目录\\.codex）",
            AllowMultiple = false
        });
        if (folders.Count == 0) return;
        var picked = folders[0].TryGetLocalPath();
        if (string.IsNullOrEmpty(picked)) return;
        if (!File.Exists(Path.Combine(picked, "auth.json")) && !File.Exists(Path.Combine(picked, "config.toml")))
        {
            var ok = await Dialogs.Confirm(this, "确认目录",
                "这个目录里没有 auth.json / config.toml，可能不是 Codex 数据目录。仍然使用它吗？");
            if (!ok) return;
        }
        sidebarWatcher?.Dispose();
        mgr.SetCodexHome(picked);
        StartSidebarWatcher();
        PathLabel.Text = "Codex 目录：" + mgr.CodexHome + "  (点击更改)";
        SetStatus("已指定 Codex 数据目录");
        RefreshAsync(false, true);
    }

    // 按账号数量决定表格卡片与窗口高度：2 行起步，最多 5 行，更多在表格内滚动
    void LayoutFor(int count)
    {
        int rows = Math.Max(2, Math.Min(count, 5));
        double cardH = 34 + rows * 40 + 6;
        ListCard.Height = cardH;

        double btnY = 116 + cardH + 16;
        BtnRefresh.SetValue(Canvas.TopProperty, btnY);
        BtnAdd.SetValue(Canvas.TopProperty, btnY);
        BtnCollect.SetValue(Canvas.TopProperty, btnY);
        BtnOpen.SetValue(Canvas.TopProperty, btnY);
        BtnSwitch.SetValue(Canvas.TopProperty, btnY);
        AddHintBox.SetValue(Canvas.TopProperty, btnY);

        Divider.SetValue(Canvas.TopProperty, btnY + 54);
        StatusBox.SetValue(Canvas.TopProperty, btnY + 66);
        PathBox.SetValue(Canvas.TopProperty, btnY + 66);

        ClientSize = new Size(1056, btnY + 104);
    }

    void MaybeRefreshOnOpen()
    {
        if (busy || paused) return;
        if (WindowState == WindowState.Minimized) return;
        double age = lastRefresh == DateTime.MinValue ? 99999 : (DateTime.Now - lastRefresh).TotalSeconds;
        if (age < 5) return;
        RefreshAsync(true);
    }

    // 看门狗：定时器万一停了或某轮刷新挂死，这里兜底，保证窗口可见时数据不会一直停着
    void StartWatchdog()
    {
        if (watchdog != null) return;
        watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        watchdog.Tick += (s, e) =>
        {
            if (WindowState == WindowState.Minimized) return;
            if (RefreshPolicy.BusyStuck(busy, busySince, DateTime.Now))
            {
                runSeq++;   // 作废挂死那轮：其收尾回调不再改状态
                busy = false;
                busySince = DateTime.MinValue;
                BtnRefresh.IsEnabled = true;
                RunPendingAfterRound();
            }
            if (RefreshPolicy.StaleIdle(busy, paused, lastRefresh, refreshSeconds, DateTime.Now)) RefreshAsync(true);
        };
        watchdog.Start();
    }

    void Safe(Action act)
    {
        try { act(); }
        catch (Exception ex) { SetStatus("操作失败：" + ex.Message); }
    }

    void SetStatus(string text)
    {
        StatusLabel.Text = text;
        ToolTip.SetTip(StatusLabel, text);   // 状态栏窄时悬停可看全文
    }

    // 用量分档：0 充足(<70)、1 偏高(70~90)、2 告急(90~100)、3 已用尽(≥99.5)、-1 无数据
    static int Level(double pct)
    {
        if (pct < 0) return -1;
        if (pct >= Manager.ExhaustedUsedPercent) return 3;
        if (pct >= 90) return 2;
        if (pct >= 70) return 1;
        return 0;
    }

    static Color BandColor(int level) => level switch
    {
        3 => UiTheme.Danger,
        2 => UiTheme.Orange,
        1 => UiTheme.Warn,
        0 => UiTheme.Accent,
        _ => UiTheme.Text
    };

    static double Percent(string pct)
    {
        if (string.IsNullOrEmpty(pct)) return -1;
        return double.TryParse(pct.TrimEnd('%'), out var d) ? d : -1;
    }

    static string RemainText(double used)
    {
        if (used < 0) return "—";
        return (int)Math.Round(Math.Max(0, 100 - used)) + "%";
    }

    int LoadRefreshSeconds()
    {
        try
        {
            if (File.Exists(mgr.SettingsPath))
            {
                var st = Json.Map(Json.Parse(File.ReadAllText(mgr.SettingsPath)));
                long v = Json.Long(st, "refresh_seconds");
                if (v >= 15 && v <= 3600) return (int)v;
            }
        }
        catch { }
        return 60;
    }

    void StartAutoTimer()
    {
        refreshSeconds = LoadRefreshSeconds();
        if (autoTimer == null)
        {
            autoTimer = new DispatcherTimer();
            autoTimer.Tick += (s, e) =>
            {
                if (WindowState == WindowState.Minimized) return;
                RefreshAsync(true);
            };
        }
        autoTimer.Interval = TimeSpan.FromSeconds(refreshSeconds);
        autoTimer.Start();
    }

    void RefreshAsync(bool isAuto) => RefreshAsync(isAuto, false);

    // force=true 时忽略 paused（切换/收录/弹窗自己收尾时要用）
    void RefreshAsync(bool isAuto, bool force)
    {
        // 开发/截图用：HYPERCODEX_MOCK=1 时渲染示例数据，不读真实账号、不发网络请求
        if (Environment.GetEnvironmentVariable("HYPERCODEX_MOCK") == "1")
        {
            lastRefresh = DateTime.Now;
            ApplyRows(MockRows(), isAuto);
            return;
        }
        // 卡死自愈：超过硬上限还 busy 说明那次刷新已经废了，作废并重开
        if (RefreshPolicy.BusyStuck(busy, busySince, DateTime.Now)) { runSeq++; busy = false; }
        if (busy) { if (RefreshPolicy.QueueForce(busy, force)) pendingRefresh = true; return; }   // 忙时强制刷新排队，等当前轮收尾立刻补上
        if (paused && !force) return;
        pendingRefresh = false;
        busy = true;
        busySince = DateTime.Now;
        int id = ++runSeq;
        if (!isAuto) SetStatus("正在查询各账号用量…");
        BtnRefresh.IsEnabled = false;

        Task.Run(() =>
        {
            List<Manager.UsageRow> rows = null;
            string err = null;
            try { rows = mgr.RefreshUsage(); }
            catch (Exception ex) { err = ex.Message; }

            Dispatcher.UIThread.Post(() =>
            {
                if (id != runSeq) return;   // 已被看门狗作废的轮次：不碰状态
                busy = false;
                busySince = DateTime.MinValue;
                BtnRefresh.IsEnabled = true;
                if (rows == null) SetStatus("刷新失败：" + err);
                else { lastRefresh = DateTime.Now; ApplyRows(rows, isAuto); }
                RunPendingAfterRound();
            });
        });
    }

    // 示例数据（仅 HYPERCODEX_MOCK=1）：两个虚构账号，覆盖常见展示状态
    static List<Manager.UsageRow> MockRows()
    {
        var now = DateTime.Now;
        return new List<Manager.UsageRow>
        {
            new Manager.UsageRow
            {
                Slot = "acc-alice", Email = "alice@example.com", Plan = "plus",
                P5 = "100%", P7 = "79%", R5 = "-", R7 = "3天4小时", Active = false,
                Sub = new Manager.SubInfo
                {
                    Expires = now.AddDays(13).Date.AddHours(17).AddMinutes(45),
                    WillRenew = false, Active = true, Cards = 1, CardsUsable = 1,
                    CardNextExpiry = now.AddDays(12).Date.AddHours(13).AddMinutes(40),
                    Fetched = DateTime.UtcNow
                }
            },
            new Manager.UsageRow
            {
                Slot = "acc-bob", Email = "bob@example.com", Plan = "plus",
                P5 = "61%", P7 = "73%", R5 = "2小时13分", R7 = "5天1小时", Active = true,
                Sub = new Manager.SubInfo
                {
                    Expires = now.AddDays(30).Date.AddHours(3).AddMinutes(24),
                    WillRenew = true, Active = true, Cards = 1, CardsUsable = 1,
                    CardNextExpiry = now.AddDays(12).Date.AddHours(13).AddMinutes(43),
                    Fetched = DateTime.UtcNow
                }
            }
        };
    }

    void ApplyRows(List<Manager.UsageRow> rows, bool isAuto)
    {
        var keepSlot = List.SelectedRow?.Slot;
        List.Rows.Clear();
        foreach (var r in rows)
        {
            var row = new Controls.AccountList.Row
            {
                Slot = r.Slot,
                Email = r.Email ?? "(未知)",
                Plan = r.Plan ?? "",
                P5 = r.P5,
                P7 = r.P7,
                R5 = r.R5,
                R7 = r.R7,
                Active = r.Active
            };
            double p7 = Percent(r.P7);
            // 周额度耗尽时 5h 也按空显示；周额度恢复后恢复接口返回值。
            double p5 = Manager.EffectiveP5Used(Percent(r.P5), p7);
            int l5 = Level(p5);
            int l7 = Level(p7);
            int worst = Math.Max(l5, l7);
            string win = l5 >= l7 ? "5h" : "整周";

            row.P5 = RemainText(p5);
            row.P7 = RemainText(p7);
            row.U5 = p5 < 0 ? -1 : Math.Max(0, 100 - p5);
            row.U7 = p7 < 0 ? -1 : Math.Max(0, 100 - p7);

            if (r.NeedLogin) row.State = "● 需重新登录";
            else if (r.Stale) row.State = "● 网络异常";
            else if (r.Err != null) row.State = "● 查询失败";
            else if (worst == 3)
            {
                if (l5 == 3 && l7 == 3) row.State = "● 额度已耗尽";
                else row.State = "● " + (l5 == 3 ? "5h" : "整周") + " 已耗尽";
            }
            else if (worst == 2) row.State = "● " + win + " 余量告急";
            else if (worst == 1) row.State = "● " + win + " 余量偏低";
            else if (worst < 0) row.State = "● 无数据";
            else if (r.Active) row.State = "● 使用中";
            else row.State = "● 余量充足";

            if (r.Sub != null)
            {
                var si = r.Sub;
                if (si.Expires != DateTime.MinValue)
                {
                    double daysLeft = (si.Expires - DateTime.Now).TotalDays;
                    row.SubDate = si.Expires.ToString("MM-dd HH:mm");
                    if (daysLeft < 0) { row.SubNote = "已过期"; row.SubNoteColor = UiTheme.Danger; }
                    else if (!si.WillRenew)
                    {
                        row.SubNote = "到期不续 · 剩" + (int)Math.Ceiling(daysLeft) + "天";
                        row.SubNoteColor = daysLeft <= 7 ? UiTheme.Orange : UiTheme.Warn;
                    }
                    else { row.SubNote = "自动续费"; row.SubNoteColor = UiTheme.Muted; }
                }
                if (si.Cards >= 0)
                {
                    row.CardsText = si.Cards + " 张";
                    if (si.CardNextExpiry != DateTime.MinValue)
                    {
                        double cd = (si.CardNextExpiry - DateTime.Now).TotalDays;
                        row.CardsNote = si.CardNextExpiry.ToString("MM-dd HH:mm") + " 到期";
                        row.CardsNoteColor = cd <= 3 ? UiTheme.Orange : UiTheme.Muted;
                    }
                    else
                    {
                        row.CardsNote = "可用 " + Math.Max(0, si.CardsUsable);
                        row.CardsNoteColor = si.CardsUsable > 0 ? UiTheme.Accent : UiTheme.Muted;
                    }
                }
            }

            row.Color = UiTheme.Text;
            row.Color5 = BandColor(l5);
            row.Color7 = BandColor(l7);
            row.StateColor = r.NeedLogin ? UiTheme.Warn : (r.Stale ? UiTheme.Muted : (r.Err != null ? UiTheme.Danger : BandColor(worst)));
            if (r.Active) row.Bold = true;
            List.Rows.Add(row);
        }

        List.ActiveSlot = rows.FirstOrDefault(x => x.Active)?.Slot;
        List.SelectedIndex = -1;
        if (keepSlot != null)
            for (int i = 0; i < List.Rows.Count; i++)
                if (List.Rows[i].Slot == keepSlot) { List.SelectedIndex = i; break; }
        LayoutFor(rows.Count);
        List.InvalidateVisual();

        var active = rows.FirstOrDefault(x => x.Active);
        bool ok = active != null;
        CurrentPill.Background = UiTheme.Brush(ok ? UiTheme.PillOkFill : UiTheme.PillBadFill);
        CurrentPill.BorderBrush = UiTheme.Brush(ok ? UiTheme.PillOkBorder : UiTheme.PillBadBorder);
        CurrentText.Foreground = ok ? UiTheme.AccentB : UiTheme.DangerB;
        CurrentText.Text = ok ? "● 当前使用  " + active.Email
            : (rows.Count == 0 ? "○ 还没有账号" : "○ 未识别当前账号");

        if (rows.Count == 0)
        {
            SetStatus("列表里还没有账号，点「添加账号」按引导登录一次即可收录");
            return;
        }
        string connTail = string.IsNullOrEmpty(mgr.LastConnLabel) ? "" : " · 连接:" + mgr.LastConnLabel;
        bool anyStale = false;
        string needLoginEmails = "";
        string needLoginReasons = "";
        foreach (var r in rows)
        {
            if (r.Stale) anyStale = true;
            if (r.NeedLogin)
            {
                needLoginEmails += (needLoginEmails.Length == 0 ? "" : "、") + r.Email;
                var reason = string.IsNullOrEmpty(r.Err) ? "登录态已失效，需重新登录" : r.Err;
                if (!needLoginReasons.Contains(reason))
                    needLoginReasons += (needLoginReasons.Length == 0 ? "" : "；") + reason;
            }
        }
        string now = DateTime.Now.ToString("HH:mm:ss");
        if (needLoginEmails.Length > 0)
            SetStatus("登录态失效：" + needLoginEmails + " —— " + needLoginReasons + "。在 Codex 里重新登录后，点「收录当前登录的账号」即可恢复");
        else if (anyStale)
            SetStatus("网络异常：部分账号暂不可刷新，稍后自动重试 · " + now + connTail);
        else if (active == null)
        {
            // 全部账号都能刷新、但没有一行标「使用中」：说明 Codex 当前登录的不是已收录账号
            if (File.Exists(mgr.LiveAuth))
                SetStatus("当前 Codex 登录的账号不在列表里，点「收录当前登录的账号」即可加入 · " + now);
            else
                SetStatus("当前 Codex 未登录，登录后点「收录当前登录的账号」即可加入 · " + now);
        }
        else
            SetStatus((isAuto ? "已自动刷新 · " : "用量已刷新 · ") + now + " · 每 " + refreshSeconds + " 秒自动刷新" + connTail);
    }
}
