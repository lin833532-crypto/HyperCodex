using System;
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
}