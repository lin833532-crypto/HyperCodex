using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;

namespace HyperCodex.Core;

// 平台抽象：Codex 进程的关闭/启动、系统代理探测。Windows 与 macOS 各一套实现。
public interface IPlatform
{
    string Name { get; }
    void StopCodex();
    void StartCodex();
    // 返回系统代理地址（如 http://127.0.0.1:7897），无则 null
    string SystemProxyFor(string targetUrl);
}

public static class PlatformFactory
{
    public static IPlatform Create()
    {
        if (OperatingSystem.IsWindows()) return new WindowsPlatform();
        if (OperatingSystem.IsMacOS()) return new MacPlatform();
        return new LinuxPlatform();
    }
}

public class WindowsPlatform : IPlatform
{
    public string Name => "Windows";
    public const string AppId = "OpenAI.Codex_2p2nqsd0c76g0!App";

    public void StopCodex()
    {
        foreach (var name in new[] { "ChatGPT", "codex", "codex-code-mode-host", "codex-computer-use-swift" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try { p.Kill(); p.WaitForExit(3000); } catch { }
            }
        }
        System.Threading.Thread.Sleep(1500);
    }

    public void StartCodex()
    {
        try
        {
            Process.Start(new ProcessStartInfo("shell:AppsFolder\\" + AppId) { UseShellExecute = true });
        }
        catch { }
    }

    public string SystemProxyFor(string targetUrl)
    {
        try
        {
            var sp = WebRequest.GetSystemWebProxy();
            var target = new Uri(targetUrl);
            var via = sp.GetProxy(target);
            if (via != null && via != target) return via.ToString();
        }
        catch { }
        return null;
    }
}

public class MacPlatform : IPlatform
{
    public string Name => "macOS";

    public void StopCodex()
    {
        // macOS 上 Codex 已并入 ChatGPT 桌面应用；CLI 辅助进程同名
        foreach (var name in new[] { "ChatGPT", "codex", "codex-code-mode-host" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try { p.Kill(); p.WaitForExit(3000); } catch { }
            }
        }
        System.Threading.Thread.Sleep(1500);
    }

    public void StartCodex()
    {
        // 依次尝试：Codex 独立应用 bundle → 应用名 → ChatGPT 应用（Codex 视图）
        string[][] attempts =
        {
            new[] { "-b", "com.openai.codex" },
            new[] { "-a", "Codex" },
            new[] { "-b", "com.openai.chatgpt" },
            new[] { "-a", "ChatGPT" },
        };
        foreach (var a in attempts)
        {
            try
            {
                var psi = new ProcessStartInfo("open") { UseShellExecute = false };
                foreach (var x in a) psi.ArgumentList.Add(x);
                var p = Process.Start(psi);
                p.WaitForExit(3000);
                if (p.ExitCode == 0) return;
            }
            catch { }
        }
    }

    public string SystemProxyFor(string targetUrl)
    {
        // scutil --proxy 输出键值对：HTTPEnable/HTTPProxy/HTTPPort、HTTPSEnable/HTTPSProxy/HTTPSPort
        try
        {
            var psi = new ProcessStartInfo("scutil") { UseShellExecute = false, RedirectStandardOutput = true };
            psi.ArgumentList.Add("--proxy");
            using var p = Process.Start(psi);
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(3000);
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in text.Split('\n'))
            {
                var idx = line.IndexOf(':');
                if (idx <= 0) continue;
                d[line.Substring(0, idx).Trim()] = line.Substring(idx + 1).Trim();
            }
            bool https = d.TryGetValue("HTTPSEnable", out var he) && he == "1";
            bool http = d.TryGetValue("HTTPEnable", out var ee) && ee == "1";
            if (https && d.TryGetValue("HTTPSProxy", out var hp) && hp.Length > 0)
            {
                d.TryGetValue("HTTPSPort", out var port);
                return "http://" + hp + (string.IsNullOrEmpty(port) || port == "0" ? "" : ":" + port);
            }
            if (http && d.TryGetValue("HTTPProxy", out var hp2) && hp2.Length > 0)
            {
                d.TryGetValue("HTTPPort", out var port);
                return "http://" + hp2 + (string.IsNullOrEmpty(port) || port == "0" ? "" : ":" + port);
            }
        }
        catch { }
        return null;
    }
}

// Linux 预览兜底：Codex 桌面应用 Linux 版尚在预览，先保证 CLI 场景可用
public class LinuxPlatform : IPlatform
{
    public string Name => "Linux";

    public void StopCodex()
    {
        foreach (var name in new[] { "ChatGPT", "codex", "codex-code-mode-host" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try { p.Kill(); p.WaitForExit(3000); } catch { }
            }
        }
        System.Threading.Thread.Sleep(1500);
    }

    public void StartCodex()
    {
        try { Process.Start(new ProcessStartInfo("codex") { UseShellExecute = true }); } catch { }
    }

    public string SystemProxyFor(string targetUrl) => null;
}