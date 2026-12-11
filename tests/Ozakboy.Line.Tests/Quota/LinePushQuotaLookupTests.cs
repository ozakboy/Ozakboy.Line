using Microsoft.Extensions.Logging;
using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 查 LINE 額度這一段:不卡住別人、只查一次、時鐘倒退、沒設定的記錄量,以及各種「查不到」的變體。全部離線。
/// The LINE quota lookup: it stalls nobody, asks only once, survives a clock that goes back, logs "not configured"
/// sparingly, and the various ways of "no answer". Entirely offline.
/// </summary>
[TestClass]
public sealed class LinePushQuotaLookupTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    // ---------- 鎖外查詢 ----------

    [TestMethod]
    public async Task SlowLineLookup_DoesNotStallAnotherTier1Commit()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        var reservation = (await fixture.ReserveAsync(1)).Reservation!;

        // 讓快取過期,下一次取得狀態要重新問 LINE,而 LINE 卡住不回。
        // Let the cache expire so the next status asks LINE again, and LINE hangs.
        fixture.Clock.Advance(TimeSpan.FromMinutes(11));
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Delay.Hold = hold.Task;
        var slowStatus = fixture.Guard.GetStatusAsync();
        await fixture.Delay.Reached.Task.WaitAsync(Patience);

        // LINE 還卡著時,另一個請求的提交必須能完成(提交不在 LINE 的鎖後面)。
        // While LINE is still hanging, another request's commit must complete (the commit is not queued behind LINE).
        var commit = await fixture.Guard.CommitAsync(reservation, true).WaitAsync(Patience);

        Assert.IsTrue(commit.IsSuccess);
        Assert.IsFalse(slowStatus.IsCompleted, "LINE 還沒回,取得狀態的請求仍在等。");

        hold.SetResult();
        Assert.IsTrue((await slowStatus.WaitAsync(Patience)).IsSuccess);
        Assert.AreEqual(LinePushLedgerStatuses.Sent, (await fixture.LedgerAsync()).Single().Status);
    }

    [TestMethod]
    public async Task ConcurrentRequestsWithAnExpiredCache_AskLineOnlyOnce()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Delay.Hold = hold.Task;

        var tasks = Enumerable.Range(0, 5)
            .Select(index => Task.Run(() => fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForPush("U" + index, "t", 1))))
            .ToArray();
        await fixture.Delay.Reached.Task.WaitAsync(Patience);

        // 讓其餘請求有時間在刷新鎖前排好隊;不論排得好不好,通過的方向都不會因此不穩,只有「沒做 double-check」才會因此變紅。
        // Give the other requests time to queue at the refresh lock; the passing direction is stable whether or not
        // they all made it, and only a missing double-check turns red because of it.
        await Task.Delay(300);
        hold.SetResult();
        var results = await Task.WhenAll(tasks).WaitAsync(Patience);

        Assert.IsTrue(results.All(result => result.GetValueOrThrow().IsAllowed));
        Assert.AreEqual(1, fixture.QuotaRequests, "取得刷新鎖後要再確認一次,別人剛查完就直接用。");
    }

    // ---------- 刷新與進主鎖之間過期 ----------

    [TestMethod]
    public async Task SnapshotExpiresBetweenRefreshAndLock_StillJudgedByLineNotTheBudget()
    {
        // 預算遠大於 LINE 的總額;LINE 剩 10 則(5%),分級 3 依 LINE 比例必須被擋。
        // The budget is far larger than LINE's total; LINE has 10 left (5%), so tier 3 must be blocked by LINE's ratio.
        using var fixture = new QuotaTestFixture(total: 200, consumption: 190, configure: options => options.MonthlyBudget = 100_000);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Delay.Hold = hold.Task;

        var pending = fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForPush("U1", "test", 3));
        await fixture.Delay.Reached.Task.WaitAsync(Patience);

        // 查詢卡住時時間跨過 CacheDuration:快照取得時間(查詢開始時)到進主鎖時已超過 10 分鐘。
        // Time crosses CacheDuration while the lookup hangs: by the time the lock is taken the snapshot's fetch time is
        // more than 10 minutes old.
        fixture.Clock.Advance(TimeSpan.FromMinutes(11));
        hold.SetResult();
        var decision = (await pending.WaitAsync(Patience)).GetValueOrThrow();

        Assert.IsFalse(decision.IsAllowed, "依 LINE 的數字分級 3 必須被擋,不能被遠大於 LINE 的預算放行。");
        Assert.AreEqual(LinePushDenialReasons.TierReserve, decision.DenialReason);
        Assert.AreEqual(LinePushQuotaSources.Line, decision.Quota.Source);
    }

    [TestMethod]
    public async Task SnapshotExpiresBetweenRefreshAndLock_StatusStillReportsLine()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 190, configure: options => options.MonthlyBudget = 100_000);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Delay.Hold = hold.Task;

        var pending = fixture.Guard.GetStatusAsync();
        await fixture.Delay.Reached.Task.WaitAsync(Patience);
        fixture.Clock.Advance(TimeSpan.FromMinutes(11));
        hold.SetResult();
        var status = (await pending.WaitAsync(Patience)).GetValueOrThrow();

        Assert.AreEqual(LinePushQuotaSources.Line, status.Source);
        Assert.AreEqual(200L, status.Total);
    }

    // ---------- 時鐘倒退 ----------

    [TestMethod]
    public async Task ClockGoesBackwards_CachedSnapshotCountsAsExpired()
    {
        var start = new DateTimeOffset(2026, 3, 10, 0, 0, 0, TimeSpan.Zero);
        var clock = new SettableClock(start);
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        using var guard = new LinePushQuotaGuard(fixture.Store, fixture.Messaging, new LinePushQuotaOptions(), null, clock);

        Assert.IsTrue((await guard.GetStatusAsync()).IsSuccess);
        Assert.AreEqual(1, fixture.QuotaRequests);

        // 時鐘往回撥 1 分鐘:快取的取得時間在「未來」,不能當成還新鮮。
        // The clock goes back a minute: the fetch time is now in the future and must not count as fresh.
        clock.Now = start - TimeSpan.FromMinutes(1);
        Assert.IsTrue((await guard.GetStatusAsync()).IsSuccess);

        Assert.AreEqual(2, fixture.QuotaRequests);
    }

    [TestMethod]
    public async Task ClockGoesBackwards_FailureCooldownCountsAsOver()
    {
        var start = new DateTimeOffset(2026, 3, 10, 0, 0, 0, TimeSpan.Zero);
        var clock = new SettableClock(start);
        using var fixture = new QuotaTestFixture(total: 200);
        fixture.LineFails = true;
        using var guard = new LinePushQuotaGuard(fixture.Store, fixture.Messaging, new LinePushQuotaOptions(), null, clock);

        await guard.GetStatusAsync();
        await guard.GetStatusAsync();
        Assert.AreEqual(1, fixture.QuotaRequests, "冷卻內不重試。");

        clock.Now = start - TimeSpan.FromSeconds(30);
        await guard.GetStatusAsync();

        Assert.AreEqual(2, fixture.QuotaRequests, "失敗時間在未來,冷卻視為已過,可以重試。");
    }

    // ---------- 沒設定的記錄量 ----------

    [TestMethod]
    public async Task NotConfigured_OnlyTheFirstLookupFailureIsAWarning_TheRestAreDebug()
    {
        var logger = new QuotaRecordingLogger<LinePushQuotaGuard>();
        using var fixture = new QuotaTestFixture(total: 200, withMessaging: false, logger: logger);

        for (var i = 0; i < 4; i++)
        {
            await fixture.StatusAsync();
            fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        }

        Assert.AreEqual(1, logger.Entries.Count(entry => entry.Level == LogLevel.Warning), "第一次是警告。");
        Assert.AreEqual(3, logger.Entries.Count(entry => entry.Level == LogLevel.Debug), "其後降為除錯。");
    }

    [TestMethod]
    public async Task OtherLookupFailures_StayWarningsEveryTime()
    {
        var logger = new QuotaRecordingLogger<LinePushQuotaGuard>();
        using var fixture = new QuotaTestFixture(total: 200, logger: logger);
        fixture.LineFails = true;

        for (var i = 0; i < 3; i++)
        {
            await fixture.StatusAsync();
            fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        }

        Assert.AreEqual(3, logger.Entries.Count(entry => entry.Level == LogLevel.Warning));
    }

    // ---------- 各種「查不到」 ----------

    [TestMethod]
    public async Task LineFails_WithBudget_AndAFreshSnapshot_StillPrefersTheLocalBudget()
    {
        // 已定案的優先序:LINE 失敗時,有本地月預算就用預算,即使手上還有可用的舊快照。
        // The settled order: when LINE fails, a local monthly budget wins even though a usable old snapshot exists.
        using var fixture = new QuotaTestFixture(total: 200, consumption: 20, configure: o => o.MonthlyBudget = 100);
        var first = await fixture.StatusAsync();
        Assert.AreEqual(LinePushQuotaSources.Line, first.Source);

        fixture.Clock.Advance(TimeSpan.FromMinutes(11));
        fixture.LineFails = true;
        var status = await fixture.StatusAsync();

        Assert.AreEqual(LinePushQuotaSources.LocalBudget, status.Source);
        Assert.AreEqual(100L, status.Total);
    }

    [TestMethod]
    public async Task ConsumptionFails_AfterQuotaSucceeded_CountsAsLineFailure()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        fixture.ConsumptionFails = true;

        var status = await fixture.StatusAsync();

        Assert.AreEqual(1, fixture.QuotaRequests, "額度端點成功了。");
        Assert.AreEqual(LinePushQuotaSources.Unknown, status.Source, "只有一半的答案不能採用。");
        Assert.IsNull(status.Total);
    }

    [TestMethod]
    public async Task ConsumptionFails_WithBudget_FallsBackToTheBudget()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0, configure: o => o.MonthlyBudget = 100);
        fixture.ConsumptionFails = true;

        var status = await fixture.StatusAsync();

        Assert.AreEqual(LinePushQuotaSources.LocalBudget, status.Source);
    }

    [TestMethod]
    public async Task LimitedWithoutValue_CountsAsLineFailure()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        fixture.SetRawQuota("""{"type":"limited"}""");

        var status = await fixture.StatusAsync();

        Assert.AreEqual(LinePushQuotaSources.Unknown, status.Source, "limited 卻沒有 value 是壞回應,不當成 0 或不限量。");
        Assert.IsNull(status.Total);
    }
}
