using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 額度基準的來源:LINE 快取、失敗退路、不限量、日本時間月界、快照後已送。全部離線。
/// Where the quota basis comes from: the LINE cache, failure fallbacks, unlimited, the Japan-time month edge and
/// what was sent after the snapshot. Entirely offline.
/// </summary>
[TestClass]
public sealed class LinePushQuotaBasisTests
{
    // ---------- 快取 ----------

    [TestMethod]
    public async Task Cache_WithinCacheDuration_DoesNotCallLineAgain_ThenRefreshesAfterExpiry()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);

        await fixture.StatusAsync();
        await fixture.StatusAsync();
        fixture.Clock.Advance(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59));
        await fixture.StatusAsync();
        Assert.AreEqual(1, fixture.QuotaRequests);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.SetLimited(200, 50);
        var status = await fixture.StatusAsync();

        Assert.AreEqual(2, fixture.QuotaRequests);
        Assert.AreEqual(50L, status.Used);
    }

    [TestMethod]
    public async Task Cache_MonthChange_InvalidatesTheSnapshot()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 10);
        fixture.Clock.SetUtcNow(new DateTimeOffset(2026, 3, 31, 14, 59, 58, TimeSpan.Zero));
        await fixture.StatusAsync();
        Assert.AreEqual(1, fixture.QuotaRequests);

        // 才過 2 秒、還在快取期內,但日本時間已經換月,舊月份的數字不能沿用。
        // Only two seconds later and well inside the cache period, but Japan time has rolled into a new month; last
        // month's figures must not carry over.
        fixture.Clock.SetUtcNow(new DateTimeOffset(2026, 3, 31, 15, 0, 0, TimeSpan.Zero));
        fixture.SetLimited(200, 0);
        var status = await fixture.StatusAsync();

        Assert.AreEqual("2026-04", status.MonthKey);
        Assert.AreEqual(2, fixture.QuotaRequests);
        Assert.AreEqual(0L, status.Used);
    }

    // ---------- 日本時間月界 ----------

    [TestMethod]
    public async Task MonthKey_UsesJapanTime_NotUtcNorTaipei()
    {
        using var fixture = new QuotaTestFixture(total: 200, start: new DateTimeOffset(2026, 1, 31, 14, 59, 59, TimeSpan.Zero));

        // 日本 23:59:59(1 月)。
        Assert.AreEqual("2026-01", (await fixture.StatusAsync()).MonthKey);

        // 15:00:00Z = 台灣 23:00(仍是 1 月)、日本 2/1 00:00。
        fixture.Clock.SetUtcNow(new DateTimeOffset(2026, 1, 31, 15, 0, 0, TimeSpan.Zero));
        Assert.AreEqual("2026-02", (await fixture.StatusAsync()).MonthKey);

        // 2/28 15:00Z = 日本 3/1 00:00。
        fixture.Clock.SetUtcNow(new DateTimeOffset(2026, 2, 28, 15, 0, 0, TimeSpan.Zero));
        Assert.AreEqual("2026-03", (await fixture.StatusAsync()).MonthKey);
    }

    [TestMethod]
    public async Task PreviousMonthReservation_DoesNotAffectTheNewMonth()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0, start: new DateTimeOffset(2026, 1, 31, 14, 59, 59, TimeSpan.Zero));
        var decision = await fixture.ReserveAsync(1);
        Assert.AreEqual("2026-01", decision.Reservation!.MonthKey);
        Assert.AreEqual(1L, (await fixture.StatusAsync()).Reserved);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        var status = await fixture.StatusAsync();

        Assert.AreEqual("2026-02", status.MonthKey);
        Assert.AreEqual(0L, status.Reserved, "上月預留不該占用新月份。");
    }

    // ---------- LINE 失敗 ----------

    [TestMethod]
    public async Task LineFails_WithBudget_UsesLocalBudget()
    {
        using var fixture = new QuotaTestFixture(total: 200, configure: o => o.MonthlyBudget = 100);
        fixture.LineFails = true;
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent, cost: 40);

        var status = await fixture.StatusAsync();

        Assert.AreEqual(LinePushQuotaSources.LocalBudget, status.Source);
        Assert.AreEqual(100L, status.Total);
        Assert.AreEqual(40L, status.Used);
        Assert.AreEqual(60L, status.Remaining);
        Assert.AreEqual(0.6, status.RemainingRatio);
    }

    [TestMethod]
    public async Task LineFails_NoBudget_WithRecentSnapshot_UsesSnapshot()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 20);
        await fixture.StatusAsync();

        fixture.Clock.Advance(TimeSpan.FromMinutes(11));
        fixture.LineFails = true;
        var status = await fixture.StatusAsync();

        Assert.AreEqual(LinePushQuotaSources.LineSnapshot, status.Source);
        Assert.AreEqual(200L, status.Total);
        Assert.AreEqual(20L, status.Used);
    }

    [TestMethod]
    public async Task LineFails_SnapshotAtExactlyMaxAge_StillUsable_ButOlderIsUnknown()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 20);
        await fixture.StatusAsync();
        fixture.LineFails = true;

        fixture.Clock.Advance(TimeSpan.FromHours(1));
        Assert.AreEqual(LinePushQuotaSources.LineSnapshot, (await fixture.StatusAsync()).Source);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.AreEqual(LinePushQuotaSources.Unknown, (await fixture.StatusAsync()).Source);
    }

    [TestMethod]
    public async Task LineFails_NeverSucceeded_Unknown_OnlyTier1Allowed()
    {
        using var fixture = new QuotaTestFixture(total: 200);
        fixture.LineFails = true;

        var tier1 = await fixture.ReserveAsync(1, "U1");
        var tier2 = await fixture.ReserveAsync(2, "U2");
        var tier3 = await fixture.ReserveAsync(3, "U3");

        Assert.AreEqual(LinePushQuotaSources.Unknown, tier1.Quota.Source);
        Assert.IsTrue(tier1.IsAllowed);
        Assert.IsFalse(tier2.IsAllowed);
        Assert.AreEqual(LinePushDenialReasons.QuotaUnknown, tier2.DenialReason);
        Assert.AreEqual(LinePushDenialReasons.QuotaUnknown, tier3.DenialReason);
        Assert.IsNull(tier1.Quota.Total);
        Assert.IsNull(tier1.Quota.Remaining);
    }

    [TestMethod]
    public async Task LineFails_NoRetryStorm_RetriesOnlyAfterOneMinute()
    {
        using var fixture = new QuotaTestFixture(total: 200);
        fixture.LineFails = true;

        for (var i = 0; i < 5; i++)
        {
            await fixture.StatusAsync();
        }

        Assert.AreEqual(1, fixture.QuotaRequests, "失敗之後不該每次請求都打 LINE。");

        fixture.Clock.Advance(TimeSpan.FromSeconds(59));
        await fixture.StatusAsync();
        Assert.AreEqual(1, fixture.QuotaRequests);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.LineFails = false;
        var status = await fixture.StatusAsync();
        Assert.AreEqual(2, fixture.QuotaRequests);
        Assert.AreEqual(LinePushQuotaSources.Line, status.Source);
    }

    [TestMethod]
    public async Task LineFails_NoMessagingClient_CountsAsFailure_NeverFallsBackElsewhere()
    {
        using var fixture = new QuotaTestFixture(total: 200, withMessaging: false);

        var status = await fixture.StatusAsync();

        Assert.AreEqual(LinePushQuotaSources.Unknown, status.Source);
        Assert.AreEqual(0, fixture.Handler.Requests.Count);
    }

    // ---------- type = none ----------

    [TestMethod]
    public async Task LineNone_WithoutBudget_IsUnlimited_AllTiersAllowed()
    {
        using var fixture = new QuotaTestFixture(total: null, consumption: 999999);

        foreach (var tier in new[] { 1, 2, 3 })
        {
            var decision = await fixture.ReserveAsync(tier, "U" + tier);
            Assert.IsTrue(decision.IsAllowed);
            Assert.AreEqual(LinePushQuotaSources.Unlimited, decision.Quota.Source);
            Assert.IsNull(decision.Quota.Total);
            Assert.IsNull(decision.Quota.RemainingRatio);
        }
    }

    [TestMethod]
    [DataRow(39L, 3, true)]
    [DataRow(40L, 3, false)]
    [DataRow(69L, 2, true)]
    [DataRow(70L, 2, false)]
    [DataRow(100L, 1, false)]
    public async Task LineNone_WithBudget_LocalBudgetTiersApply(long sentAlready, int tier, bool allowed)
    {
        using var fixture = new QuotaTestFixture(total: null, configure: o => o.MonthlyBudget = 100);
        await fixture.SeedAsync("X", LinePushLedgerStatuses.Sent, cost: sentAlready);

        var decision = await fixture.ReserveAsync(tier);

        Assert.AreEqual(LinePushQuotaSources.LocalBudget, decision.Quota.Source);
        Assert.AreEqual(allowed, decision.IsAllowed);
    }

    // ---------- Used 計入快照後已送 ----------

    [TestMethod]
    public async Task Used_IncludesSentAfterTheSnapshot()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 100);
        var reservation = (await fixture.ReserveAsync(1)).Reservation!;
        Assert.AreEqual(100L, (await fixture.StatusAsync()).Used);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        await fixture.Guard.CommitAsync(reservation, true);

        var status = await fixture.StatusAsync();
        Assert.AreEqual(101L, status.Used, "快照之後才送出、LINE 數字還沒算到的要自己加。");
        Assert.AreEqual(99L, status.Remaining);
        Assert.AreEqual(1, fixture.QuotaRequests, "仍在快取期內。");
    }

    [TestMethod]
    public async Task Used_DoesNotDoubleCountSentBeforeTheSnapshot()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 100);
        var reservation = (await fixture.ReserveAsync(1)).Reservation!;
        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        await fixture.Guard.CommitAsync(reservation, true);

        // 重新取得快照之後,LINE 的數字已含這一則,不能再加一次。
        fixture.Clock.Advance(TimeSpan.FromMinutes(11));
        fixture.SetLimited(200, 101);
        var status = await fixture.StatusAsync();

        Assert.AreEqual(101L, status.Used);
    }

    [TestMethod]
    public async Task Used_SentAtTheSameInstantAsTheSnapshot_IsNotCountedTwice()
    {
        // 與快照同一刻已經是已送:LINE 的數字取得時就含它了,不能再加一次(嚴格大於,不是大於等於)。
        // Already sent at the very instant of the snapshot: LINE's figure includes it from the start, so it must not
        // be added again (strictly greater than, not greater or equal).
        using var fixture = new QuotaTestFixture(total: 200, consumption: 100);
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent, cost: 5);

        var status = await fixture.StatusAsync();

        Assert.AreEqual(100L, status.Used);
    }

    [TestMethod]
    public async Task Status_RemainingNeverNegative()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 250);

        var status = await fixture.StatusAsync();

        Assert.AreEqual(0L, status.Remaining);
        Assert.AreEqual(0d, status.RemainingRatio);
    }

    [TestMethod]
    public async Task Status_FromLine_ExposesFetchTime()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);

        var status = await fixture.StatusAsync();

        Assert.AreEqual(fixture.Clock.GetUtcNow(), status.LineFetchedAt);
        Assert.AreEqual(QuotaTestFixture.MonthKey, status.MonthKey);
    }
}
