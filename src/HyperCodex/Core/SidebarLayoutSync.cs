using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;

namespace HyperCodex.Core;

// 一次侧边栏布局快照：只包含「分类（sections）+ 顺序 + 视图偏好」，不含会话内容本身。
public class SidebarLayoutSnapshot
{
    public Dictionary<string, object> Layout;
    public Dictionary<string, string> Prefs = new(StringComparer.Ordinal);
    public string SourceAccountId;
    public string CapturedAt;

    public Dictionary<string, object> SectionsMap =>
        Layout != null && Layout.TryGetValue("sections", out var v) ? v as Dictionary<string, object> : null;

    public int SectionCount => SectionsMap?.Count ?? 0;
    public bool HasSections => SectionCount > 0;

    public string CanonicalKey => Canon(Layout) + "|" + string.Join("\n", Prefs.OrderBy(x => x.Key, StringComparer.Ordinal)
        .Select(x => x.Key + "=" + x.Value));

    static string Canon(object o)
    {
        if (o == null) return "null";
        if (o is Dictionary<string, object> d)
            return "{" + string.Join(",", d.OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => Json.Write(x.Key) + ":" + Canon(x.Value))) + "}";
        if (o is object[] arr)
            return "[" + string.Join(",", arr.Select(Canon)) + "]";
        return Json.Write(o);
    }
}

// 读取/写入 Codex 本地 SQLite（.codex-global-state.sqlite）里的侧边栏布局。
// 这里只做「按需单次」快照与移植，不驻留后台、不跨机器同步；每个设备各管各的 Codex 本地数据。
public class SidebarLayoutSync
{
    public const string SectionKey = "sidebar-custom-sections-v3";
    public static readonly string[] Preferences =
    {
        "sidebar-grouped-project-chats",
        "sidebar-list-project-chats",
        "sidebar-visible-recents-sections",
        "flat-project-sidebar-preferences-v1",
        "unified-sidebar-project-order-v1",
        "unified-sidebar-pinned-order-v1",
    };

    public readonly string CodexHome;
    public readonly string CachePath;
    public readonly string PendingPath;
    public string DbPath => Path.Combine(CodexHome, ".codex-global-state.sqlite");
    public bool HasDatabase => File.Exists(DbPath);

    public SidebarLayoutSync(string codexHome, string dataRoot)
    {
        CodexHome = codexHome;
        CachePath = Path.Combine(dataRoot, "sidebar-layout.cache.json");
        PendingPath = Path.Combine(dataRoot, "sidebar-pending-layout.json");
    }

    // ---------- 基础助手 ----------
    static Dictionary<string, object> Map(object o) => o as Dictionary<string, object>;
    static object[] Arr(object o) => o as object[];
    static object Clone(object o) => o == null ? null : Json.Parse(Json.Write(o));

    static string SectionIdentity(Dictionary<string, object> section)
    {
        if (section == null) return null;
        var host = section.TryGetValue("hostSectionIds", out var h) ? h as Dictionary<string, object> : null;
        var local = Json.Str(host, "local");
        if (!string.IsNullOrEmpty(local)) return local;
        return Json.Str(section, "name") ?? Json.Str(section, "id");
    }

    static bool HasNonEmptySections(Dictionary<string, object> layout)
    {
        if (layout == null) return false;
        if (!layout.TryGetValue("sections", out var sv) || sv is not object[] arr) return false;
        return arr.Length > 0;
    }

    static Dictionary<string, object> EmptyLayout()
    {
        return new Dictionary<string, object>
        {
            ["sections"] = new object[0],
            ["collapsedSectionIds"] = new object[0],
            ["sectionOrder"] = new object[0],
            ["appServerLegacySectionIds"] = new object[0],
            ["appServerMigratedHostIds"] = new object[] { "local" },
        };
    }

