using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HyperCodex.Core;
using Xunit;

namespace HyperCodex.Core.Tests;

// 纯逻辑测试：不碰网络、不碰真实凭据，全部在临时目录里跑
public class CoreTests : IDisposable
{
    readonly string root;
    readonly string codexHome;

    public CoreTests()
    {
        root = Path.Combine(Path.GetTempPath(), "hc-test-" + Guid.NewGuid().ToString("N"));
        codexHome = Path.Combine(root, "codex-home");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(codexHome);
    }

    public void Dispose()
    {
        try { Directory.Delete(root, true); } catch { }
    }

    // ---------- 工具 ----------
    static string B64Url(byte[] b) =>
        Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    static string Jwt(string payloadJson) =>
        "eyJhbGciOiJIUzI1NiJ9." + B64Url(Encoding.UTF8.GetBytes(payloadJson)) + ".sig";

    static Dictionary<string, object> FakeAuth(string email, string accId, string plan, long exp)
    {
        var idPayload = "{\"email\":\"" + email + "\",\"https://api.openai.com/auth\":{\"chatgpt_plan_type\":\"" + plan + "\"}}";
        return new Dictionary<string, object>
        {
            ["tokens"] = new Dictionary<string, object>
            {
                ["access_token"] = Jwt("{\"exp\":" + exp + "}"),
                ["id_token"] = Jwt(idPayload),
                ["refresh_token"] = "rt-fake",
                ["account_id"] = accId
            }
        };
    }

    Manager NewManager(bool pointCodexHome = true)
    {
        if (pointCodexHome)
            File.WriteAllText(Path.Combine(root, "settings.json"), "{\"codex_home\":\"" + codexHome.Replace("\\", "\\\\") + "\"}");
        return new Manager(root);
    }

    // ---------- Json ----------
    [Fact]
    public void Json_ParseNestedTypes()
    {
        var d = Json.Map(Json.Parse("{\"a\":1,\"b\":[1,2],\"c\":{\"d\":\"x\"},\"e\":true,\"f\":null}"));
        Assert.NotNull(d);
        Assert.Equal(1L, Json.Long(d, "a"));
        var arr = d["b"] as object[];
        Assert.NotNull(arr);
        Assert.Equal(2, arr.Length);
        Assert.Equal("x", Json.Str(Json.Map(d["c"]), "d"));
        Assert.True(Json.Bool(d, "e"));
        Assert.Null(Json.Str(d, "f"));
        Assert.Null(Json.Str(d, "missing"));
        Assert.Equal(0L, Json.Long(d, "missing"));
    }

    [Fact]
    public void Json_CoercionAndRoundTrip()
    {
        var d = Json.Map(Json.Parse("{\"n\":\"42\",\"p\":\"1.5\"}"));
        Assert.Equal(42L, Json.Long(d, "n"));
        Assert.Equal(1.5m, Json.Dec(d, "p"));
        var back = Json.Map(Json.Parse(Json.Write(d)));
        Assert.Equal("42", Json.Str(back, "n"));
    }

    [Fact]
    public void Json_ParseGarbage_Null()
    {
        Assert.Null(Json.Parse(""));
        Assert.ThrowsAny<Exception>(() => Json.Parse("{bad"));
    }

    // ---------- JWT / 令牌 ----------
    [Fact]
    public void Claims_ValidAndInvalid()
    {
        var c = Manager.Claims(Jwt("{\"exp\":1234567890}"));
        Assert.Equal(1234567890L, Json.Long(c, "exp"));
        Assert.Null(Manager.Claims(null));
        Assert.Null(Manager.Claims(""));
        Assert.Null(Manager.Claims("not-a-jwt"));
    }

    [Fact]
    public void AuthHelpers_ReadIdentity()
    {
        var auth = FakeAuth("alice@example.com", "acc-123", "plus", 1234567890);
        Assert.Equal("alice@example.com", Manager.EmailOf(auth));
        Assert.Equal("acc-123", Manager.AccountIdOf(auth));
        Assert.Equal("plus", Manager.PlanOf(auth));
        Assert.Equal(1234567890L, new Manager(root).AccessExp(auth));
        Assert.Equal("rt-fake", Manager.Tokens(auth, "refresh_token"));
    }

    [Fact]
    public void SetTokens_Updates()
    {
        var auth = FakeAuth("a@b.c", "id", "plus", 1);
        Manager.SetTokens(auth, "access_token", "new-token");
        Assert.Equal("new-token", Manager.Tokens(auth, "access_token"));
    }

    // ---------- ResetText ----------
    [Theory]
    [InlineData(0, "-")]
    [InlineData(-5, "-")]
    [InlineData(90, "1分")]
    [InlineData(3661, "1小时1分")]
    [InlineData(90061, "1天1小时")]
    public void ResetText_Formats(long seconds, string expected)
        => Assert.Equal(expected, Manager.ResetText(seconds));

    [Theory]
    [InlineData(40.0, 100.0, 100.0)]
    [InlineData(40.0, 99.5, 100.0)]
    [InlineData(40.0, 99.49, 40.0)]
    [InlineData(40.0, 20.0, 40.0)]
    [InlineData(100.0, 20.0, 100.0)]
    [InlineData(-1.0, 100.0, -1.0)]
    [InlineData(40.0, -1.0, 40.0)]
    public void EffectiveP5Used_WeeklyExhaustedEmptiesFiveHour(double p5Used, double p7Used, double expected)
        => Assert.Equal(expected, Manager.EffectiveP5Used(p5Used, p7Used));

