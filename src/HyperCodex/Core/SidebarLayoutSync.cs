using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace HyperCodex.Core;

public sealed record SidebarLayoutSnapshot(string Device, string SourceAccountId,
    JsonObject Layout, Dictionary<string,string> Prefs, string[] ThreadIds,
    Dictionary<string,string> ProjectAssignments);

// Only the owner-local Codex store is writable. Account sections are a different
// source of truth. Their local preferences alone cannot reproduce membership.
public sealed class SidebarLayoutSync
{
    public const bool InheritanceEnabled = false;
    public const string DisabledReason = "Codex 可向账号云端导入分区，无法保证设备隔离";
    public const string DisabledNote = "本机分组已停用";
    const string Database = ".codex-global-state.sqlite";
    const string SectionKey = "sidebar-custom-sections-v3";
    const string ThreadPrefix = "codex:thread:local:";
    const string ProjectPrefix = "codex:project:";
    static readonly string[] Preferences = { "sidebar-grouped-project-chats",
        "sidebar-visible-recents-sections", "flat-project-sidebar-preferences-v1" };
    readonly Manager manager;
    readonly string home;
    readonly string device;
    public string CachePath { get; }
    public static bool HasCodexStateDatabase(string home) => File.Exists(Path.Combine(home, Database));

    public SidebarLayoutSync(Manager manager)
    {
        this.manager = manager;
        home = manager.CodexHome;
        device = Path.GetFileName(manager.SidebarDataRoot);
        CachePath = Path.Combine(manager.SidebarDataRoot, "sidebar-layout.json");
    }

    bool Current(string id) => home == manager.CodexHome && manager.Whitelist.Contains(id)
        && Manager.AccountIdOf(manager.ReadAuth(manager.LiveAuth)) == id;