    // 把 Codex 文档中的某个 bucket 布局压成账号间可搬运的共享结构（身份用 hostSectionIds.local / name）。
    public static Dictionary<string, object> SharedLayout(Dictionary<string, object> layout)
    {
        var result = new Dictionary<string, object>
        {
            ["sections"] = new Dictionary<string, object>(),
            ["order"] = new object[0],
        };
        if (layout == null) return result;

        var sections = layout.TryGetValue("sections", out var sv) ? sv as object[] : null;
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        var sharedSections = new Dictionary<string, object>(StringComparer.Ordinal);

        if (sections != null)
        {
            foreach (var o in sections)
            {
                var s = Map(o);
                if (s == null) continue;
                var identity = SectionIdentity(s);
                if (string.IsNullOrEmpty(identity)) continue;
                var id = Json.Str(s, "id");
                if (!string.IsNullOrEmpty(id)) aliases["custom:" + id] = identity;

                var fields = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var key in new[] { "name", "hostSectionIds", "itemKeys", "appearance" })
                    fields[key] = s.TryGetValue(key, out var val) ? Clone(val) : null;
                sharedSections[identity] = fields;
            }
        }

        var order = new List<object>();
        var srcOrder = layout.TryGetValue("sectionOrder", out var ov) ? ov as object[] : null;
        if (srcOrder != null)
        {
            foreach (var o in srcOrder)
            {
                var key = Convert.ToString(o);
                order.Add(!string.IsNullOrEmpty(key) && aliases.TryGetValue(key, out var identity) ? identity : key);
            }
        }

