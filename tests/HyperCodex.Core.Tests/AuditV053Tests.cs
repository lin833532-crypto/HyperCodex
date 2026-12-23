using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HyperCodex.Core;
using Xunit;

namespace HyperCodex.Core.Tests;

// v0.5.3 审查修复的回归测试：切号前校验、收录匹配、首次启动单实例锁、失效文案。
public class AuditV053Tests : IDisposable
{
    readonly string root;
    readonly string codexHome;

    public AuditV053Tests()
    {
        root = Path.Combine(Path.GetTempPath(), "hc-audit-" + Guid.NewGuid().ToString("N"));
        codexHome = Path.Combine(root, "codex-home");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(codexHome);
    }

    public void Dispose()
    {
        try { Directory.Delete(root, true); } catch { }
    }

    static string B64Url(byte[] b) =>
        Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    static string Jwt(string payloadJson) =>
        "eyJhbGciOiJIUzI1NiJ9." + B64Url(Encoding.UTF8.GetBytes(payloadJson)) + ".sig";

    static Dictionary<string, object> FakeAuth(string email, string accId, string plan, long exp = 9999999999)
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

    Manager NewManager()
    {
        File.WriteAllText(Path.Combine(root, "settings.json"), "{\"codex_home\":\"" + codexHome.Replace("\\", "\\\\") + "\"}");
        return new Manager(root);
    }

    // ---------- 切换前校验 ----------
    [Fact]
    public void Switch_MissingSlotAuth_ThrowsWithoutTouchingLiveAuth()
    {
        var mgr = NewManager();
        Directory.CreateDirectory(mgr.AccDir);
        var index = new List<object>
        {
            new Dictionary<string, object>
            {
                ["slot"] = "acc-ghost", ["email"] = "ghost@example.com", ["plan"] = "plus",
                ["account_id"] = "id-ghost", ["auth_path"] = Path.Combine(mgr.AccDir, "acc-ghost.json")
            }
        };
        mgr.WriteAuth(mgr.IndexPath, index);
        var live = FakeAuth("live@example.com", "id-live", "plus");
        mgr.WriteAuth(mgr.LiveAuth, live);

        var ex = Assert.Throws<Exception>(() => mgr.Switch("acc-ghost", null));
        Assert.Contains("登录态文件不存在或已损坏", ex.Message);
        // 失败时绝不能动 Codex 的 auth.json，也不能留下 prev 备份
        Assert.Equal("live@example.com", Manager.EmailOf(mgr.ReadAuth(mgr.LiveAuth)));
        Assert.False(File.Exists(Path.Combine(root, "auth.json.prev")));
    }

    // ---------- 收录 ----------
    [Fact]
    public void CollectCurrent_EmptyAccountId_DoesNotMergeDifferentAccounts()
    {
        var mgr = NewManager();
        mgr.WriteAuth(mgr.LiveAuth, FakeAuth("one@example.com", "", "plus"));
        Assert.Contains("已收录", mgr.CollectCurrent());
        mgr.WriteAuth(mgr.LiveAuth, FakeAuth("two@example.com", "", "plus"));
        Assert.Contains("已收录", mgr.CollectCurrent());   // 之前会按空 account_id 错并到 one 的槽
        Assert.Equal(2, mgr.LoadIndex().Count);
    }

    [Fact]
    public void CollectCurrent_RepairsStaleAuthPath_AndUpdatesMetadata()
    {
        var mgr = NewManager();
        Directory.CreateDirectory(mgr.AccDir);
        var index = new List<object>
        {
            new Dictionary<string, object>
            {
                ["slot"] = "acc-x", ["email"] = "x@example.com", ["plan"] = "plus",
                ["account_id"] = "id-x", ["auth_path"] = @"Z:\old\acc-x.json"
            }
        };
        mgr.WriteAuth(mgr.IndexPath, index);
        mgr.WriteAuth(mgr.LiveAuth, FakeAuth("x@example.com", "id-x", "pro"));

        var msg = mgr.CollectCurrent();
        Assert.Contains("已更新", msg);
        var local = Path.Combine(mgr.AccDir, "acc-x.json");
        Assert.True(File.Exists(local));
        var slot = Assert.Single(mgr.LoadIndex());
        Assert.Equal(local, slot.AuthPath);
        Assert.Equal("pro", slot.Plan);
    }

    // ---------- 单实例 ----------
    [Fact]
    public void SingleInstance_SecondAcquireFails_UntilDisposed()
    {
        var dir = Path.Combine(root, "inst");
        var first = SingleInstance.TryAcquire(dir);
        Assert.NotNull(first);
        var second = SingleInstance.TryAcquire(dir);
        Assert.Null(second);
        first.Dispose();
        var third = SingleInstance.TryAcquire(dir);
        Assert.NotNull(third);
        third.Dispose();
    }

    // ---------- 失效文案 ----------
    [Theory]
    [InlineData("HTTP 401 Unauthorized: {\"error\":{\"code\":\"refresh_token_invalidated\"}}", "会话已被结束，需重新登录")]
    [InlineData("HTTP 401 Unauthorized: {\"error\":{\"code\":\"token_revoked\"}}", "会话已被结束，需重新登录")]
    [InlineData("HTTP 401 Unauthorized: {\"error\":{\"code\":\"refresh_token_reused\"}}", "刷新令牌冲突，需重新登录")]
    [InlineData("HTTP 400 Bad Request: {\"error\":\"invalid_grant\"}", "登录态已过期，需重新登录")]
    [InlineData("HTTP 401 Unauthorized: {}", "登录态已失效，需重新登录")]
    public void AuthFailReason_AlwaysEndsWithReloginHint(string raw, string expected)
        => Assert.Equal(expected, Manager.AuthFailReason(raw));
}