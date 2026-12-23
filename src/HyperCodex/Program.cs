using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using HyperCodex.Core;

namespace HyperCodex;

class Program
{
    [DllImport("kernel32.dll")]
    static extern bool AttachConsole(int dwProcessId);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hWnd);

    // 整个 GUI 生命周期内持有，防止被 GC 提前释放导致锁失效
    static SingleInstance instanceGuard;

    [STAThread]
    public static int Main(string[] args)
    {
        var nogui = args.Any(a => a.Equals("--nogui", StringComparison.OrdinalIgnoreCase));
        var collect = args.Any(a => a.Equals("--collect", StringComparison.OrdinalIgnoreCase));
        var debug = args.Any(a => a.Equals("--debug", StringComparison.OrdinalIgnoreCase));
        var mock = Environment.GetEnvironmentVariable("HYPERCODEX_MOCK") == "1";
        string switchTo = args.Length >= 2 && args[0].Equals("--switch", StringComparison.OrdinalIgnoreCase) ? args[1] : null;

        if (nogui || collect || debug || switchTo != null)
        {
            // WinExe 子系统没有控制台：附加到父进程控制台，让 CLI 输出可见
            if (OperatingSystem.IsWindows()) { try { AttachConsole(-1); } catch { } }
            try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
            return Cli(switchTo, debug, collect);
        }

        // 单实例：示例模式不加锁（方便同时开截图/调试窗口），真实模式第二次启动只唤起已有窗口后退出
        if (!mock)
        {
            var root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            instanceGuard = SingleInstance.TryAcquire(root);
            if (instanceGuard == null)
            {
                ActivateExistingWindow();
                return 0;
            }
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    // Windows：把已运行的 HyperCodex 主窗口还原并提到前台，让用户双击 exe 时不至于「什么都没发生」
    static void ActivateExistingWindow()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var me = Environment.ProcessId;
            foreach (var p in Process.GetProcessesByName("HyperCodex"))
            {
                if (p.Id == me) continue;
                var h = p.MainWindowHandle;
                if (h == IntPtr.Zero) continue;
                ShowWindow(h, 9);   // SW_RESTORE
                SetForegroundWindow(h);
                break;
            }
        }
        catch { }
    }

    static int Cli(string switchTo, bool debug, bool collect)
    {
        var root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var mgr = new Manager(root);

        if (switchTo != null)
        {
            try
            {
                var mail = mgr.Switch(switchTo, s => Console.WriteLine(s));
                Console.WriteLine("已切换: " + mail);
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("切换失败: " + ex.Message);
                return 1;
            }
        }

        if (debug)
        {
            Console.WriteLine("Root=" + root);
            Console.WriteLine("LiveAuth=" + mgr.LiveAuth + " exists=" + File.Exists(mgr.LiveAuth));
            foreach (var s in mgr.LoadIndex())
            {
                Console.WriteLine("slot=" + s.Slot + " email=" + s.Email + " path=" + s.AuthPath
                    + " exists=" + File.Exists(s.AuthPath));
                var a = mgr.ReadAuth(s.AuthPath);
                Console.WriteLine("   auth读取=" + (a == null ? "null" : "ok, keys=" + a.Count)
                    + " emailFromToken=" + Manager.EmailOf(a) + " accId=" + Manager.AccountIdOf(a));
            }
            return 0;
        }

        if (collect)
        {
            try { Console.WriteLine(mgr.CollectCurrent()); }
            catch (Exception ex)
            {
                Console.WriteLine("收录失败: " + ex.Message);
                return 1;
            }
        }

        foreach (var r in mgr.RefreshUsage())
        {
            string subText = "会员到期=未知";
            string cardText = "重置卡=未知";
            if (r.Sub != null)
            {
                if (r.Sub.Expires != DateTime.MinValue)
                    subText = "会员到期=" + r.Sub.Expires.ToString("yyyy-MM-dd HH:mm") + (r.Sub.WillRenew ? "(自动续费)" : "(到期不续)");
                if (r.Sub.Cards >= 0)
                {
                    cardText = "重置卡=" + r.Sub.Cards + "张(可用" + Math.Max(0, r.Sub.CardsUsable) + ")";
                    if (r.Sub.CardNextExpiry != DateTime.MinValue)
                        cardText += " 最近到期=" + r.Sub.CardNextExpiry.ToString("yyyy-MM-dd HH:mm");
                }
            }
            Console.WriteLine(string.Format("{0} | {1} | 5h={2} (重置 {3}) | 7d={4} (重置 {5}) | {6} | {7} | {8}",
                r.Email, r.Plan, r.P5, r.R5, r.P7, r.R7, subText, cardText,
                r.Active ? "使用中" : (r.NeedLogin ? "需重新登录（" + r.Err + "）" : (r.Stale ? "网络异常" : (r.Err != null ? "错误：" + r.Err : "")))));
        }
        return 0;
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}