        result["sections"] = sharedSections;
        result["order"] = order.ToArray();
        return result;
    }

    // 把共享布局移植进目标账号的 layout（保留目标已有的同身份 section id，删除不再存在的旧分类并记录删除标记）。
    public static Dictionary<string, object> Transplant(Dictionary<string, object> layout, SidebarLayoutSnapshot shared)
    {
        if (layout == null) layout = EmptyLayout();
        var sharedSections = shared?.SectionsMap ?? new Dictionary<string, object>(StringComparer.Ordinal);

        var existing = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
        var oldIds = new HashSet<string>(StringComparer.Ordinal);
        var existingArr = layout.TryGetValue("sections", out var ev) ? ev as object[] : null;
        if (existingArr != null)
        {
            foreach (var o in existingArr)
            {
                var s = Map(o);
                if (s == null) continue;
                var identity = SectionIdentity(s);
                if (string.IsNullOrEmpty(identity)) continue;
                existing[identity] = s;
                var id = Json.Str(s, "id");
                if (!string.IsNullOrEmpty(id)) oldIds.Add(id);
            }
        }

        var newSections = new List<object>();
        var newIds = new HashSet<string>(StringComparer.Ordinal);
        var byIdentity = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);

        foreach (var kv in sharedSections)
        {
            var source = Map(kv.Value);
            if (source == null) continue;
            var section = existing.TryGetValue(kv.Key, out var old)
                ? (Dictionary<string, object>)Clone(old)
                : new Dictionary<string, object>();
            var id = Json.Str(section, "id");
            if (string.IsNullOrEmpty(id))
            {
                id = Guid.NewGuid().ToString();
                section["id"] = id;
            }
            foreach (var f in source) section[f.Key] = Clone(f.Value);
            byIdentity[kv.Key] = section;
            newIds.Add(id);
            newSections.Add(section);
        }

        var removed = existing.Values.Where(s =>
        {
            var id = Json.Str(s, "id");
            return !string.IsNullOrEmpty(id) && !newIds.Contains(id);
        }).ToList();
        var retired = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in removed)
        {
            var host = s.TryGetValue("hostSectionIds", out var hv) ? hv as Dictionary<string, object> : null;
            var local = Json.Str(host, "local");
            if (!string.IsNullOrEmpty(local)) retired.Add(local);
        }
        if (retired.Count > 0)
        {
            var deleted = new HashSet<string>(StringComparer.Ordinal);
            if (layout.TryGetValue("appServerDeletedSectionIds", out var dv) && dv is object[] darr)
                foreach (var o in darr) if (o != null) deleted.Add(Convert.ToString(o));
            foreach (var r in retired) deleted.Add(r);
            layout["appServerDeletedSectionIds"] = deleted.OrderBy(x => x, StringComparer.Ordinal).Cast<object>().ToArray();
        }
        if (layout.ContainsKey("appServerDeletedSectionIds"))
        {
            var liveHosts = new HashSet<string>(sharedSections.Keys, StringComparer.Ordinal);
            var dv = layout["appServerDeletedSectionIds"] as object[];
            var kept = new List<object>();
            if (dv != null)
                foreach (var o in dv)
                {
                    var k = Convert.ToString(o);
                    if (!liveHosts.Contains(k)) kept.Add(k);
                }
            layout["appServerDeletedSectionIds"] = kept.ToArray();
        }

        var collapsed = layout.TryGetValue("collapsedSectionIds", out var cv) ? cv as object[] : null;
        var keptCollapsed = new List<object>();
        if (collapsed != null)
            foreach (var o in collapsed)
            {
                var key = Convert.ToString(o);
                if (!oldIds.Contains(key) || newIds.Contains(key)) keptCollapsed.Add(key);
            }
        layout["collapsedSectionIds"] = keptCollapsed.ToArray();
        layout["sections"] = newSections.ToArray();

        var sharedOrder = shared?.Layout != null && shared.Layout.TryGetValue("order", out var ov) ? ov as object[] : null;
        var newOrder = new List<object>();
        if (sharedOrder != null)
        {
            foreach (var o in sharedOrder)
            {
                var key = Convert.ToString(o);
                if (!string.IsNullOrEmpty(key) && byIdentity.TryGetValue(key, out var sec))
                    newOrder.Add("custom:" + Json.Str(sec, "id"));
                else
                    newOrder.Add(key);
            }
        }
        layout["sectionOrder"] = newOrder.ToArray();

        var hosts = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var s in newSections.Cast<Dictionary<string, object>>())
        {
            if (!s.TryGetValue("itemKeys", out var iv) || iv is not object[] items) continue;
            foreach (var io in items)
            {
                var key = Convert.ToString(io);
                const string prefix = "codex:thread:";
                if (string.IsNullOrEmpty(key) || !key.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var rest = key.Substring(prefix.Length);
                var idx = rest.LastIndexOf(':');
                if (idx <= 0 || idx >= rest.Length - 1) continue;
                hosts[rest.Substring(idx + 1)] = rest.Substring(0, idx);
            }
        }
        if (!layout.TryGetValue("threadHostIds", out var thv) || thv is not Dictionary<string, object> th)
        {
            th = new Dictionary<string, object>(StringComparer.Ordinal);
            layout["threadHostIds"] = th;
        }
        foreach (var h in hosts) th[h.Key] = h.Value;
        return layout;
    }

    // ---------- SQLite 访问 ----------
    SqliteConnection Open()
    {
        var conn = new SqliteConnection("Data Source=" + DbPath + ";Mode=ReadWrite");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA busy_timeout=5000;";
        cmd.ExecuteNonQuery();
        return conn;
    }

    class ProfileRef
    {
        public string Scope;
        public string Bucket;
        public Dictionary<string, object> Doc;
    }

    List<(string Scope, Dictionary<string, object> Doc)> ReadSectionDocs(SqliteConnection conn)
    {
        var list = new List<(string, Dictionary<string, object>)>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT scope,value FROM settings WHERE key=$k AND scope LIKE 'electron-owner-atoms:%' ORDER BY scope";
        cmd.Parameters.AddWithValue("$k", SectionKey);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            try
            {
                var scope = r.GetString(0);
                var doc = Map(Json.Parse(r.GetString(1)));
                if (doc != null) list.Add((scope, doc));
            }
            catch { }
        }
        return list;
    }

    
    ProfileRef ResolveProfile(SqliteConnection conn, string accountId)
    {
        if (string.IsNullOrEmpty(accountId)) return null;
        var docs = ReadSectionDocs(conn);

        // 1) 最直接：某 profile 的侧边栏文档里就有这个 account_id 的 bucket
        foreach (var (scope, doc) in docs)
        {
            if (doc.ContainsKey(accountId))
                return new ProfileRef { Scope = scope, Bucket = accountId, Doc = doc };
        }

        // 2) 退一步：账号自己的 profile scope 里其他设置行出现过 account_id（例如 MCP/工作区设置）
        var scopes = new List<string>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT scope,COUNT(*) AS c FROM settings " +
                              "WHERE scope LIKE 'electron-owner-atoms:%' AND scope <> 'electron-owner-atoms:signed-out' " +
                              "AND (key LIKE $pat OR value LIKE $pat) GROUP BY scope ORDER BY c DESC, scope ASC";
            cmd.Parameters.AddWithValue("$pat", "%" + accountId + "%");
            using var r = cmd.ExecuteReader();
            while (r.Read()) scopes.Add(r.GetString(0));
        }
        foreach (var scope in scopes)
        {
            var found = docs.FirstOrDefault(d => d.Scope == scope);
            if (found.Doc != null)
            {
                // 文档存在但没有对应 bucket：选已有非空 bucket 或唯一 bucket；否则留给 apply 时新建 bucket
                var bucket = found.Doc.ContainsKey(accountId) ? accountId : null;
                if (bucket == null)
                {
                    var candidates = found.Doc.Where(kv => kv.Value is Dictionary<string, object> m && HasNonEmptySections(m)).ToList();
                    if (candidates.Count == 1) bucket = candidates[0].Key;
                    else if (found.Doc.Count == 1) bucket = found.Doc.Keys.First();
                }
                return new ProfileRef { Scope = scope, Bucket = bucket, Doc = found.Doc };
            }
            // 有 profile scope 但还没有 sidebar-custom-sections-v3 行：允许 apply 时创建
            return new ProfileRef { Scope = scope, Bucket = accountId, Doc = null };
        }
        return null;
    }

    SidebarLayoutSnapshot ReadSnapshot(SqliteConnection conn, ProfileRef pr)
    {
        if (pr == null || pr.Doc == null || string.IsNullOrEmpty(pr.Bucket)) return null;
        if (!pr.Doc.TryGetValue(pr.Bucket, out var lv) || lv is not Dictionary<string, object> layout) return null;
        if (!layout.ContainsKey("sections") || !layout.ContainsKey("sectionOrder")) return null;

        var snap = new SidebarLayoutSnapshot { Layout = SharedLayout(layout) };
        snap.Prefs = ReadPrefs(conn, pr.Scope);
        return snap;
    }

    Dictionary<string, string> ReadPrefs(SqliteConnection conn, string scope)
    {
        var prefs = new Dictionary<string, string>(StringComparer.Ordinal);
        using var cmd = conn.CreateCommand();
        var names = string.Join(",", Preferences.Select((_, i) => "$p" + i));
        cmd.CommandText = $"SELECT key,value FROM settings WHERE scope=$s AND key IN ({names})";
        cmd.Parameters.AddWithValue("$s", scope);
        for (int i = 0; i < Preferences.Length; i++) cmd.Parameters.AddWithValue("$p" + i, Preferences[i]);
        using var r = cmd.ExecuteReader();
        while (r.Read()) prefs[r.GetString(0)] = r.GetString(1);
        return prefs;
    }

    public bool HasProfileForAccount(string accountId)
    {
        if (!HasDatabase || string.IsNullOrEmpty(accountId)) return false;
        try { using var conn = Open(); return ResolveProfile(conn, accountId) != null; }
        catch { return false; }
    }

    // 读取某个账号当前的布局快照；失败时依次回退到本机缓存、其他 profile 的可用布局。
    public SidebarLayoutSnapshot CaptureCurrent(string accountId)
    {
        if (HasDatabase)
        {
            try
            {
                using var conn = Open();
                var pr = ResolveProfile(conn, accountId);
                if (pr != null)
                {
                    var snap = ReadSnapshot(conn, pr);
                    if (snap != null && snap.HasSections)
                    {
                        snap.SourceAccountId = accountId;
                        snap.CapturedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
                        SaveCache(snap);
                        return snap;
                    }
                }
            }
            catch { }
        }
        return CaptureBestAvailable(accountId);
    }

    // 在没有明确当前账号时，尽量拿到本机最新可用布局：优先缓存，其次其他已配置账号的布局。
    public SidebarLayoutSnapshot CaptureBestAvailable(string excludeAccountId = null)
    {
        var cached = LoadCache();
        if (cached != null && cached.HasSections) return cached;
        if (!HasDatabase) return null;
        try
        {
            using var conn = Open();
            var docs = ReadSectionDocs(conn);
            SidebarLayoutSnapshot best = null;
            foreach (var (scope, doc) in docs)
            {
                if (!string.IsNullOrEmpty(excludeAccountId) && doc.ContainsKey(excludeAccountId) &&
                    doc.Keys.All(k => k == excludeAccountId)) continue;
                var pr = new ProfileRef { Scope = scope, Bucket = PickBucketKey(doc, null), Doc = doc };
                if (pr.Bucket == null) continue;
                var snap = ReadSnapshot(conn, pr);
                if (snap != null && snap.HasSections && (best == null || snap.SectionCount > best.SectionCount)) best = snap;
            }
            if (best != null) { best.CapturedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"); SaveCache(best); }
            return best;
        }
        catch { return null; }
    }

    static string PickBucketKey(Dictionary<string, object> doc, string preferAccountId)
    {
        if (doc == null) return null;
        if (!string.IsNullOrEmpty(preferAccountId) && doc.ContainsKey(preferAccountId)) return preferAccountId;
        var candidates = doc.Where(kv => kv.Value is Dictionary<string, object> m && HasNonEmptySections(m)).ToList();
        if (candidates.Count == 1) return candidates[0].Key;
        if (doc.Count == 1) return doc.Keys.First();
        return null;
    }

    // 把快照写入目标账号的 profile。createIfMissing=true 时允许新建 bucket / 新建 sidebar 文档行。
    public bool TryApply(string accountId, SidebarLayoutSnapshot shared, bool createIfMissing, out string error)
    {
        error = null;
        if (shared == null || !shared.HasSections) { error = "没有可用的侧边栏布局"; return false; }
        if (string.IsNullOrEmpty(accountId)) { error = "缺少目标账号标识"; return false; }
        if (!HasDatabase) { error = "未找到 Codex 状态数据库"; return false; }
        try
        {
            string scope;
            using (var conn = Open())
            using (var tx = conn.BeginTransaction())
            {
                var pr = ResolveProfile(conn, accountId);
                if (pr == null)
                {
                    tx.Rollback();
                    error = "未找到该账号的 Codex 本地配置";
                    return false;
                }
                scope = pr.Scope;
                Dictionary<string, object> doc = pr.Doc;
                if (doc == null)
                {
                    if (!createIfMissing)
                    {
                        tx.Rollback();
                        error = "该账号尚未生成侧边栏配置";
                        return false;
                    }
                    doc = new Dictionary<string, object>(StringComparer.Ordinal);
                }
                var bucket = pr.Bucket;
                if (string.IsNullOrEmpty(bucket) || !doc.ContainsKey(bucket))
                {
                    bucket = accountId;
                    if (!doc.ContainsKey(bucket))
                    {
                        if (!createIfMissing)
                        {
                            tx.Rollback();
                            error = "该账号尚未生成侧边栏配置";
                            return false;
                        }
                        doc[bucket] = EmptyLayout();
                    }
                }
                if (doc[bucket] is not Dictionary<string, object> layout)
                {
                    layout = EmptyLayout();
                    doc[bucket] = layout;
                }
                Transplant(layout, shared);

                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "INSERT INTO settings(scope,key,value) VALUES($s,$k,$v) " +
                                      "ON CONFLICT(scope,key) DO UPDATE SET value=excluded.value";
                    cmd.Parameters.AddWithValue("$s", scope);
                    cmd.Parameters.AddWithValue("$k", SectionKey);
                    cmd.Parameters.AddWithValue("$v", Json.Write(doc));
                    cmd.ExecuteNonQuery();
                }
                foreach (var key in Preferences)
                {
                    using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    if (shared.Prefs.TryGetValue(key, out var val))
                    {
                        cmd.CommandText = "INSERT INTO settings(scope,key,value) VALUES($s,$k,$v) " +
                                          "ON CONFLICT(scope,key) DO UPDATE SET value=excluded.value";
                        cmd.Parameters.AddWithValue("$s", scope);
                        cmd.Parameters.AddWithValue("$k", key);
                        cmd.Parameters.AddWithValue("$v", val);
                    }
                    else
                    {
                        cmd.CommandText = "DELETE FROM settings WHERE scope=$s AND key=$k";
                        cmd.Parameters.AddWithValue("$s", scope);
                        cmd.Parameters.AddWithValue("$k", key);
                    }
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }

            // 写回校验：重新从磁盘读出来必须与共享快照一致
            using (var conn2 = Open())
            {
                var pr2 = ResolveProfile(conn2, accountId);
                var rb = ReadSnapshot(conn2, pr2);
                if (rb == null || rb.CanonicalKey != shared.CanonicalKey)
                {
                    error = "侧边栏布局写回校验不一致";
                    return false;
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    // ---------- 缓存/待继承快照 ----------
    public void SaveCache(SidebarLayoutSnapshot snap) => SaveSnapshot(CachePath, snap);
    public SidebarLayoutSnapshot LoadCache() => LoadSnapshot(CachePath);
    public void SavePending(SidebarLayoutSnapshot snap) => SaveSnapshot(PendingPath, snap);
    public SidebarLayoutSnapshot LoadPending() => LoadSnapshot(PendingPath);
    public void ClearPending() { try { if (File.Exists(PendingPath)) File.Delete(PendingPath); } catch { } }

    static void SaveSnapshot(string path, SidebarLayoutSnapshot snap)
    {
        if (snap == null || !snap.HasSections) return;
        try
        {
            var obj = new Dictionary<string, object>
            {
                ["layout"] = snap.Layout,
                ["prefs"] = snap.Prefs,
                ["source_account_id"] = snap.SourceAccountId ?? "",
                ["captured_at"] = snap.CapturedAt ?? "",
            };
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, Json.Write(obj), new UTF8Encoding(false));
            File.Move(tmp, path, true);
        }
        catch { }
    }

    static SidebarLayoutSnapshot LoadSnapshot(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var root = Json.Map(Json.Parse(File.ReadAllText(path, Encoding.UTF8)));
            if (root == null) return null;
            var layout = Map(root.TryGetValue("layout", out var lv) ? lv : null);
            if (layout == null) return null;
            var snap = new SidebarLayoutSnapshot
            {
                Layout = layout,
                SourceAccountId = Json.Str(root, "source_account_id"),
                CapturedAt = Json.Str(root, "captured_at"),
            };
            if (root.TryGetValue("prefs", out var pv) && pv is Dictionary<string, object> pd)
                foreach (var kv in pd)
                    if (kv.Value != null) snap.Prefs[kv.Key] = Convert.ToString(kv.Value);
            return snap.HasSections ? snap : null;
        }
        catch { return null; }
    }
}