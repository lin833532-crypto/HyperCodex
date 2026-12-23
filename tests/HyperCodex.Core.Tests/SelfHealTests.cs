using System;
using System.Net;
using System.Net.Http;
using HyperCodex.Core;
using Xunit;

namespace HyperCodex.Core.Tests;

// v0.5.1 自愈修复的判定逻辑测试：边缘拦截页分类 + 刷新看门狗。
public class SelfHealTests
{
    [Theory]
    [InlineData(403, "<html><head></head><body>blocked</body></html>", true)]
    [InlineData(403, "  <!DOCTYPE html><html></html>", true)]
    [InlineData(503, "<html>upstream connect error</html>", true)]
    [InlineData(401, "{\"error\":\"invalid_token\"}", false)]
    [InlineData(403, "", false)]
    [InlineData(403, null, false)]
    [InlineData(200, "<html>not an error</html>", false)]
    public void EdgeBlock_OnlyHtmlErrorBodies(int status, string body, bool expected)
        => Assert.Equal(expected, Manager.IsEdgeBlock((System.Net.HttpStatusCode)status, body));

    [Fact]
    public void BusyStuck_TrueOnlyWhenBusyAndOverHardLimit()
    {
        var now = new DateTime(2026, 12, 18, 12, 0, 0);
        Assert.True(RefreshPolicy.BusyStuck(true, now.AddSeconds(-RefreshPolicy.HardBusySeconds - 1), now));
        Assert.False(RefreshPolicy.BusyStuck(true, now.AddSeconds(-RefreshPolicy.HardBusySeconds), now));
        Assert.False(RefreshPolicy.BusyStuck(true, now.AddSeconds(-30), now));
        Assert.False(RefreshPolicy.BusyStuck(false, now.AddSeconds(-9999), now));
        Assert.False(RefreshPolicy.BusyStuck(true, DateTime.MinValue, now));
    }

    [Fact]
    public void StaleIdle_RequiresIdleAndOldEnoughData()
    {
        var now = new DateTime(2026, 12, 18, 12, 0, 0);
        int rs = 60;
        double limit = rs * 2 + 30;
        Assert.True(RefreshPolicy.StaleIdle(false, false, now.AddSeconds(-limit - 1), rs, now));
        Assert.False(RefreshPolicy.StaleIdle(false, false, now.AddSeconds(-limit), rs, now));
        Assert.False(RefreshPolicy.StaleIdle(false, false, now.AddSeconds(-10), rs, now));
        Assert.False(RefreshPolicy.StaleIdle(true, false, now.AddSeconds(-9999), rs, now));
        Assert.False(RefreshPolicy.StaleIdle(false, true, now.AddSeconds(-9999), rs, now));
        Assert.False(RefreshPolicy.StaleIdle(false, false, DateTime.MinValue, rs, now));
    }

    [Fact]
    public void QueueForce_QueuesOnlyWhenBusyAndForced()
    {
        Assert.True(RefreshPolicy.QueueForce(true, true));    // 收录/切换后撞上在跑的一轮：排队补刷
        Assert.False(RefreshPolicy.QueueForce(true, false));  // 普通定时刷新遇到忙：直接跳过
        Assert.False(RefreshPolicy.QueueForce(false, true));  // 空闲：直接开刷，无需排队
        Assert.False(RefreshPolicy.QueueForce(false, false));
    }

    [Theory]
    [InlineData("HTTP 401 Unauthorized: {\"error\":{\"code\":\"refresh_token_invalidated\",\"message\":\"Your session has ended. Please log in again.\"}}", "会话已被结束")]
    [InlineData("HTTP 401 Unauthorized: {\"error\":{\"code\":\"token_revoked\",\"message\":\"Encountered invalidated oauth token for user\"}}", "会话已被结束")]
    [InlineData("HTTP 401 Unauthorized: {\"error\":{\"code\":\"refresh_token_reused\"}}", "刷新令牌冲突")]
    [InlineData("HTTP 400 Bad Request: {\"error\":\"invalid_grant\"}", "登录态已过期")]
    [InlineData("HTTP 401 Unauthorized: {}", "登录态已失效")]
    [InlineData("", "登录态已失效")]
    [InlineData(null, "登录态已失效")]
    public void AuthFailReason_ClassifiesRevokedAndOthers(string message, string expectedPart)
        => Assert.Contains(expectedPart, Manager.AuthFailReason(message));

    [Fact]
    public void IsAuthFail_RevokedVsNetwork()
    {
        Assert.True(Manager.IsAuthFail(new ApiHttpException(HttpStatusCode.Unauthorized, "{\"error\":{\"code\":\"token_revoked\"}}")));
        Assert.True(Manager.IsAuthFail(new ApiHttpException(HttpStatusCode.BadRequest, "{\"error\":{\"code\":\"refresh_token_invalidated\"}}")));
        Assert.False(Manager.IsAuthFail(new ApiHttpException(HttpStatusCode.Forbidden, "<html>blocked</html>")));
        Assert.False(Manager.IsAuthFail(new TimeoutException("响应体读取超时(15000ms)")));
        Assert.False(Manager.IsAuthFail(new HttpRequestException("The SSL connection could not be established")));
    }
}