    static SqliteConnection Open(string path, bool write = false)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = path, Mode = write ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly,
            Pooling = false, DefaultTimeout = 2
        }.ToString());
        c.Open();
        return c;
    }

    sealed record Profile(string Scope, JsonObject Document, JsonObject Layout,
        Dictionary<string,string> Prefs, bool AccountView);

    static Profile Find(SqliteConnection c, SqliteTransaction tx, string id)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT scope, value FROM settings
            WHERE key=$key AND scope LIKE 'electron-owner-atoms:%'
              AND scope <> 'electron-owner-atoms:signed-out'
              AND EXISTS (SELECT 1 FROM json_each(settings.value) WHERE json_each.key=$id)
            """;
        cmd.Parameters.AddWithValue("$key", SectionKey);
        cmd.Parameters.AddWithValue("$id", id);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;
        var scope = reader.GetString(0);
        var doc = JsonNode.Parse(reader.GetString(1)).AsObject();
        if (reader.Read() || doc[id] is not JsonObject layout) return null;
        reader.Close();

        cmd.CommandText = """
            SELECT key,value FROM settings WHERE scope=$scope AND
            (key LIKE 'account-section-preferences:%' OR key IN ($p0,$p1,$p2))
            """;
        cmd.Parameters.AddWithValue("$scope", scope);
        for (int i=0; i<Preferences.Length; i++) cmd.Parameters.AddWithValue("$p"+i, Preferences[i]);
        using var rows = cmd.ExecuteReader();
        var prefs = new Dictionary<string,string>();
        bool account = false;
        while (rows.Read())
        {
            var k = rows.GetString(0);
            if (Preferences.Contains(k)) prefs[k] = rows.GetString(1);
            else if ((string)JsonNode.Parse(k[(k.IndexOf(':')+1)..])?["accountId"] == id) account = true;
        }
        return new(scope, doc, layout, prefs, account);
    }

    static IEnumerable<JsonObject> Groups(JsonObject layout) => layout["sections"].AsArray().Select(n => n.AsObject());
    static IEnumerable<string> Items(JsonObject group) => group["itemKeys"].AsArray().Select(i => (string)i);
    static bool Valid(JsonObject layout)
    {
        if (layout?["sections"] is not JsonArray { Count: > 0 } || layout["sectionOrder"] is not JsonArray order
            || layout["collapsedSectionIds"] is not JsonArray) return false;
        var ids = new HashSet<string>();
        var names = new HashSet<string>();
        var keys = new HashSet<string>();
        foreach (var g in Groups(layout))
        {
            string id = (string)g["id"], name = (string)g["name"];
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name)
                || !ids.Add(id) || !names.Add(name) || g["hostSectionIds"] is JsonObject { Count: > 0 }) return false;
            foreach (var k in Items(g))
                if (string.IsNullOrEmpty(k) || !keys.Add(k) || k.EndsWith(':') ||
                    !(k.StartsWith(ThreadPrefix, StringComparison.Ordinal) || k.StartsWith(ProjectPrefix, StringComparison.Ordinal))) return false;
        }
        return order.Select(x => (string)x).Where(k => k.StartsWith("custom:", StringComparison.Ordinal))
            .All(k => ids.Contains(k[7..]));
    }

    static bool Related(JsonObject layout, JsonObject previous)
    {
        var old = Groups(previous).ToArray();
        var items = old.SelectMany(Items).ToHashSet();
        if (items.Count > 0 && !Groups(layout).SelectMany(Items).Any()) return false;
        return Groups(layout).Any(g => old.Any(o => (string)o["id"] == (string)g["id"] ||
            (string)o["name"] == (string)g["name"]) || Items(g).Any(items.Contains));
    }

    // Keep only portable fields. Do not copy import markers, tombstones, host
    // identities, other account buckets or account-section-preferences.
    static JsonObject Portable(JsonObject layout)
    {
        var result = new JsonObject();
        foreach (var k in new[]{"sections","sectionOrder","collapsedSectionIds"})
            result[k] = layout[k].DeepClone();
        foreach (var g in Groups(result))
            foreach (var k in g.Select(p=>p.Key).Except(new[]{"id","name","itemKeys","appearance","description"}).ToArray())
                g.Remove(k);
        return result;
    }

    string[] ActiveThreads(SessionWhitelist list)
    {
        var path = Path.Combine(home, "state_5.sqlite");
        if (!File.Exists(path)) return Array.Empty<string>();
        using var db = Open(path);
        using var cmd = db.CreateCommand();
        var args = list.Accounts.Select((a,i)=>cmd.Parameters.AddWithValue("$a"+i,a.AccountId).ParameterName).ToArray();
        cmd.CommandText = $"""
            SELECT id FROM threads WHERE archived=0 AND agent_role IS NULL AND substr(source,1,1) <> char(123)
              AND rollout_path<>'' AND creator_account_id IN ({string.Join(",",args)}) ORDER BY id
            """;
        using var r = cmd.ExecuteReader();
        var ids = new List<string>();
        while(r.Read()) ids.Add(r.GetString(0));
        return ids.ToArray();
    }

    static Dictionary<string,string> Assignments(SqliteConnection c, HashSet<string> ids)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE scope='global' AND key='thread-project-assignments'";
        var assignments = new Dictionary<string,string>();
        if (cmd.ExecuteScalar() is string raw)
            foreach (var (key, value) in JsonNode.Parse(raw).AsObject())
                if (ids.Contains(key) && (string)value?["projectKind"]=="local" && (string)value["projectId"] is string project)
                    assignments[key] = project;
        return assignments;
    }

    void Save(string path, string data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        if (File.Exists(path) && File.ReadAllText(path)==data) return;
        var temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp,data);
            if (File.Exists(path)) File.Replace(temp,path,path+".bak");
            else File.Move(temp,path);
            if (File.ReadAllText(path)!=data) throw new IOException("无法核对分组快照");
        }
        finally { File.Delete(temp); }
    }

    public SidebarLayoutSnapshot LoadCache()
    {
        var list = manager.Whitelist;
        if (!list.Enabled || !File.Exists(CachePath)) return null;
        var snap = JsonSerializer.Deserialize<SidebarLayoutSnapshot>(File.ReadAllText(CachePath));
        return snap?.Device == device && list.Contains(snap.SourceAccountId) && Valid(snap.Layout)
            && snap.Prefs != null && snap.Prefs.Keys.All(Preferences.Contains) ? snap : null;
    }
    public bool Capture(string id, Action<string> status)
    {
        if (!Current(id)) return false;
        if (!HasCodexStateDatabase(home))
        {
            status?.Invoke("未找到本地分组数据库");
            return false;
        }
        using var c = Open(Path.Combine(home,Database));
        var profile = Find(c,null,id);
        if (profile == null || !Valid(profile.Layout))
        {
            status?.Invoke("本地分组为空或无法确认归属，保留快照");
            return false;
        }
        var old = LoadCache();
        if (File.Exists(CachePath) && old == null)
        {
            status?.Invoke("快照来源已失效，未覆盖");
            return false;
        }
        var layout = Portable(profile.Layout);
        if (!profile.AccountView && old != null && !Related(layout,old.Layout))
        {
            status?.Invoke("分组与已有快照不匹配，未覆盖");
            return false;
        }

        // An account-backed view can leave a stale owner-local layout behind.
        // Never promote it over an existing verified local layout.
        if (profile.AccountView && old == null)
        {
            status?.Invoke("检测到账号分区，请从使用本地分组的白名单账号初始化");
            return false;
        }
        var threads = ActiveThreads(manager.Whitelist);
        var source = profile.AccountView ? old.SourceAccountId : id;
        if (profile.AccountView) layout = old.Layout;
        var ids = threads.Concat(Groups(layout).SelectMany(Items)
            .Where(k=>k.StartsWith(ThreadPrefix,StringComparison.Ordinal)).Select(k=>k[ThreadPrefix.Length..])).ToHashSet();
        var snap = new SidebarLayoutSnapshot(device,source,layout,
            profile.AccountView ? old.Prefs : profile.Prefs, threads, Assignments(c,ids));
        if (!Current(id) || !manager.Whitelist.Contains(source)) return false;
        Save(CachePath,JsonSerializer.Serialize(snap));
        status?.Invoke(profile.AccountView ? "检测到账号分区，仅更新本地会话索引" :
            $"本地已记录 {Groups(layout).Count()} 组");
        return true;
    }

    static JsonObject Translate(JsonObject source, JsonObject target)
    {
        var prior = Groups(target).ToDictionary(g => (string)g["name"]);
        var reserved = Groups(source).Select(g=>(string)g["name"]).ToHashSet();
        var result = target.DeepClone().AsObject();
        var groups = new JsonArray();
        var map = new Dictionary<string,string>();
        var hosts = new JsonObject();
        foreach (var g in Groups(source))
        {
            var next = g.DeepClone().AsObject();
            prior.TryGetValue((string)g["name"],out var old);
            // Preserve an unambiguous renamed group's identity on the target.
            if (old == null)
            {
                var candidates = prior.Values.Where(o=>!reserved.Contains((string)o["name"]) &&
                    Items(o).ToHashSet().SetEquals(Items(g)) && Items(g).Any()).Take(2).ToList();
                if (candidates.Count==1) old=candidates[0];
            }
            string to = (string)old?["id"] ?? Guid.NewGuid().ToString();
            map.Add((string)g["id"],to);
            next["id"] = to;
            next["hostSectionIds"] = new JsonObject();
            foreach (var k in Items(g).Where(k=>k.StartsWith(ThreadPrefix,StringComparison.Ordinal)))
                hosts[k[ThreadPrefix.Length..]] = "local";
            groups.Add(next);
        }
        result["sections"] = groups;
        result["threadHostIds"] = hosts;
        var order = new JsonArray();
        foreach (string k in source["sectionOrder"].AsArray().Select(v=>(string)v))
            order.Add(k.StartsWith("custom:",StringComparison.Ordinal) ? "custom:"+map[k[7..]] : k);
        result["sectionOrder"] = order;
        var collapsed = new JsonArray();
        foreach (var k in source["collapsedSectionIds"].AsArray())
            if (map.TryGetValue((string)k,out var translated)) collapsed.Add(translated);
        result["collapsedSectionIds"] = collapsed;
        return result;
    }

    public string Apply(string id)
    {
        if (!Current(id)) return "未确认目标账号，跳过分组";
        var snap = LoadCache();
        if (snap == null || !HasCodexStateDatabase(home)) return "暂无可用的本机分组快照";
        using var c = Open(Path.Combine(home,Database),true);
        using var tx = c.BeginTransaction();
        var p = Find(c,tx,id);
        if (p == null) return "未找到唯一的目标账号分组，未写入";
        if (p.Layout["sections"] is not JsonArray sections || sections.Count>0 && !Valid(p.Layout))
            return "目标分组格式不兼容，未写入";
        var next = Translate(snap.Layout,p.Layout);
        var updates = snap.Prefs.Where(e=>p.Prefs.GetValueOrDefault(e.Key)!=e.Value)
            .ToDictionary(e=>e.Key,e=>e.Value);
        if (!JsonNode.DeepEquals(next,p.Layout))
        {
            p.Document[id] = next;
            updates[SectionKey] = p.Document.ToJsonString();
        }
        if (updates.Count>0)
        {
            if (!Current(id) || !manager.Whitelist.Contains(snap.SourceAccountId)) return "白名单或账号已变化，未写入";
            Save(CachePath+".restore.json",JsonSerializer.Serialize(new {device,accountId=id,layout=p.Layout,prefs=p.Prefs}));
            foreach (var (key,value) in updates)
            {
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO settings(scope,key,value) VALUES ($s,$k,$v)
                    ON CONFLICT(scope,key) DO UPDATE SET value=excluded.value
                    """;
                cmd.Parameters.AddWithValue("$s",p.Scope);
                cmd.Parameters.AddWithValue("$k",key);
                cmd.Parameters.AddWithValue("$v",value);
                cmd.ExecuteNonQuery();
            }
            var check = Find(c,tx,id);
            if (!Current(id) || !manager.Whitelist.Contains(snap.SourceAccountId) ||
                !JsonNode.DeepEquals(check?.Layout,next) || snap.Prefs.Any(e=>check.Prefs.GetValueOrDefault(e.Key)!=e.Value))
                throw new InvalidDataException("分组回读核对失败，已回滚");
        }
        tx.Commit();
        return p.AccountView ? "本地已核对，Codex 可能优先显示账号分区" : $"本地已核对 {Groups(next).Count()} 组";
    }
}
