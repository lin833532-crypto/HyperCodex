using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;
using HyperCodex.Core;
using Xunit;

namespace HyperCodex.Core.Tests;

// v0.5.4 侧边栏布局继承：仅验证 Codex 本地 SQLite 的读取/移植逻辑与 Manager 的切换/新增账号流程。
public class SidebarLayoutV054Tests : IDisposable
{
    readonly string root;
    readonly string codexHome;
    readonly string dbPath;

    public SidebarLayoutV054Tests()
    {
        root = Path.Combine(Path.GetTempPath(), "hc-sidebar-" + Guid.NewGuid().ToString("N"));
        codexHome = Path.Combine(root, "codex-home");
        Directory.CreateDirectory(codexHome);
        dbPath = Path.Combine(codexHome, ".codex-global-state.sqlite");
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

    static Dictionary<string, object> Section(string id, string name, string localHost, params string[] threads)
    {
        var items = new List<object>();
        foreach (var t in threads)
        {
            if (t.StartsWith("project:", StringComparison.Ordinal)) items.Add(t);
            else items.Add("codex:thread:local:" + t);
        }
        return new Dictionary<string, object>
        {
            ["id"] = id,
            ["name"] = name,
            ["hostSectionIds"] = new Dictionary<string, object> { ["local"] = localHost },
            ["itemKeys"] = items.ToArray(),
            ["appearance"] = null
        };
    }

    static Dictionary<string, object> MakeLayout(object[] sections, string[] order, string[] collapsed = null, string[] deleted = null)
    {
        return new Dictionary<string, object>
        {
            ["sections"] = sections,
            ["collapsedSectionIds"] = (collapsed ?? Array.Empty<string>()).Cast<object>().ToArray(),
            ["sectionOrder"] = order.Cast<object>().ToArray(),
            ["appServerLegacySectionIds"] = new object[0],
            ["appServerMigratedHostIds"] = new object[] { "local" },
            ["appServerDeletedSectionIds"] = (deleted ?? Array.Empty<string>()).Cast<object>().ToArray(),
            ["threadHostIds"] = new Dictionary<string, object>()
        };
    }

    static Dictionary<string, object> EmptyLayout() => new()
    {
        ["sections"] = new object[0],
        ["collapsedSectionIds"] = new object[0],
        ["sectionOrder"] = new object[0],
        ["appServerLegacySectionIds"] = new object[0],
        ["appServerMigratedHostIds"] = new object[] { "local" }
    };

    void EnsureDb()
    {
        using var conn = new SqliteConnection("Data Source=" + dbPath);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "CREATE TABLE IF NOT EXISTS settings(scope TEXT NOT NULL, key TEXT NOT NULL, value TEXT NOT NULL, PRIMARY KEY(scope, key))";
        cmd.ExecuteNonQuery();
    }

    void SetSetting(string scope, string key, string value)
    {
        using var conn = new SqliteConnection("Data Source=" + dbPath);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO settings(scope,key,value) VALUES($s,$k,$v) ON CONFLICT(scope,key) DO UPDATE SET value=excluded.value";
        cmd.Parameters.AddWithValue("$s", scope);
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    void SetProfile(string scope, string accountId, object layout, Dictionary<string, string> prefs = null)
    {
        var doc = new Dictionary<string, object> { [accountId] = layout };
        SetSetting(scope, SidebarLayoutSync.SectionKey, Json.Write(doc));
        if (prefs != null)
            foreach (var kv in prefs) SetSetting(scope, kv.Key, kv.Value);
    }

    Dictionary<string, object> GetDoc(string scope)
    {
        using var conn = new SqliteConnection("Data Source=" + dbPath);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE scope=$s AND key=$k";
        cmd.Parameters.AddWithValue("$s", scope);
        cmd.Parameters.AddWithValue("$k", SidebarLayoutSync.SectionKey);
        var v = cmd.ExecuteScalar() as string;
        return v == null ? null : Json.Map(Json.Parse(v));
    }

    string GetSetting(string scope, string key)
    {
        using var conn = new SqliteConnection("Data Source=" + dbPath);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE scope=$s AND key=$k";
        cmd.Parameters.AddWithValue("$s", scope);
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string;
    }

    SidebarLayoutSync NewSync() => new(codexHome, root);

    Manager NewManager(FakePlatform platform)
    {
        File.WriteAllText(Path.Combine(root, "settings.json"), "{\"codex_home\":\"" + codexHome.Replace("\\", "\\\\") + "\"}");
        return new Manager(root, platform);
    }

    class FakePlatform : IPlatform
    {
        public int Stops, Starts;
        public Action OnStart;
        public string Name => "Fake";
        public void StopCodex() => Stops++;
        public void StartCodex() { Starts++; OnStart?.Invoke(); }
        public string SystemProxyFor(string targetUrl) => null;
    }

    static Dictionary<string, string> FullPrefs() => new()
    {
        ["sidebar-grouped-project-chats"] = "\"true\"",
        ["sidebar-list-project-chats"] = "[]",
        ["sidebar-visible-recents-sections"] = "[\"threads\",\"chats\"]",
        ["flat-project-sidebar-preferences-v1"] = "{\"mode\":\"byProject\"}",
        ["unified-sidebar-project-order-v1"] = "[\"p1\",\"p2\"]",
        ["unified-sidebar-pinned-order-v1"] = "[\"q1\"]",
    };

    // ---------- 纯移植逻辑 ----------
    [Fact]
    public void Transplant_ReusesIdentity_PreservesIds_RetiresOldSections_AndMapsOrderAndHosts()
    {
        var sourceLayout = MakeLayout(
            new object[]
            {
                Section("s1-id", "🚀 工作", "host-work", "t1", "t2"),
                Section("s2-id", "🏠 个人", "host-personal", "t3"),
            },
            new[] { "pinned", "custom:s1-id", "custom:s2-id", "threads", "chats" });
        var shared = new SidebarLayoutSnapshot { Layout = SidebarLayoutSync.SharedLayout(sourceLayout) };

        var targetLayout = MakeLayout(
            new object[]
            {
                Section("keep-s1-id", "旧名字", "host-work", "t9"),
                Section("old-id", "旧分类", "host-old"),
            },
            new[] { "pinned", "custom:keep-s1-id", "custom:old-id", "threads" },
            collapsed: new[] { "keep-s1-id", "old-id" });

        var result = SidebarLayoutSync.Transplant(targetLayout, shared);
        var sections = (result["sections"] as object[]).Cast<Dictionary<string, object>>().ToList();
        Assert.Equal(2, sections.Count);
        // 同为 host-work 的 section 复用目标原来的 UUID
        Assert.Equal("keep-s1-id", Json.Str(sections[0], "id"));
        Assert.Equal("🚀 工作", Json.Str(sections[0], "name"));
        Assert.Equal("host-personal", Json.Str(Json.Map(sections[1]["hostSectionIds"]), "local"));
        Assert.NotEqual("keep-s1-id", Json.Str(sections[1], "id"));

        var order = (result["sectionOrder"] as object[]).Select(x => Convert.ToString(x)).ToList();
        Assert.Equal(new[] { "pinned", "custom:keep-s1-id", "custom:" + Json.Str(sections[1], "id"), "threads", "chats" }, order);

        var deleted = (result["appServerDeletedSectionIds"] as object[]).Select(x => Convert.ToString(x)).ToList();
        Assert.Contains("host-old", deleted);
        Assert.DoesNotContain("host-work", deleted);
        var collapsed = (result["collapsedSectionIds"] as object[]).Select(x => Convert.ToString(x)).ToList();
        Assert.Contains("keep-s1-id", collapsed);
        Assert.DoesNotContain("old-id", collapsed);

        var hosts = Json.Map(result["threadHostIds"]);
        Assert.Equal("local", Json.Str(hosts, "t1"));
        Assert.Equal("local", Json.Str(hosts, "t3"));
    }

    [Fact]
    public void SnapshotCacheRoundTrip_KeepsChineseNamesAndPrefs()
    {
        EnsureDb();
        var scope = "electron-owner-atoms:scope-cache";
        var layout = MakeLayout(new object[] { Section("id-1", "📦 历史会话 · 中文", "host-1") },
            new[] { "pinned", "custom:id-1", "threads" });
        SetProfile(scope, "acc-cache", layout, FullPrefs());

        var sync = NewSync();
        var snap = sync.CaptureCurrent("acc-cache");
        Assert.NotNull(snap);
        Assert.Equal(1, snap.SectionCount);
        Assert.Equal("📦 历史会话 · 中文", Json.Str(Json.Map(snap.SectionsMap["host-1"]), "name"));

        var loaded = sync.LoadCache();
        Assert.NotNull(loaded);
        Assert.Equal(snap.CanonicalKey, loaded.CanonicalKey);
        Assert.Equal("\"true\"", loaded.Prefs["sidebar-grouped-project-chats"]);
    }

    // ---------- Manager.Switch：每次以切换前实际布局为准 ----------
    [Fact]
    public void Switch_InheritsLatestLayout_AndLaterMatchesManualChanges()
    {
        EnsureDb();
        const string scopeA = "electron-owner-atoms:aaaaaaaa";
        const string scopeB = "electron-owner-atoms:bbbbbbbb";
        var layoutA = MakeLayout(
            new object[]
            {
                Section("a-s1", "🚀 工作", "host-work", "thread-a"),
                Section("a-s2", "🏠 个人", "host-personal", "thread-b"),
            },
            new[] { "pinned", "custom:a-s1", "custom:a-s2", "threads" });
        var prefsA = FullPrefs();
        prefsA.Remove("unified-sidebar-pinned-order-v1");
        SetProfile(scopeA, "acc-a", layoutA, prefsA);

        var layoutB = MakeLayout(
            new object[]
            {
                Section("keep-s1", "旧工作", "host-work", "thread-old"),
                Section("old-id", "将被删掉", "host-old"),
            },
            new[] { "pinned", "custom:keep-s1", "custom:old-id", "threads" },
            collapsed: new[] { "keep-s1", "old-id" });
        var prefsB = FullPrefs();
        SetProfile(scopeB, "acc-b", layoutB, prefsB);

        var platform = new FakePlatform();
        var mgr = NewManager(platform);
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

        var mail = mgr.Switch("acc-b", null);
        Assert.Equal("b@example.com", mail);
        Assert.Equal(1, platform.Stops);
        Assert.Equal(1, platform.Starts);
        Assert.Contains("侧边栏布局已继承", mgr.LastSwitchNote);

        // target 保留了同身份 section id，旧 section 清除，prefs 与源一致（源缺失的键被删掉）
        var docB = GetDoc(scopeB);
        var layoutB2 = Json.Map(docB["acc-b"]);
        var bSections = (layoutB2["sections"] as object[]).Cast<Dictionary<string, object>>().ToList();
        Assert.Equal(2, bSections.Count);
        Assert.Equal("keep-s1", Json.Str(bSections[0], "id"));
        Assert.Equal("🚀 工作", Json.Str(bSections[0], "name"));
        Assert.Equal("🏠 个人", Json.Str(bSections[1], "name"));
        Assert.Equal("custom:keep-s1", Convert.ToString((layoutB2["sectionOrder"] as object[])[1]));
        Assert.Contains("host-old", (layoutB2["appServerDeletedSectionIds"] as object[]).Select(x => Convert.ToString(x)));
        Assert.Equal(prefsA["sidebar-grouped-project-chats"], GetSetting(scopeB, "sidebar-grouped-project-chats"));
        Assert.Null(GetSetting(scopeB, "unified-sidebar-pinned-order-v1"));

        // 切回前，用户在 B 账号里手动调整分类（加一个分类、改顺序）
        var editedB = MakeLayout(
            new object[]
            {
                Section("keep-s1", "🚀 工作", "host-work", "thread-a"),
                Section("new-b", "✨ 新分类", "host-new", "thread-c"),
            },
            new[] { "pinned", "custom:new-b", "custom:keep-s1", "threads", "chats" });
        SetProfile(scopeB, "acc-b", editedB, prefsB);

        var mail2 = mgr.Switch("acc-a", null);
        Assert.Equal("a@example.com", mail2);
        Assert.Equal(2, platform.Stops);
        Assert.Equal(2, platform.Starts);
        // A 现在应该拿到 B 刚刚手动调整后的实际布局（无任何额外同步步骤）
        var docA = GetDoc(scopeA);
        var layoutA2 = Json.Map(docA["acc-a"]);
        var aSections = (layoutA2["sections"] as object[]).Cast<Dictionary<string, object>>().ToList();
        Assert.Equal(2, aSections.Count);
        Assert.Contains(aSections, s => Json.Str(s, "name") == "✨ 新分类");
        var orderA = (layoutA2["sectionOrder"] as object[]).Select(x => Convert.ToString(x)).ToList();
        Assert.Equal("custom:" + Json.Str(aSections.First(s => Json.Str(s, "name") == "✨ 新分类"), "id"), orderA[1]);
    }

    // ---------- 目标账号本机还没有 profile：启动等待后自动应用并重启一次 ----------
    [Fact]
    public void Switch_TargetProfileMissing_AppliesAfterCodexCreatesProfile_AndAutoReloads()
    {
        EnsureDb();
        const string scopeA = "electron-owner-atoms:aaaaaaaa";
        const string scopeB = "electron-owner-atoms:bbbbbbbb";
        var layoutA = MakeLayout(new object[] { Section("a1", "🚀 工作", "host-work", "thread-a") },
            new[] { "pinned", "custom:a1", "threads" });
        SetProfile(scopeA, "acc-a", layoutA, FullPrefs());

        var platform = new FakePlatform();
        var mgr = NewManager(platform);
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

        // 模拟 Codex 首次用 B 登录后创建 profile
        bool created = false;
        platform.OnStart = () =>
        {
            if (created) return;
            created = true;
            var doc = new Dictionary<string, object> { ["acc-b"] = EmptyLayout() };
            SetSetting(scopeB, SidebarLayoutSync.SectionKey, Json.Write(doc));
        };

        var mail = mgr.Switch("acc-b", null);
        Assert.Equal("b@example.com", mail);
        // 第一次 Start 让 Codex 建 profile → 等待命中 → Stop → 写布局 → 第二次 Start
        Assert.Equal(2, platform.Stops);
        Assert.Equal(2, platform.Starts);
        Assert.Contains("自动重新加载", mgr.LastSwitchNote);

        var docB = GetDoc(scopeB);
        var bLayout = Json.Map(docB["acc-b"]);
        Assert.Single(bLayout["sections"] as object[]);
        Assert.Equal("🚀 工作", Json.Str((Json.Map((bLayout["sections"] as object[])[0])), "name"));
    }

    // ---------- 新增账号：开始登录时记录布局，收录时应用并自动重载 ----------
    [Fact]
    public void AddAccount_StartLoginSavesPending_CollectNewAppliesAndReloads()
    {
        EnsureDb();
        const string scopeA = "electron-owner-atoms:aaaaaaaa";
        const string scopeC = "electron-owner-atoms:cccccccc";
        var layoutA = MakeLayout(
            new object[]
            {
                Section("a1", "🚀 工作", "host-work", "thread-a"),
                Section("a2", "🏠 个人", "host-personal", "thread-b"),
            },
            new[] { "pinned", "custom:a1", "custom:a2", "threads" });
        SetProfile(scopeA, "acc-a", layoutA, FullPrefs());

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
        Assert.True(File.Exists(Path.Combine(root, "sidebar-pending-layout.json")));

        // 模拟用户在 Codex 里完成新账号 C 登录：auth.json 出现，Codex 建出 C 的 profile（默认空布局）
        mgr.WriteAuth(mgr.LiveAuth, FakeAuth("c@example.com", "acc-c"));
        var docC = new Dictionary<string, object> { ["acc-c"] = EmptyLayout() };
        SetSetting(scopeC, SidebarLayoutSync.SectionKey, Json.Write(docC));

        var msg = mgr.CollectCurrent(statuses.Add);
        Assert.Contains("已收录", msg);
        Assert.Contains("已继承侧边栏布局", msg);
        Assert.Equal(2, platform.Stops);
        Assert.Equal(2, platform.Starts);
        Assert.False(File.Exists(Path.Combine(root, "sidebar-pending-layout.json")));

        var saved = Json.Map(GetDoc(scopeC)["acc-c"]);
        var sections = (saved["sections"] as object[]).Cast<Dictionary<string, object>>().ToList();
        Assert.Equal(2, sections.Count);
        Assert.Equal("🚀 工作", Json.Str(sections[0], "name"));
        Assert.Equal("🏠 个人", Json.Str(sections[1], "name"));
        var order = (saved["sectionOrder"] as object[]).Select(x => Convert.ToString(x)).ToList();
        Assert.Equal("pinned", order[0]);
        Assert.StartsWith("custom:", order[1]);
        Assert.Equal("threads", order[3]);
        Assert.Equal("\"true\"", GetSetting(scopeC, "sidebar-grouped-project-chats"));

        // 新账号已在索引中
        var idx = mgr.LoadIndex();
        Assert.Contains(idx, s => s.Email == "c@example.com");
    }
}