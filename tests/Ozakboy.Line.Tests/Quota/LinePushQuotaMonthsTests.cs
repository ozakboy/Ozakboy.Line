using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 公開的月份鍵工具,以及守門員跨年換月的行為。全部離線。
/// The public month key helper, and the guard's behaviour across a year boundary. Entirely offline.
/// </summary>
[TestClass]
public sealed class LinePushQuotaMonthsTests
{
    [TestMethod]
    public void GetMonthKey_UsesJapanTime_WhateverTheInputOffset()
    {
        // 日本時間 1/31 23:59:59 與 2/1 00:00:00 的界線。
        // The boundary between 23:59:59 on 31 January and 00:00:00 on 1 February, Japan time.
        Assert.AreEqual("2026-01", LinePushQuotaMonths.GetMonthKey(new DateTimeOffset(2026, 1, 31, 14, 59, 59, TimeSpan.Zero)));
        Assert.AreEqual("2026-02", LinePushQuotaMonths.GetMonthKey(new DateTimeOffset(2026, 1, 31, 15, 0, 0, TimeSpan.Zero)));

        // 台灣(+08:00)的 2/1 00:00 是日本 01:00,已是 2 月;台灣 1/31 23:00 是日本 2/1 00:00,也是 2 月。
        // Taiwan's (+08:00) 1 February 00:00 is 01:00 in Japan, already February; Taiwan's 31 January 23:00 is 1 February 00:00 in Japan, February too.
        Assert.AreEqual("2026-02", LinePushQuotaMonths.GetMonthKey(new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.FromHours(8))));
        Assert.AreEqual("2026-02", LinePushQuotaMonths.GetMonthKey(new DateTimeOffset(2026, 1, 31, 23, 0, 0, TimeSpan.FromHours(8))));
        Assert.AreEqual("2026-01", LinePushQuotaMonths.GetMonthKey(new DateTimeOffset(2026, 1, 31, 22, 59, 59, TimeSpan.FromHours(8))));

        // 美東(-05:00)的 1/31 10:00 是日本 2/1 00:00。
        // US Eastern's (-05:00) 31 January 10:00 is 1 February 00:00 in Japan.
        Assert.AreEqual("2026-02", LinePushQuotaMonths.GetMonthKey(new DateTimeOffset(2026, 1, 31, 10, 0, 0, TimeSpan.FromHours(-5))));
    }

    [TestMethod]
    public void GetMonthKey_AcrossTheYearBoundary()
    {
        Assert.AreEqual("2025-12", LinePushQuotaMonths.GetMonthKey(new DateTimeOffset(2025, 12, 31, 23, 59, 59, TimeSpan.FromHours(9))));
        Assert.AreEqual("2026-01", LinePushQuotaMonths.GetMonthKey(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(9))));
        Assert.AreEqual("2025-12", LinePushQuotaMonths.GetMonthKey(new DateTimeOffset(2025, 12, 31, 14, 59, 59, TimeSpan.Zero)));
        Assert.AreEqual("2026-01", LinePushQuotaMonths.GetMonthKey(new DateTimeOffset(2025, 12, 31, 15, 0, 0, TimeSpan.Zero)));
    }

    [TestMethod]
    public async Task Guard_RollsFromDecemberToJanuary_AndLeavesTheOldMonthsReservationBehind()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0, start: new DateTimeOffset(2025, 12, 31, 14, 59, 58, TimeSpan.Zero));
        var decision = await fixture.ReserveAsync(1);
        Assert.AreEqual("2025-12", decision.Reservation!.MonthKey);
        Assert.AreEqual("2025-12", (await fixture.StatusAsync()).MonthKey);
        Assert.AreEqual(1L, (await fixture.StatusAsync()).Reserved);

        fixture.Clock.Advance(TimeSpan.FromSeconds(2));
        var january = await fixture.StatusAsync();

        Assert.AreEqual("2026-01", january.MonthKey);
        Assert.AreEqual(0L, january.Reserved, "12 月的預留不占 1 月。");
        Assert.AreEqual(2, fixture.QuotaRequests, "跨月之後舊月份的快照不能沿用。");
        Assert.AreEqual(1, (await fixture.LedgerAsync("2025-12")).Count);
    }

    [TestMethod]
    public async Task GetMonthKey_MatchesTheKeyTheGuardWritesIntoTheLedger()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0, start: new DateTimeOffset(2026, 1, 31, 15, 0, 0, TimeSpan.Zero));
        await fixture.ReserveAsync(1);

        var key = LinePushQuotaMonths.GetMonthKey(fixture.Clock.GetUtcNow());

        Assert.AreEqual("2026-02", key);
        Assert.AreEqual(1, (await fixture.LedgerAsync(key)).Count);
    }
}