    // ---------- 文件读写 ----------
    [Fact]
    public void WriteAuth_ReadAuth_AtomicRoundTrip()
    {
        var mgr = NewManager();
        var path = Path.Combine(root, "auth.json");
        var auth = FakeAuth("a@b.c", "id", "plus", 1);
        mgr.WriteAuth(path, auth);
        Assert.False(File.Exists(path + ".tmp"));
        var back = mgr.ReadAuth(path);
        Assert.Equal("a@b.c", Manager.EmailOf(back));
        Assert.Null(mgr.ReadAuth(Path.Combine(root, "nope.json")));
    }

    [Fact]
    public void LoadIndex_SelfHealsStaleAuthPath()
    {
        var mgr = NewManager();
        Directory.CreateDirectory(mgr.AccDir);
        var localPath = Path.Combine(mgr.AccDir, "acc-x.json");
        mgr.WriteAuth(localPath, FakeAuth("x@y.z", "id-x", "plus", 1));
        var index = new List<object>
        {
            new Dictionary<string, object> { ["slot"] = "acc-x", ["email"] = "x@y.z", ["plan"] = "plus", ["account_id"] = "id-x", ["auth_path"] = @"Z:\old\acc-x.json" },
            new Dictionary<string, object> { ["slot"] = "acc-y", ["email"] = "y@y.z", ["plan"] = "plus", ["account_id"] = "id-y", ["auth_path"] = @"Z:\old\acc-y.json" }
        };
        mgr.WriteAuth(mgr.IndexPath, index);
        var loaded = mgr.LoadIndex();
        Assert.Equal(2, loaded.Count);
        Assert.Equal(localPath, loaded[0].AuthPath);          // 本地有槽文件 → 自愈
        Assert.Equal(@"Z:\old\acc-y.json", loaded[1].AuthPath); // 本地没有 → 保留原路径
    }

    [Fact]
    public void ResolveCodexHome_SettingsWins_ThenEnv()
    {
        var mgr = NewManager();
        Assert.Equal(codexHome, mgr.CodexHome);

        var root2 = Path.Combine(root, "bare");
        Directory.CreateDirectory(root2);
        var old = Environment.GetEnvironmentVariable("CODEX_HOME");
        try
        {
            Environment.SetEnvironmentVariable("CODEX_HOME", codexHome);
            Assert.Equal(codexHome, new Manager(root2).CodexHome);
        }
        finally { Environment.SetEnvironmentVariable("CODEX_HOME", old); }
    }

    // ---------- 收录 ----------
    [Fact]
    public void CollectCurrent_CreatesThenUpdatesSlot()
    {
        var mgr = NewManager();
        mgr.WriteAuth(mgr.LiveAuth, FakeAuth("alice@example.com", "acc-1", "plus", 9999999999));
        var msg1 = mgr.CollectCurrent();
        Assert.Contains("已收录", msg1);
        Assert.Contains("acc-alice", msg1);
        Assert.Single(mgr.LoadIndex());

        mgr.WriteAuth(mgr.LiveAuth, FakeAuth("alice@example.com", "acc-1", "plus", 9999999999));
        var msg2 = mgr.CollectCurrent();
        Assert.Contains("已更新", msg2);
        Assert.Single(mgr.LoadIndex());   // 同 account_id 不新建槽
    }

    [Fact]
    public void CollectCurrent_NoLogin_Throws()
    {
        var mgr = NewManager();
        Assert.Throws<Exception>(() => mgr.CollectCurrent());
    }

    [Fact]
    public void Switch_UnknownSlot_Throws()
    {
        var mgr = NewManager();
        Assert.Throws<Exception>(() => mgr.Switch("no-such-slot", null));
    }

    // ---------- 项目归属携带 ----------
    [Fact]
    public void CarryOverProjectState_MergesInactiveBuckets()
    {
        var mgr = NewManager();
        var state = new Dictionary<string, object>
        {
            ["local-projects"] = new Dictionary<string, object> { ["p1"] = new Dictionary<string, object> { ["name"] = "A" } },
            ["thread-project-assignments"] = new Dictionary<string, object>(),
            ["electron-account-renderer-state-v1"] = new Dictionary<string, object>
            {
                ["inactive"] = new Dictionary<string, object>
                {
                    ["h1"] = new Dictionary<string, object>
                    {
                        ["globals"] = new Dictionary<string, object>
                        {
                            ["local-projects"] = new Dictionary<string, object> { ["p2"] = new Dictionary<string, object> { ["name"] = "B" } },
                            ["thread-project-assignments"] = new Dictionary<string, object> { ["t1"] = "p2" },
                            ["project-order"] = new object[] { "p2" },
                            ["selected-project"] = "p2"
                        }
                    }
                }
            }
        };
        var statePath = Path.Combine(codexHome, ".codex-global-state.json");
        mgr.WriteAuth(statePath, state);

        string status = null;
        mgr.CarryOverProjectState(s => status = s);

        var after = Json.Map(Json.Parse(File.ReadAllText(statePath)));
        var projects = Json.Map(after["local-projects"]);
        Assert.True(projects.ContainsKey("p1"));
        Assert.True(projects.ContainsKey("p2"));
        Assert.Equal("p2", Json.Str(Json.Map(after["thread-project-assignments"]), "t1"));
        Assert.Equal("p2", Json.Str(after, "selected-project"));
        Assert.NotNull(status);
        Assert.True(File.Exists(Path.Combine(root, "global-state.prev.json")));  // 有备份
    }
}