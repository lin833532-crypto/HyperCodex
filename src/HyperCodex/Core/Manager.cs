using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;

namespace HyperCodex.Core;

public class AuthSlot
{
    public string Slot;
    public string Email;
    public string Plan;
    public string AccountId;
    public string AuthPath;
    public Dictionary<string, object> Auth;
}

// 服务器已应答（4xx/5xx）：路径没问题，不切换连接；携带状态码与响应体供鉴权失效判定。
public class ApiHttpException : Exception
{
    public HttpStatusCode Status;
    public string Body;
    public ApiHttpException(HttpStatusCode status, string body)
        : base("HTTP " + (int)status + " " + status + (string.IsNullOrEmpty(body) ? "" : ": " + Trunc(body)))
    { Status = status; Body = body; }
    static string Trunc(string s) => s.Length > 300 ? s.Substring(0, 300) : s;
}

public class Manager
{
    public const string ClientId = "app_EMoamEEZ73f0CkXaXp7hrann";
    public const string UsageUrl = "https://chatgpt.com/backend-api/wham/usage";
    public const string AccountsUrl = "https://chatgpt.com/backend-api/accounts/check/v4-2023-04-27";
    public const string CardCreditsUrl = "https://chatgpt.com/backend-api/wham/rate-limit-reset-credits";
    public const string TokenUrl = "https://auth.openai.com/oauth/token";

    public string Root;
    public string AccDir => Path.Combine(Root, "accounts");
    public string IndexPath => Path.Combine(Root, "accounts.json");
    public string SettingsPath => Path.Combine(Root, "settings.json");
    public string CodexHome;
    public string LiveAuth => Path.Combine(CodexHome, "auth.json");
    public readonly IPlatform Platform;
    // 最近一次切换后的侧边栏布局处理结果（供界面/CLI 在收尾提示里展示）
    public string LastSwitchNote = "";

    public Manager(string root, IPlatform platform = null)
    {
        Root = root;
        Platform = platform ?? PlatformFactory.Create();
        CodexHome = ResolveCodexHome();
    }

    SidebarLayoutSync SidebarSync => new SidebarLayoutSync(CodexHome, Root);

