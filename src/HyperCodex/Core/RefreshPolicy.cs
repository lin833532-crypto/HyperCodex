using System;

namespace HyperCodex.Core;

// 刷新循环自愈判定（纯逻辑，便于单元测试）。
// 背景：V0.5.0 曾出现刷新线程挂死后自动刷新停摆、界面时间戳冻结十几分钟。
public static class RefreshPolicy
{
    // 单轮刷新的硬上限：超过即认定该轮已废，允许作废并重开。
    // 取值大于最坏正常耗时（多路径 failover × 每请求超时），小于用户可感知的"卡死"。
    public const int HardBusySeconds = 180;

    // busy 粘滞判定：busy 且计时起点有效且超硬上限 => 该轮作废。
    public static bool BusyStuck(bool busy, DateTime busySince, DateTime now)
        => busy && busySince != DateTime.MinValue && (now - busySince).TotalSeconds > HardBusySeconds;

    // 看门狗补刷判定：空闲（非 busy 非 paused）且数据年龄超过 2 个刷新周期 + 30s => 补一轮。
    public static bool StaleIdle(bool busy, bool paused, DateTime lastRefresh, int refreshSeconds, DateTime now)
    {
        if (busy || paused) return false;
        if (lastRefresh == DateTime.MinValue) return false;
        return (now - lastRefresh).TotalSeconds > refreshSeconds * 2 + 30;
    }

    // 强制刷新（收录/切换完成后立刻刷新）撞上进行中的一轮：必须排队到本轮收尾后补刷，不能静默丢弃（否则要白等一个刷新周期）。
    public static bool QueueForce(bool busy, bool force) => busy && force;
}