using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using HyperCodex.Core;
using Xunit;

namespace HyperCodex.Core.Tests;

// v0.5.5：当前 Codex 没有受支持的纯本地自定义分区机制，HyperCodex 默认停用侧边栏布局继承。
// 这里验证切换 / 添加账号 / 收录都不会读写 Codex 的侧边栏数据库，也不会自动重启 Codex。
public partial class SidebarLayoutV055Tests : IDisposable
{
    readonly string root;
    readonly string codexHome;
    readonly string dbPath;
    readonly byte[] dbSentinel;

    public SidebarLayoutV055Tests()
    {
        root = Path.Combine(Path.GetTempPath(), "hc-sidebar-" + Guid.NewGuid().ToString("N"));
        codexHome = Path.Combine(root, "codex-home");
        Directory.CreateDirectory(codexHome);
        dbPath = Path.Combine(codexHome, ".codex-global-state.sqlite");
        dbSentinel = Encoding.UTF8.GetBytes("SENTINEL-SQLITE-BYTES::" + Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(dbPath, dbSentinel);
    }

    public void Dispose()
    {
        try { Directory.Delete(root, true); } catch { }
    }

    // ---------- 测试辅助 ----------
    static string B64Url(byte[] b) =>
        Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    static string Jwt(string payloadJson) =>
        "eyJhbGciOiJIUzI1NiJ9." + B64Url(Encoding.UTF8.GetBytes(payloadJson)) + ".sig";

    static Dictionary<string, object> FakeAuth(string email, string accId, string plan = "plus", long exp = 9999999999)
    {
        var idPayload = "{\"email\":\"" + email + "\",\"https://api.openai.com/auth\":{\"chatgpt_plan_type\":\"" + plan + "\"}}";
        return new Dictionary<string, object>
        {
            ["tokens"] = new Dictionary<string, object>
            {
                ["access_token"] = Jwt("{\"exp\":" + exp + "}"),
                ["id_token"] = Jwt(idPayload),
                ["refresh_token"] = "rt-" + email,
                ["account_id"] = accId
            }
        };
    }

    Manager NewManager(FakePlatform platform)
    {
        File.WriteAllText(Path.Combine(root, "settings.json"), "{\"codex_home\":\"" + codexHome.Replace("\\", "\\\\") + "\"}");
        return new Manager(root, platform);
    }

    class FakePlatform : IPlatform
    {
        public int Stops, Starts;
        public string Name => "Fake";
        public void StopCodex() => Stops++;
        public void StartCodex() => Starts++;
        public string SystemProxyFor(string targetUrl) => null;
    }

    string DbHash() => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dbPath)));

    void WriteTwoAccountIndex(Manager mgr)
    {
        Directory.CreateDirectory(mgr.AccDir);
        var slotA = Path.Combine(mgr.AccDir, "acc-a.json");
        var slotB = Path.Combine(mgr.AccDir, "acc-b.json");
        mgr.WriteAuth(slotA, FakeAuth("a@example.com", "acc-a"));
        mgr.WriteAuth(slotB, FakeAuth("b@example.com", "acc-b"));
        mgr.WriteAuth(mgr.LiveAuth, FakeAuth("a@example.com", "acc-a"));
        mgr.WriteAuth(mgr.IndexPath, new List<object>
        {
            new Dictionary<string, object> { ["slot"] = "acc-a", ["email"] = "a@example.com", ["plan"] = "plus", ["account_id"] = "acc-a", ["auth_path"] = slotA },
            new Dictionary<string, object> { ["slot"] = "acc-b", ["email"] = "b@example.com", ["plan"] = "plus", ["account_id"] = "acc-b", ["auth_path"] = slotB },
        });
    }

    // ---------- 功能默认停用 ----------
    [Fact]
    public void SidebarLayoutInheritance_IsDisabledByDefault_WithClearReason()
    {
        Assert.False(SidebarLayoutSync.InheritanceEnabled);
        Assert.Contains("Codex", SidebarLayoutSync.DisabledReason);
        Assert.Contains("账号云端", SidebarLayoutSync.DisabledReason);
        Assert.Contains("设备隔离", SidebarLayoutSync.DisabledReason);
        Assert.Contains("停用", SidebarLayoutSync.DisabledNote);
        Assert.True(SidebarLayoutSync.HasCodexStateDatabase(codexHome));
    }

    // ---------- 切换账号：不写侧边栏库、不创建缓存/待继承文件、不额外重启 ----------
    [Fact]
    public void Switch_DoesNotTouchCodexSidebarDatabase_AndDoesNotCreateLayoutCache()
    {
        var hashBefore = DbHash();
        var platform = new FakePlatform();
        var mgr = NewManager(platform);
        WriteTwoAccountIndex(mgr);

        var statuses = new List<string>();
        var mail = mgr.Switch("acc-b", statuses.Add);

        Assert.Equal("b@example.com", mail);
        Assert.Equal(1, platform.Stops);
        Assert.Equal(1, platform.Starts);
        Assert.Equal(hashBefore, DbHash());
        Assert.False(File.Exists(Path.Combine(root, "sidebar-pending-layout.json")));
        Assert.False(File.Exists(Path.Combine(root, "sidebar-layout.cache.json")));
        Assert.DoesNotContain(statuses, s => s.Contains("继承") || s.Contains("侧边栏布局"));
        Assert.Equal(SidebarLayoutSync.DisabledNote, mgr.LastSwitchNote);
    }

    // ---------- 已有账号/旧缓存/旧 pending：全部忽略，不应用、不删除、不覆盖 ----------
    [Fact]
    public void Switch_IgnoresLegacyPendingAndCache_AndLeavesSidebarDatabaseUntouched()
    {
        var hashBefore = DbHash();
        var pending = Path.Combine(root, "sidebar-pending-layout.json");
        var cache = Path.Combine(root, "sidebar-layout.cache.json");
        var legacy = "{\"layout\":{\"sections\":{\"host-x\":{\"name\":\"🚀 泄露测试分区\",\"itemKeys\":[\"codex:thread:local:t1\"]}}},\"prefs\":{}}";
        File.WriteAllText(pending, legacy, new UTF8Encoding(false));
        File.WriteAllText(cache, legacy, new UTF8Encoding(false));

        var platform = new FakePlatform();
        var mgr = NewManager(platform);
        WriteTwoAccountIndex(mgr);
        var statuses = new List<string>();
        var mail = mgr.Switch("acc-b", statuses.Add);

        Assert.Equal("b@example.com", mail);
        Assert.Equal(1, platform.Starts);
        Assert.Equal(hashBefore, DbHash());
        Assert.DoesNotContain(statuses, s => s.Contains("继承") || s.Contains("侧边栏布局"));
        // HyperCodex 自己的旧缓存文件保持原样，但不再读取/使用
        Assert.Equal(legacy, File.ReadAllText(pending, Encoding.UTF8));
        Assert.Equal(legacy, File.ReadAllText(cache, Encoding.UTF8));
    }

    // ---------- 收录新账号：仅保存登录态，不触碰侧边栏库、不自动重启、不应用旧 pending ----------
    [Fact]
    public void CollectNewAccount_DoesNotApplyLegacyLayout_OrReloadCodex()
    {
        var hashBefore = DbHash();
        var pending = Path.Combine(root, "sidebar-pending-layout.json");
        File.WriteAllText(pending, "{\"layout\":{\"sections\":{\"host-x\":{\"name\":\"🚀 泄露测试分区\"}}},\"prefs\":{}}", new UTF8Encoding(false));

        var platform = new FakePlatform();
        var mgr = NewManager(platform);
        Directory.CreateDirectory(mgr.AccDir);
        mgr.WriteAuth(mgr.LiveAuth, FakeAuth("c@example.com", "acc-c"));

        var statuses = new List<string>();
        var msg = mgr.CollectCurrent(statuses.Add);

        Assert.Contains("已收录", msg);
        Assert.Contains("c@example.com", msg);
        Assert.DoesNotContain("继承", msg);
        Assert.DoesNotContain("布局", msg);
        Assert.Equal(0, platform.Stops);
        Assert.Equal(0, platform.Starts);
        Assert.Equal(hashBefore, DbHash());
        Assert.True(File.Exists(pending));   // 旧缓存不删除，仅忽略
        Assert.DoesNotContain(statuses, s => s.Contains("继承") || s.Contains("布局"));
        Assert.Contains(mgr.LoadIndex(), s => s.Email == "c@example.com");
    }

    // ---------- 添加账号第一步：不记录 pending 布局、不读写侧边栏库 ----------
    [Fact]
    public void StartLoginMode_DoesNotCaptureLayout_AndDoesNotWriteSidebarDatabase()
    {
        var hashBefore = DbHash();
        var platform = new FakePlatform();
        var mgr = NewManager(platform);
        Directory.CreateDirectory(mgr.AccDir);
        var slotA = Path.Combine(mgr.AccDir, "acc-a.json");
        mgr.WriteAuth(slotA, FakeAuth("a@example.com", "acc-a"));
        mgr.WriteAuth(mgr.LiveAuth, FakeAuth("a@example.com", "acc-a"));
        mgr.WriteAuth(mgr.IndexPath, new List<object>
        {
            new Dictionary<string, object> { ["slot"] = "acc-a", ["email"] = "a@example.com", ["plan"] = "plus", ["account_id"] = "acc-a", ["auth_path"] = slotA },
        });

        var statuses = new List<string>();
        mgr.StartLoginMode(statuses.Add);

        Assert.Equal(1, platform.Stops);
        Assert.Equal(1, platform.Starts);
        Assert.False(File.Exists(mgr.LiveAuth));
        Assert.False(File.Exists(Path.Combine(root, "sidebar-pending-layout.json")));
        Assert.Equal(hashBefore, DbHash());
        Assert.DoesNotContain(statuses, s => s.Contains("继承") || s.Contains("布局"));
        Assert.Contains(statuses, s => s.Contains("请勿在 Codex 里点「退出登录」"));
    }
}