    // 自动探测 Codex 数据目录：settings.json 手动指定 > 环境变量 CODEX_HOME > ~/.codex
    public string ResolveCodexHome()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var st = Json.Map(Json.Parse(File.ReadAllText(SettingsPath, Encoding.UTF8)));
                var manual = Json.Str(st, "codex_home");
                if (!string.IsNullOrEmpty(manual) && Directory.Exists(manual)) return manual;
            }
        }
        catch { }

        var env = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;

        var def = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        if (Directory.Exists(def)) return def;

        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "codex");
        if (Directory.Exists(local)) return local;

        return def;
    }

    public void SetCodexHome(string path)
    {
        var st = new Dictionary<string, object>();
        if (File.Exists(SettingsPath))
        {
            try { st = Json.Map(Json.Parse(File.ReadAllText(SettingsPath, Encoding.UTF8))) ?? st; } catch { }
        }
        st["codex_home"] = path;
        WriteAuth(SettingsPath, st);
        CodexHome = path;
    }

    // ---------- 基础读写 ----------
    public Dictionary<string, object> ReadAuth(string path)
    {
        if (!File.Exists(path)) return null;
        var text = File.ReadAllText(path, Encoding.UTF8);
        return Json.Map(Json.Parse(text));
    }

    public void WriteAuth(string path, object obj)
    {
        var text = Json.Write(obj);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        // 覆盖式原子替换：不再先删再移，避免中途崩溃把原文件弄丢
        File.Move(tmp, path, true);
    }

    public List<AuthSlot> LoadIndex()
    {
        var list = new List<AuthSlot>();
        if (!File.Exists(IndexPath)) return list;
        var raw = Json.Parse(File.ReadAllText(IndexPath, Encoding.UTF8));
        object[] arr = raw as object[];
        if (arr == null)
        {
            var single = Json.Map(raw);
            if (single == null) return list;
            arr = new object[] { single };
        }
        foreach (var o in arr)
        {
            var d = Json.Map(o);
            if (d == null) continue;
            var slot = new AuthSlot
            {
                Slot = Json.Str(d, "slot"),
                Email = Json.Str(d, "email"),
                Plan = Json.Str(d, "plan"),
                AccountId = Json.Str(d, "account_id"),
                AuthPath = Json.Str(d, "auth_path")
            };
            // 索引里的 auth_path 可能指向旧目录：原路径还在就用，否则按槽名到本程序 accounts\ 找（迁移自愈）
            var localPath = string.IsNullOrEmpty(slot.Slot) ? null : Path.Combine(AccDir, slot.Slot + ".json");
            if (!string.IsNullOrEmpty(localPath) && File.Exists(localPath)) slot.AuthPath = localPath;
            list.Add(slot);
        }
        return list;
    }

    public void SaveIndex(List<AuthSlot> list)
    {
        var arr = new List<object>();
        foreach (var a in list)
        {
            arr.Add(new Dictionary<string, object>
            {
                ["slot"] = a.Slot,
                ["email"] = a.Email,
                ["plan"] = a.Plan,
                ["account_id"] = a.AccountId,
                ["source"] = "manual",
                ["auth_path"] = a.AuthPath
            });
        }
        WriteAuth(IndexPath, arr);
    }

    // ---------- 令牌 ----------
    public static Dictionary<string, object> Claims(string jwt)
    {
        try
        {
            if (string.IsNullOrEmpty(jwt)) return null;
            var parts = jwt.Split('.');
            if (parts.Length < 2) return null;
            var p = parts[1].Replace('-', '+').Replace('_', '/');
            while (p.Length % 4 != 0) p += "=";
            var bytes = Convert.FromBase64String(p);
            return Json.Map(Json.Parse(Encoding.UTF8.GetString(bytes)));
        }
        catch { return null; }
    }

    public static string EmailOf(Dictionary<string, object> auth)
    {
        var c = Claims(Tokens(auth, "id_token"));
        return c == null ? null : Json.Str(c, "email");
    }

    public static string AccountIdOf(Dictionary<string, object> auth)
    {
        var t = Json.Map(TokensMap(auth));
        return t == null ? null : Json.Str(t, "account_id");
    }

    public static string PlanOf(Dictionary<string, object> auth)
    {
        var c = Claims(Tokens(auth, "id_token"));
        if (c == null) return "";
        if (c.TryGetValue("https://api.openai.com/auth", out var v))
        {
            var sub = Json.Map(v);
            if (sub != null && sub.ContainsKey("chatgpt_plan_type")) return Convert.ToString(sub["chatgpt_plan_type"]);
        }
        return "";
    }

    static object TokensMap(Dictionary<string, object> auth)
    {
        if (auth == null || !auth.ContainsKey("tokens")) return null;
        return auth["tokens"];
    }

    public static string Tokens(Dictionary<string, object> auth, string key)
    {
        var t = Json.Map(TokensMap(auth));
        return t == null ? null : Json.Str(t, key);
    }

    public static void SetTokens(Dictionary<string, object> auth, string key, string value)
    {
        var t = Json.Map(TokensMap(auth));
        if (t != null) t[key] = value;
    }

    public long AccessExp(Dictionary<string, object> auth)
    {
        var c = Claims(Tokens(auth, "access_token"));
        return c == null ? 0 : Json.Long(c, "exp");
    }

    // ---------- 通用连接协商（不特化任何机器）----------
    public class Conn { public string Label; public IWebProxy Proxy; }
    List<Conn> connCache; DateTime connCacheAt; Conn preferred;
    public string LastConnLabel = "";
    static readonly int[] ProbePorts = { 7897, 7890, 7891, 7893, 10809, 10808, 1080, 8080, 8118, 2080, 1087, 33210 };
    readonly Dictionary<Conn, HttpClient> clients = new();

    static bool PortOpen(int port)
    {
        try
        {
            using var c = new System.Net.Sockets.TcpClient();
            var ar = c.BeginConnect("127.0.0.1", port, null, null);
            bool ok = ar.AsyncWaitHandle.WaitOne(200);
            if (ok && c.Connected) { c.EndConnect(ar); return true; }
        }
        catch { }
        return false;
    }

    List<Conn> DiscoverConns()
    {
        if (connCache != null && (DateTime.UtcNow - connCacheAt).TotalSeconds < 60) return connCache;
        var list = new List<Conn>();
        var seen = new HashSet<string>();
        try
        {
            if (File.Exists(SettingsPath))
            {
                var st = Json.Map(Json.Parse(File.ReadAllText(SettingsPath, Encoding.UTF8)));
                if (st != null && st.ContainsKey("proxy"))
                {
                    var pu = Json.Str(st, "proxy");
                    if (!string.IsNullOrEmpty(pu)) { list.Add(new Conn { Label = "手动代理", Proxy = new WebProxy(pu, true) }); seen.Add(pu); }
                }
            }
        }
        catch { }
        try
        {
            var via = Platform.SystemProxyFor(UsageUrl);
            if (!string.IsNullOrEmpty(via) && !seen.Contains(via))
            { list.Add(new Conn { Label = "系统代理", Proxy = new WebProxy(via, true) }); seen.Add(via); }
        }
        catch { }
        string[] evs = { "HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY" };
        foreach (var name in evs)
        {
            var v = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrEmpty(v) && !seen.Contains(v))
            {
                if (!v.Contains("://")) v = "http://" + v;
                list.Add(new Conn { Label = "环境变量代理", Proxy = new WebProxy(v, true) }); seen.Add(v);
            }
        }
        foreach (var port in ProbePorts)
        {
            if (PortOpen(port))
            {
                var addr = "http://127.0.0.1:" + port;
                if (!seen.Contains(addr)) { list.Add(new Conn { Label = "本地代理 :" + port, Proxy = new WebProxy(addr, true) }); seen.Add(addr); }
            }
        }
        list.Add(new Conn { Label = "直连", Proxy = null });
        connCache = list; connCacheAt = DateTime.UtcNow;
        return list;
    }

    HttpClient ClientFor(Conn c)
    {
        if (clients.TryGetValue(c, out var hc)) return hc;
        var handler = new HttpClientHandler { UseProxy = c.Proxy != null, Proxy = c.Proxy, UseCookies = false, AllowAutoRedirect = false };
        hc = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        clients[c] = hc;
        return hc;
    }

    // 丢弃某路径缓存的 HttpClient（含其连接池）：被边缘封锁/握手失败的长连接不能继续复用。
    // Dispose 会取消该客户端上仍在飞的请求，顺带解救挂死的刷新线程。
    void Recycle(Conn c)
    {
        if (clients.TryGetValue(c, out var hc))
        {
            clients.Remove(c);
            try { hc.Dispose(); } catch { }
        }
    }

    // 边缘拦截页（Cloudflare 等）：4xx/5xx 且响应体是 HTML。与业务 JSON 错误（401 等）区分开。
    public static bool IsEdgeBlock(HttpStatusCode status, string body)
    {
        if ((int)status < 400) return false;
        var t = (body ?? "").TrimStart();
        return t.StartsWith("<", StringComparison.OrdinalIgnoreCase);
    }

    // 发送并自动 failover；build 按候选路径构造请求。服务器应答(4xx/5xx)不换路径，抛 ApiHttpException。
    // 例外：边缘拦截页(HTML body)先丢弃该路径连接池、同路径重建重试一次；传输层失败(SSL/超时)丢弃连接池后换路径。
    HttpResponseMessage SendWithFailover(Func<Conn, HttpRequestMessage> build, int timeoutMs)
    {
        var list = DiscoverConns();
        var ordered = new List<Conn>();
        if (preferred != null) ordered.Add(preferred);
        foreach (var c in list) if (c != preferred) ordered.Add(c);
        Exception last = null;
        foreach (var c in ordered)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using var req = build(c);
                    using var cts = new CancellationTokenSource(timeoutMs);
                    var resp = ClientFor(c).Send(req, cts.Token);
                    if (!resp.IsSuccessStatusCode)
                    {
                        var body = "";
                        try
                        {
                            using var bcts = new CancellationTokenSource(10000);
                            body = resp.Content.ReadAsStringAsync(bcts.Token).GetAwaiter().GetResult();
                        }
                        catch { }
                        var status = resp.StatusCode;
                        resp.Dispose();
                        if (attempt == 0 && IsEdgeBlock(status, body))
                        {
                            LogConnFail(c.Label, new Exception("HTTP " + (int)status + " 边缘拦截页，重建连接重试"));
                            Recycle(c);
                            continue;   // 同路径新连接重试一次，仍不换路径
                        }
                        preferred = c; LastConnLabel = c.Label;   // 路径本身是通的
                        throw new ApiHttpException(status, body);
                    }
                    preferred = c; LastConnLabel = c.Label;
                    return resp;
                }
                catch (ApiHttpException) { throw; }   // 服务器应答：不切换
                catch (Exception ex)
                {
                    last = ex;
                    LogConnFail(c.Label, ex);
                    Recycle(c);   // 传输层失败：丢弃可能被污染的连接池
                    break;        // 换下一条路径
                }
            }
        }
        connCacheAt = DateTime.MinValue;   // 全失败：下次重新探测
        throw last ?? new Exception("无可用连接路径");
    }

    void LogConnFail(string label, Exception ex)
    {
        try
        {
            File.AppendAllText(Path.Combine(Root, "refresh-log.txt"),
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " | " + label + " | " + ex.Message + Environment.NewLine,
                Encoding.UTF8);
        }
        catch { }
    }

    static void AuthHeaders(HttpRequestMessage req, Dictionary<string, object> auth)
    {
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Tokens(auth, "access_token"));
        req.Headers.TryAddWithoutValidation("chatgpt-account-id", Tokens(auth, "account_id"));
        req.Headers.TryAddWithoutValidation("originator", "codex_cli_rs");
        req.Headers.TryAddWithoutValidation("User-Agent", "codex_cli_rs/0.48.0");
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
    }

    // 响应体读取必须有界：HttpClient.Timeout 为 Infinite，裸 ReadAsStringAsync 遇"头到身停"会永久挂死刷新线程。
    static string ReadBody(HttpResponseMessage resp, int timeoutMs = 15000)
    {
        using (resp)
        using (var cts = new CancellationTokenSource(timeoutMs))
        {
            try { return resp.Content.ReadAsStringAsync(cts.Token).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { throw new TimeoutException("响应体读取超时(" + timeoutMs + "ms)"); }
        }
    }

    // 续期拿到新 token 后：若该账号就是 Codex 当前登录的账号，必须同步写回 auth.json，避免 token 链互顶。
    void SyncLiveIfSame(Dictionary<string, object> auth)
    {
        try
        {
            if (auth == null) return;
            var id = AccountIdOf(auth);
            if (string.IsNullOrEmpty(id)) return;
            var live = ReadAuth(LiveAuth);
            if (live == null) return;
            if (!string.Equals(id, AccountIdOf(live), StringComparison.OrdinalIgnoreCase)) return;
            if (File.Exists(LiveAuth)) File.Copy(LiveAuth, Path.Combine(Root, "auth.json.prev"), true);
            WriteAuth(LiveAuth, auth);
        }
        catch { }
    }

    public bool Refresh(AuthSlot slot)
    {
        var auth = slot.Auth ?? ReadAuth(slot.AuthPath);
        if (auth == null) return false;
        var rt = Tokens(auth, "refresh_token");
        if (string.IsNullOrEmpty(rt)) return false;
        try
        {
            var body = "grant_type=refresh_token&refresh_token=" + Uri.EscapeDataString(rt) +
                       "&client_id=" + Uri.EscapeDataString(ClientId) +
                       "&scope=" + Uri.EscapeDataString("openid profile email");
            var respText = ReadBody(SendWithFailover(c =>
            {
                var req = new HttpRequestMessage(HttpMethod.Post, TokenUrl);
                req.Content = new StringContent(body, Encoding.UTF8, "application/x-www-form-urlencoded");
                return req;
            }, 30000));
            var d = Json.Map(Json.Parse(respText));
            if (d == null || !d.ContainsKey("access_token"))
            {
                LastRefreshError = "续期响应异常（缺少 access_token）";
                LastRefreshException = null;
                LastRefreshAuthFail = false;
                return false;
            }
            SetTokens(auth, "access_token", Json.Str(d, "access_token"));
            if (d.ContainsKey("refresh_token") && d["refresh_token"] != null)
                SetTokens(auth, "refresh_token", Json.Str(d, "refresh_token"));
            if (d.ContainsKey("id_token") && d["id_token"] != null)
                SetTokens(auth, "id_token", Json.Str(d, "id_token"));
            auth["last_refresh"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
            WriteAuth(slot.AuthPath, auth);
            slot.Auth = auth;
            SyncLiveIfSame(auth);
            return true;
        }
        catch (Exception ex)
        {
            LastRefreshError = ex.Message;
            LastRefreshException = ex;
            LastRefreshAuthFail = IsAuthFail(ex);
            return false;
        }
    }

    // ---------- 订阅信息（会员到期 / 重置卡）----------
    public class SubInfo
    {
        public DateTime Expires = DateTime.MinValue;
        public bool WillRenew;
        public bool Active;
        public int Cards = -1;
        public int CardsUsable = -1;
        public DateTime CardNextExpiry = DateTime.MinValue;
        public DateTime Fetched = DateTime.MinValue;
    }
    readonly Dictionary<string, SubInfo> subCache = new();

    public SubInfo GetSubInfo(string slot) => subCache.TryGetValue(slot, out var si) ? si : null;

    // 订阅变化慢，10 分钟拉一次；失败保留旧值不清空。
    public void RefreshSub(AuthSlot slot, Dictionary<string, object> usage)
    {
        if (!subCache.TryGetValue(slot.Slot, out var si)) { si = new SubInfo(); subCache[slot.Slot] = si; }

        if (usage != null && usage.ContainsKey("rate_limit_reset_credits"))
        {
            var rc = Json.Map(usage["rate_limit_reset_credits"]);
            if (rc != null)
            {
                // 只在字段确实存在时覆盖，避免接口局部缺字段把已知数量冲成 0
                if (rc.ContainsKey("available_count")) si.Cards = (int)Json.Long(rc, "available_count");
                if (rc.ContainsKey("applicable_available_count")) si.CardsUsable = (int)Json.Long(rc, "applicable_available_count");
            }
        }

        if (si.Expires != DateTime.MinValue && (DateTime.UtcNow - si.Fetched).TotalMinutes < 10) return;
        try
        {
            var acc = Json.Map(Json.Parse(ReadBody(SendWithFailover(c =>
            {
                var req = new HttpRequestMessage(HttpMethod.Get, AccountsUrl);
                AuthHeaders(req, slot.Auth);
                return req;
            }, 20000))));

            var accounts = acc != null && acc.ContainsKey("accounts") ? Json.Map(acc["accounts"]) : null;
            if (accounts == null) return;
            var accId = Tokens(slot.Auth, "account_id");
            Dictionary<string, object> entry = null;
            if (!string.IsNullOrEmpty(accId) && accounts.ContainsKey(accId)) entry = Json.Map(accounts[accId]);
            // 兜底只在「只有一个账号」时启用，多账号时绝不猜，防止把别的账号的到期时间显示到本行
            if (entry == null && accounts.Count == 1)
            {
                foreach (var kv in accounts) { entry = Json.Map(kv.Value); break; }
            }
            var ent = entry != null && entry.ContainsKey("entitlement") ? Json.Map(entry["entitlement"]) : null;
            var las = entry != null && entry.ContainsKey("last_active_subscription") ? Json.Map(entry["last_active_subscription"]) : null;
            if (ent != null)
            {
                var exp = Json.Str(ent, "expires_at");
                if (!string.IsNullOrEmpty(exp) && DateTime.TryParse(exp, null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
                    si.Expires = dt.ToLocalTime();
                si.Active = Json.Bool(ent, "has_active_subscription");
                si.WillRenew = las != null ? Json.Bool(las, "will_renew") : Json.Bool(ent, "will_renew");
                si.Fetched = DateTime.UtcNow;
            }
        }
        catch (Exception ex) { LogConnFail("订阅 " + slot.Slot, ex); }

        // 重置卡明细：取最近一张可用卡的到期时间（与订阅同周期）
        try
        {
            var cd = Json.Map(Json.Parse(ReadBody(SendWithFailover(c =>
            {
                var req = new HttpRequestMessage(HttpMethod.Get, CardCreditsUrl);
                AuthHeaders(req, slot.Auth);
                return req;
            }, 20000))));
            var arr = cd != null && cd.ContainsKey("credits") ? cd["credits"] as object[] : null;
            DateTime next = DateTime.MinValue;
            if (arr != null)
            {
                foreach (var o in arr)
                {
                    var m = Json.Map(o);
                    if (m == null || Json.Str(m, "status") != "available") continue;
                    var es = Json.Str(m, "expires_at");
                    if (!string.IsNullOrEmpty(es) && DateTime.TryParse(es, null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
                    {
                        dt = dt.ToLocalTime();
                        if (next == DateTime.MinValue || dt < next) next = dt;
                    }
                }
            }
            si.CardNextExpiry = next;
        }
        catch (Exception ex) { LogConnFail("重置卡 " + slot.Slot, ex); }
    }

    public void EnsureFresh(AuthSlot slot)
    {
        var auth = slot.Auth ?? ReadAuth(slot.AuthPath);
        if (auth == null) return;
        slot.Auth = auth;
        var exp = AccessExp(auth);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (exp > 0 && exp - now < 300) Refresh(slot);
    }

    // ---------- 用量 ----------
    public Dictionary<string, object> GetUsage(Dictionary<string, object> auth)
    {
        return Json.Map(Json.Parse(ReadBody(SendWithFailover(c =>
        {
            var req = new HttpRequestMessage(HttpMethod.Get, UsageUrl);
            AuthHeaders(req, auth);
            return req;
        }, 25000))));
    }

    public static string ResetText(long seconds)
    {
        if (seconds <= 0) return "-";
        var span = TimeSpan.FromSeconds(seconds);
        if (span.TotalDays >= 1) return $"{span.Days}天{span.Hours}小时";
        if (span.TotalHours >= 1) return $"{span.Hours}小时{span.Minutes}分";
        return $"{span.Minutes}分";
    }

    public class UsageRow
    {
        public string Slot;
        public string Email;
        public string Plan;
        public string P5 = "…";
        public string P7 = "…";
        public string R5 = "-";
        public string R7 = "-";
        public bool Active;
        public string Err;
        public bool Stale;
        public bool NeedLogin;
        public SubInfo Sub;
    }
    readonly Dictionary<string, UsageRow> lastGood = new();
    public string LastRefreshError;
    public Exception LastRefreshException;
    public bool LastRefreshAuthFail;

    // 鉴权失效（而非网络抖动）：401，或响应体/消息含已知的令牌错误码。
    // refresh_token_invalidated / token_revoked：会话被服务端结束（Codex 内"退出登录"会触发）；reused：令牌链冲突。
    static bool HasAuthMarker(string s)
    {
        return s != null &&
            (s.IndexOf("refresh_token_reused", StringComparison.OrdinalIgnoreCase) >= 0 ||
             s.IndexOf("refresh_token_invalidated", StringComparison.OrdinalIgnoreCase) >= 0 ||
             s.IndexOf("token_revoked", StringComparison.OrdinalIgnoreCase) >= 0 ||
             s.IndexOf("invalid_grant", StringComparison.OrdinalIgnoreCase) >= 0 ||
             s.IndexOf("token_expired", StringComparison.OrdinalIgnoreCase) >= 0);
    }

    public static bool IsAuthFail(Exception ex)
    {
        if (ex is ApiHttpException a)
            return a.Status == HttpStatusCode.Unauthorized || HasAuthMarker(a.Body);
        return HasAuthMarker(ex.Message);
    }

    static bool HasText(string s, string sub) => s != null && s.IndexOf(sub, StringComparison.OrdinalIgnoreCase) >= 0;

    // 把鉴权失败的技术响应归类成给用户看的一句原因（与网络异常文案区分开）。
    public static string AuthFailReason(string message)
    {
        var s = message ?? "";
        if (HasText(s, "refresh_token_invalidated") || HasText(s, "token_revoked") ||
            HasText(s, "session has ended") || HasText(s, "invalidated oauth token"))
            return "会话已被结束，需重新登录";
        if (HasText(s, "refresh_token_reused"))
            return "刷新令牌冲突，需重新登录";
        if (HasText(s, "token_expired") || HasText(s, "invalid_grant"))
            return "登录态已过期，需重新登录";
        return "登录态已失效，需重新登录";
    }

    static void FillUsage(UsageRow row, Dictionary<string, object> u)
    {
        if (u == null || !u.ContainsKey("rate_limit")) return;
        var rl = Json.Map(u["rate_limit"]);
        if (rl != null && rl.ContainsKey("primary_window"))
        {
            var w = Json.Map(rl["primary_window"]);
            row.P5 = Json.Dec(w, "used_percent").ToString("0.##") + "%";
            row.R5 = ResetText(Json.Long(w, "reset_after_seconds"));
        }
        if (rl != null && rl.ContainsKey("secondary_window"))
        {
            var w2 = Json.Map(rl["secondary_window"]);
            row.P7 = Json.Dec(w2, "used_percent").ToString("0.##") + "%";
            row.R7 = ResetText(Json.Long(w2, "reset_after_seconds"));
        }
    }

    // 自愈：登录态被别处顶掉时，若 Codex 当前登录的正好是这个账号，直接采用其新登录态（绝不串号）
    bool TryAdoptLiveAuth(AuthSlot slot)
    {
        try
        {
            var live = ReadAuth(LiveAuth);
            if (live == null) return false;
            var liveId = AccountIdOf(live);
            if (string.IsNullOrEmpty(liveId)) return false;
            if (!string.Equals(liveId, slot.AccountId, StringComparison.OrdinalIgnoreCase)) return false;
            if (string.IsNullOrEmpty(Tokens(live, "refresh_token"))) return false;
            WriteAuth(slot.AuthPath, live);
            slot.Auth = live;
            return true;
        }
        catch { return false; }
    }

    static void CopyGood(UsageRow row, UsageRow prev)
    {
        row.P5 = prev.P5; row.P7 = prev.P7; row.R5 = prev.R5; row.R7 = prev.R7;
        row.Stale = true;
    }

    public List<UsageRow> RefreshUsage()
    {
        var liveId = AccountIdOf(ReadAuth(LiveAuth));
        var rows = new List<UsageRow>();
        foreach (var slot in LoadIndex())
        {
            var auth = ReadAuth(slot.AuthPath);
            if (auth == null) continue;
            var row = new UsageRow
            {
                Slot = slot.Slot,
                Email = EmailOf(auth),
                Plan = PlanOf(auth),
                Active = AccountIdOf(auth) == liveId
            };
            bool needLogin = false;
            string authErrMsg = null;
            // 每个槽独立重置失败上下文：上一槽的报错不能串到本槽的提示里（v0.5.3 修复）
            LastRefreshError = null;
            LastRefreshException = null;
            LastRefreshAuthFail = false;

            void MarkAuthFail(Exception ex)
            {
                needLogin = true;
                authErrMsg = LastRefreshAuthFail && !string.IsNullOrEmpty(LastRefreshError) ? LastRefreshError : ex.Message;
            }
            void MarkNetworkFail(Exception ex)
            {
                if (lastGood.TryGetValue(row.Slot, out var prev)) CopyGood(row, prev);
                else { row.P5 = "—"; row.P7 = "—"; row.Stale = true; row.Err = ex.Message; }
            }

            try
            {
                slot.Auth = auth;
                EnsureFresh(slot);
                if (LastRefreshAuthFail) MarkAuthFail(LastRefreshException ?? new Exception(LastRefreshError));

                Dictionary<string, object> u = null;
                if (!needLogin)
                {
                    try { u = GetUsage(slot.Auth ?? auth); }
                    catch (Exception exu)
                    {
                        if (!IsAuthFail(exu)) throw;
                        // 用量接口 401：先续期再重试。续期若因网络失败而不是鉴权失败，按「网络异常」处理，不能误报成需重新登录
                        LastRefreshAuthFail = false; LastRefreshError = null; LastRefreshException = null;
                        if (!Refresh(slot))
                        {
                            if (LastRefreshAuthFail) MarkAuthFail(exu);
                            else throw LastRefreshException ?? exu;
                        }
                        else
                        {
                            LastRefreshAuthFail = false;
                            u = GetUsage(slot.Auth ?? auth);
                        }
                    }
                }

                if (!needLogin)
                {
                    FillUsage(row, u);
                    if (row.P5 != "…")
                    {
                        lastGood[row.Slot] = row;
                        RefreshSub(slot, u);
                    }
                    else
                    {
                        row.Err = "用量接口未返回额度数据";
                    }
                }
            }
            catch (Exception ex)
            {
                if (IsAuthFail(ex) || LastRefreshAuthFail) MarkAuthFail(ex);
                else MarkNetworkFail(ex);
                LogConnFail("账号 " + row.Slot, ex);
            }

            // 自愈：登录态被别处顶掉时，若 Codex 当前登录的正好是这个账号，直接采用其新登录态（绝不串号）
            if (needLogin && TryAdoptLiveAuth(slot))
            {
                needLogin = false;
                LastRefreshAuthFail = false; LastRefreshError = null; LastRefreshException = null;
                try
                {
                    EnsureFresh(slot);
                    if (LastRefreshAuthFail) MarkAuthFail(LastRefreshException ?? new Exception(LastRefreshError));
                    if (!needLogin)
                    {
                        var u2 = GetUsage(slot.Auth);
                        row.P5 = "…"; row.P7 = "…"; row.R5 = "-"; row.R7 = "-"; row.Err = null; row.NeedLogin = false;
                        FillUsage(row, u2);
                        if (row.P5 != "…") { lastGood[row.Slot] = row; RefreshSub(slot, u2); }
                        else row.Err = "用量接口未返回额度数据";
                    }
                }
                catch (Exception ex2)
                {
                    if (IsAuthFail(ex2) || LastRefreshAuthFail) MarkAuthFail(ex2);
                    else MarkNetworkFail(ex2);
                    LogConnFail("账号 " + row.Slot + "(自愈重试)", ex2);
                }
            }
            if (needLogin)
            {
                row.P5 = "—"; row.P7 = "—"; row.R5 = "-"; row.R7 = "-";
                row.Stale = false;
                row.NeedLogin = true;
                row.Err = AuthFailReason(authErrMsg);
                lastGood.Remove(row.Slot);
            }
            rows.Add(row);
            row.Sub = GetSubInfo(row.Slot);
        }
        return rows;
    }

    // ---------- 动作 ----------
    public void StopCodex() => Platform.StopCodex();
    public void StartCodex() => Platform.StartCodex();

    // ---------- 项目/会话归属跨账号携带 ----------
    static Dictionary<string, object> MapOf(Dictionary<string, object> d, string key)
        => d != null && d.TryGetValue(key, out var v) ? v as Dictionary<string, object> : null;

    static List<object> ListOf(Dictionary<string, object> d, string key)
    {
        if (d == null || !d.TryGetValue(key, out var v)) return null;
        return v is object[] arr ? new List<object>(arr) : null;
    }

    static void MergeInto(Dictionary<string, object> target, Dictionary<string, object> source)
    {
        if (target == null || source == null) return;
        foreach (var kv in source)
            if (!target.ContainsKey(kv.Key)) target[kv.Key] = kv.Value;
    }

    public void CarryOverProjectState(Action<string> status)
    {
        var statePath = Path.Combine(CodexHome, ".codex-global-state.json");
        if (!File.Exists(statePath)) return;

        Dictionary<string, object> root;
        try { root = Json.Map(Json.Parse(File.ReadAllText(statePath, Encoding.UTF8))); }
        catch { return; }
        if (root == null) return;

        var projects = MapOf(root, "local-projects") ?? new Dictionary<string, object>();
        var assigns = MapOf(root, "thread-project-assignments") ?? new Dictionary<string, object>();
        var orderList = ListOf(root, "project-order") ?? new List<object>();
        var selected = root.ContainsKey("selected-project") ? root["selected-project"] : null;

        int buckets = 0;
        var ars = MapOf(root, "electron-account-renderer-state-v1");
        var inactive = MapOf(ars, "inactive");
        if (inactive != null)
        {
            foreach (var entry in inactive)
            {
                if (entry.Value is not Dictionary<string, object> bucket) continue;
                var globals = MapOf(bucket, "globals");
                if (globals == null) continue;
                buckets++;
                MergeInto(projects, MapOf(globals, "local-projects"));
                MergeInto(assigns, MapOf(globals, "thread-project-assignments"));
                var srcOrder = ListOf(globals, "project-order");
                if (srcOrder != null)
                    foreach (var o in srcOrder)
                        if (!orderList.Contains(o)) orderList.Add(o);
                if (selected == null && globals.ContainsKey("selected-project")) selected = globals["selected-project"];
            }
        }

        if (buckets == 0 && projects.Count == 0) return;

        root["local-projects"] = projects;
        root["thread-project-assignments"] = assigns;
        if (orderList.Count > 0) root["project-order"] = orderList.ToArray();
        if (selected != null) root["selected-project"] = selected;

        try
        {
            File.Copy(statePath, Path.Combine(Root, "global-state.prev.json"), true);
            var text = Json.Write(root);
            var tmp = statePath + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(statePath)) File.Delete(statePath);
            File.Move(tmp, statePath);
            status?.Invoke($"已携带 {projects.Count} 个项目、{assigns.Count} 条会话归属");
        }
        catch { }
    }

    // 等目标账号的 Codex profile 出现在本地 SQLite（账号首次在本机加载时由 Codex 创建）
    static bool WaitForProfile(SidebarLayoutSync sidebar, string accountId, int timeoutMs)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (true)
        {
            if (sidebar.HasProfileForAccount(accountId)) return true;
            if (DateTime.UtcNow >= deadline) return false;
            Thread.Sleep(400);
        }
    }

    // 目标 profile 在启动前还不存在时：等 Codex 首次加载账号后写入布局，再自动重启一次让侧边栏真正按布局显示
    bool ApplyLayoutAfterTargetLoads(SidebarLayoutSync sidebar, string accountId, SidebarLayoutSnapshot layout, Action<string> status)
    {
        if (layout == null || !layout.HasSections || string.IsNullOrEmpty(accountId) || !sidebar.HasDatabase) return false;
        if (!sidebar.HasProfileForAccount(accountId))
        {
            status?.Invoke("正在等待 Codex 首次加载目标账号…");
            if (!WaitForProfile(sidebar, accountId, 20000))
            {
                status?.Invoke("未检测到目标账号的 Codex 配置，侧边栏布局将在下次切换时继承");
                return false;
            }
        }
        status?.Invoke("正在重新加载 Codex 以应用侧边栏布局…");
        StopCodex();
        var ok = sidebar.TryApply(accountId, layout, true, out var err);
        StartCodex();
        if (ok)
        {
            status?.Invoke($"已继承侧边栏布局（{layout.SectionCount} 个分类）并重新加载 Codex");
            return true;
        }
        status?.Invoke("侧边栏布局未能应用：" + err);
        return false;
    }

    public string Switch(string slotName, Action<string> status)
    {
        LastSwitchNote = "";
        var index = LoadIndex();
        var target = index.FirstOrDefault(x => x.Slot == slotName)
            ?? throw new Exception("找不到账号 " + slotName);

        // 先校验目标槽的登录态文件再动 Codex：文件缺失/损坏时直接报错，绝不把空内容写进 auth.json
        var targetAuth = ReadAuth(target.AuthPath);
        if (targetAuth == null || string.IsNullOrEmpty(Tokens(targetAuth, "refresh_token")))
            throw new Exception("账号 " + (target.Email ?? slotName) + " 的登录态文件不存在或已损坏，请先在 Codex 里重新登录它，再点「收录当前登录的账号」更新");

        status?.Invoke("正在关闭 Codex…");
        StopCodex();

        var cur = ReadAuth(LiveAuth);
        var curId = AccountIdOf(cur);

        // 关闭 Codex 等它把设置落盘后，立刻读取当前账号最新的侧边栏布局（每次切换都以此刻实际布局为准）
        SidebarLayoutSnapshot layout = null;
        var sidebar = SidebarSync;
        try { layout = sidebar.CaptureCurrent(curId); } catch { }

        if (!string.IsNullOrEmpty(curId))
        {
            var owner = index.FirstOrDefault(x => x.AccountId == curId);
            if (owner != null)
            {
                // 一律回写：session 里刷新过的新 token 必须先落槽，否则下一步会把新 refresh_token 顶掉
                WriteAuth(owner.AuthPath, cur);
                status?.Invoke("已回写 " + EmailOf(cur) + " 的登录态");
            }
        }

        target.Auth = targetAuth;
        try { EnsureFresh(target); }
        catch (Exception ex) { status?.Invoke("token 续期失败，将使用现有登录态：" + ex.Message); }
        var email = EmailOf(target.Auth);

        if (File.Exists(LiveAuth)) File.Copy(LiveAuth, Path.Combine(Root, "auth.json.prev"), true);

        WriteAuth(LiveAuth, target.Auth);
        CarryOverProjectState(status);

        var targetId = AccountIdOf(target.Auth);
        bool layoutPending = false;
        if (layout != null && layout.HasSections && !string.IsNullOrEmpty(targetId) && sidebar.HasDatabase)
        {
            if (!sidebar.HasProfileForAccount(targetId))
            {
                layoutPending = true;
                status?.Invoke("目标账号将首次在本机加载，启动 Codex 后会自动继承侧边栏布局");
            }
            else if (sidebar.TryApply(targetId, layout, true, out var lerr))
            {
                LastSwitchNote = "侧边栏布局已继承";
                status?.Invoke($"已继承侧边栏布局（{layout.SectionCount} 个分类）");
            }
            else
            {
                status?.Invoke("侧边栏布局未能应用：" + lerr);
            }
        }

        status?.Invoke("已写入 " + email + "，正在启动 Codex…");
        StartCodex();

        if (layoutPending)
        {
            if (ApplyLayoutAfterTargetLoads(sidebar, targetId, layout, status))
                LastSwitchNote = "侧边栏布局已继承并已自动重新加载 Codex";
        }
        return email;
    }

    public string CollectCurrent() => CollectCurrent(null);

    public string CollectCurrent(Action<string> status)
    {
        var live = ReadAuth(LiveAuth);
        var email = EmailOf(live);
        if (string.IsNullOrEmpty(email)) throw new Exception("读不到当前 Codex 登录态：请先在 Codex 里用要收录的账号登录");
        var accId = AccountIdOf(live);
        if (!Directory.Exists(AccDir)) Directory.CreateDirectory(AccDir);

        var index = LoadIndex();
        // account_id 为空时不能按空值匹配（会把两个都没有 account_id 的账号错并成一个槽），退而按邮箱匹配
        var existing = !string.IsNullOrEmpty(accId) ? index.FirstOrDefault(x => x.AccountId == accId) : null;
        if (existing == null && string.IsNullOrEmpty(accId) && !string.IsNullOrEmpty(email))
            existing = index.FirstOrDefault(x => string.Equals(x.Email, email, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            bool dirty = false;
            var localPath = string.IsNullOrEmpty(existing.Slot) ? existing.AuthPath : Path.Combine(AccDir, existing.Slot + ".json");
            if (existing.AuthPath != localPath) { existing.AuthPath = localPath; dirty = true; }
            if (!string.IsNullOrEmpty(accId) && existing.AccountId != accId) { existing.AccountId = accId; dirty = true; }
            if (!string.IsNullOrEmpty(email) && existing.Email != email) { existing.Email = email; dirty = true; }
            var plan = PlanOf(live);
            if (!string.IsNullOrEmpty(plan) && existing.Plan != plan) { existing.Plan = plan; dirty = true; }
            if (string.IsNullOrEmpty(existing.AuthPath)) throw new Exception("槽 " + existing.Slot + " 缺少 auth_path，无法写入登录态");
            WriteAuth(existing.AuthPath, live);
            if (dirty) SaveIndex(index);
            return "已更新 " + email + " 的登录态（槽 " + existing.Slot + "）";
        }

        var prefix = email.Split('@')[0];
        var sb = new StringBuilder();
        foreach (var ch in prefix)
            sb.Append(char.IsLetterOrDigit(ch) || ch == '.' || ch == '_' || ch == '-' ? ch : '_');
        var baseSlot = "acc-" + sb;
        var slot = baseSlot;
        var n = 2;
        while (index.Any(x => x.Slot == slot)) { slot = baseSlot + "-" + n; n++; }

        var path = Path.Combine(AccDir, slot + ".json");
        WriteAuth(path, live);
        index.Add(new AuthSlot { Slot = slot, Email = email, Plan = PlanOf(live), AccountId = accId, AuthPath = path });
        SaveIndex(index);

        var msg = "已收录 " + email + "（槽 " + slot + "）";
        // 新账号：继承添加前记录的当前电脑侧边栏布局，并自动重启 Codex 让首次展示就正确
        if (!string.IsNullOrEmpty(accId))
        {
            try
            {
                var sidebar = SidebarSync;
                if (sidebar.HasDatabase)
                {
                    var layout = sidebar.LoadPending() ?? sidebar.CaptureBestAvailable(accId);
                    if (layout != null && layout.HasSections &&
                        ApplyLayoutAfterTargetLoads(sidebar, accId, layout, status))
                    {
                        sidebar.ClearPending();
                        msg += "；已继承侧边栏布局（" + layout.SectionCount + " 个分类）并自动重新加载 Codex";
                    }
                }
            }
            catch (Exception ex) { status?.Invoke("侧边栏布局继承跳过：" + ex.Message); }
        }
        return msg;
    }

    // 添加账号第一步：存好当前登录态、清空、让 Codex 进入登录界面
    public void StartLoginMode(Action<string> status)
    {
        status?.Invoke("正在关闭 Codex…");
        StopCodex();

        var cur = ReadAuth(LiveAuth);
        var curId = AccountIdOf(cur);

        // 清空登录态之前，先记下当前电脑最新的侧边栏布局；等新账号登录并收录时移植过去
        var sidebar = SidebarSync;
        bool layoutSaved = false;
        try
        {
            var layout = sidebar.CaptureCurrent(curId);
            if (layout != null && layout.HasSections && sidebar.HasDatabase)
            {
                sidebar.SavePending(layout);
                layoutSaved = true;
                status?.Invoke($"已记录当前侧边栏布局（{layout.SectionCount} 个分类）");
            }
        }
        catch { }

        if (!string.IsNullOrEmpty(curId))
        {
            var owner = LoadIndex().FirstOrDefault(x => x.AccountId == curId);
            if (owner != null)
            {
                WriteAuth(owner.AuthPath, cur);
                status?.Invoke("已回写 " + EmailOf(cur) + " 的登录态");
            }
        }

        if (File.Exists(LiveAuth))
        {
            var bak = Path.Combine(Root, "auth-before-add-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
            File.Copy(LiveAuth, bak, true);
            File.Delete(LiveAuth);
            PruneOldBackups(5);
        }

        StartCodex();
        status?.Invoke(layoutSaved
            ? "登录态已清空，Codex 正在启动，请用要添加的账号登录（请勿在 Codex 里点「退出登录」；新账号收录后会自动继承当前侧边栏布局）"
            : "登录态已清空，Codex 正在启动，请用要添加的账号登录（请勿在 Codex 里点「退出登录」）");
    }

    // 添加账号时的登录态备份只保留最近几份，避免目录里越积越多
    void PruneOldBackups(int keep)
    {
        try
        {
            var files = Directory.GetFiles(Root, "auth-before-add-*.json");
            if (files.Length <= keep) return;
            Array.Sort(files, (a, b) => File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));
            for (int i = keep; i < files.Length; i++) { try { File.Delete(files[i]); } catch { } }
        }
        catch { }
    }
}