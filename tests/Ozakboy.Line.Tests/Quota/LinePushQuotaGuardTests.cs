using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 推播額度守門員:分級門檻、預留、每人上限、並行、逾時與提交。全部離線。
/// The push quota guard: tier thresholds, reservations, per-person caps, concurrency, timeouts and commits.
/// Entirely offline.
/// </summary>
[TestClass]
public sealed class LinePushQuotaGuardTests
{
    private static readonly string[] PartialSent = ["A", "C", "Z"];
    private static readonly string[] OnlyA = ["A"];

    // ---------- 三級門檻 ----------

    // 保留線看「送出之後」的比例:(剩餘 − 成本) / 總額 ≥ 門檻。Total=200,單人推播成本 1。
    // The reserve line looks at the ratio after sending: (remaining − cost) / total ≥ the threshold. Total=200, a
    // single push costs 1.
    [TestMethod]
    [DataRow(79L, 3, true, null)]
    [DataRow(80L, 3, false, "tier_reserve")]
    [DataRow(139L, 2, true, null)]
    [DataRow(140L, 2, false, "tier_reserve")]
    [DataRow(199L, 1, true, null)]
    [DataRow(141L, 1, true, null)]
    [DataRow(200L, 1, false, "quota_exhausted")]
    [DataRow(200L, 2, false, "quota_exhausted")]
    [DataRow(200L, 3, false, "quota_exhausted")]
    public async Task TryReserve_TierThresholds_AtTheBoundaries(long consumption, int tier, bool allowed, string? reason)
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: consumption);

        var decision = await fixture.ReserveAsync(tier);

        Assert.AreEqual(allowed, decision.IsAllowed);
        Assert.AreEqual(reason, decision.DenialReason);
        Assert.AreEqual(allowed, decision.Reservation is not null);
        Assert.AreEqual(LinePushQuotaSources.Line, decision.Quota.Source);
    }

    // Total=200、Used=0:大成本的 broadcast 在分級 2 / 3 要看送出後剩多少。
    // Total=200, Used=0: a costly broadcast at tier 2 or 3 depends on what is left after sending.
    [TestMethod]
    [DataRow(80L, 3, true, null)]
    [DataRow(81L, 3, false, "tier_reserve")]
    [DataRow(140L, 2, true, null)]
    [DataRow(141L, 2, false, "tier_reserve")]
    [DataRow(200L, 3, false, "tier_reserve")]
    [DataRow(200L, 1, true, null)]
    [DataRow(201L, 1, false, "quota_exhausted")]
    [DataRow(201L, 3, false, "quota_exhausted")]
    public async Task TryReserve_TierThresholds_RatioAfterSending_BoundariesByCost(long cost, int tier, bool allowed, string? reason)
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);

        var decision = await fixture.ReserveBroadcastAsync(tier, cost);

        Assert.AreEqual(allowed, decision.IsAllowed);
        Assert.AreEqual(reason, decision.DenialReason);
        Assert.AreEqual(1d, decision.Quota.RemainingRatio, "Quota 是預留之前的狀態,比例仍是送出前的。");
    }

    [TestMethod]
    [DataRow(3, 100, false)]
    [DataRow(3, 60, false)]
    [DataRow(2, 100, false)]
    [DataRow(2, 50, true)]
    public async Task TryReserve_BigMulticast_IsRefusedWhenItWouldEatTheReserve(int tier, int people, bool allowed)
    {
        // 剩餘 120(60%)。tier 3 一送就低於 60% 所以連 1 人以上都過不了;100 人送完只剩 20(10%)。
        // Remaining 120 (60%). Tier 3 drops below 60% with any send; 100 people leave only 20 (10%).
        using var fixture = new QuotaTestFixture(total: 200, consumption: 80);
        var keys = Enumerable.Range(0, people).Select(index => "U" + index).ToList();

        var decision = (await fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForMulticast(keys, "test", tier))).GetValueOrThrow();

        Assert.AreEqual(allowed, decision.IsAllowed);
        Assert.AreEqual(allowed ? null : LinePushDenialReasons.TierReserve, decision.DenialReason);
        Assert.AreEqual(120L, decision.Quota.Remaining);
    }

    [TestMethod]
    public async Task TryReserve_Multicast_CostOverRemaining_RefusedEvenForTier1()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 198);

        var result = await fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForMulticast(["A", "B", "C"], "test", 1));

        var decision = result.GetValueOrThrow();
        Assert.IsFalse(decision.IsAllowed);
        Assert.AreEqual(LinePushDenialReasons.QuotaExhausted, decision.DenialReason);
        Assert.AreEqual(0, (await fixture.LedgerAsync()).Count, "被拒絕不得寫帳本。");
    }

    [TestMethod]
    public async Task TryReserve_Broadcast_UsesCallerCost()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);

        var allowed = (await fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForBroadcast(150, "news", 1))).GetValueOrThrow();
        var entries = await fixture.LedgerAsync();

        Assert.IsTrue(allowed.IsAllowed);
        Assert.AreEqual(1, entries.Count);
        Assert.IsNull(entries[0].RecipientKey);
        Assert.AreEqual(150L, entries[0].Cost);

        var refused = (await fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForNarrowcast(51, "news", 1))).GetValueOrThrow();
        Assert.IsFalse(refused.IsAllowed);
        Assert.AreEqual(LinePushDenialReasons.QuotaExhausted, refused.DenialReason);
    }

    [TestMethod]
    public async Task TryReserve_UnconfirmedReservationCountsAgainstRemaining()
    {
        // 剩餘 121 → 第一則送完剛好剩 120(60%)放行;預留 1 則後剩餘 120,第二則送完只剩 119,過不了保留線。
        using var fixture = new QuotaTestFixture(total: 200, consumption: 79);

        Assert.IsTrue((await fixture.ReserveAsync(3, "U1")).IsAllowed);
        var second = await fixture.ReserveAsync(3, "U2");

        Assert.IsFalse(second.IsAllowed);
        Assert.AreEqual(LinePushDenialReasons.TierReserve, second.DenialReason);
        Assert.AreEqual(1L, second.Quota.Reserved);
        Assert.AreEqual(120L, second.Quota.Remaining);
    }

    [TestMethod]
    public async Task TryReserve_ReservationsExhaustRemaining()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 198);

        Assert.IsTrue((await fixture.ReserveAsync(1, "U1")).IsAllowed);
        Assert.IsTrue((await fixture.ReserveAsync(1, "U2")).IsAllowed);
        var third = await fixture.ReserveAsync(1, "U3");

        Assert.IsFalse(third.IsAllowed);
        Assert.AreEqual(LinePushDenialReasons.QuotaExhausted, third.DenialReason);
    }

    // ---------- 每人上限 ----------

    [TestMethod]
    public async Task RecipientCap_Reached_RefusesTier2And3ButNotTier1()
    {
        var policy = new DictionaryRecipientPolicy(new() { ["U1"] = 8 });
        using var fixture = new QuotaTestFixture(total: 10000, policy: policy);
        for (var i = 0; i < 8; i++)
        {
            await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent);
        }

        foreach (var tier in new[] { 2, 3 })
        {
            var refused = await fixture.ReserveAsync(tier);
            Assert.IsFalse(refused.IsAllowed);
            Assert.AreEqual(LinePushDenialReasons.RecipientCap, refused.DenialReason);
            Assert.AreEqual("U1", refused.RejectedRecipients.Single().RecipientKey);
        }

        Assert.IsTrue((await fixture.ReserveAsync(1)).IsAllowed, "分級 1 不受每人上限限制。");
    }

    [TestMethod]
    public async Task RecipientCap_BelowCap_Allows()
    {
        var policy = new DictionaryRecipientPolicy(new() { ["U1"] = 8 });
        using var fixture = new QuotaTestFixture(total: 10000, policy: policy);
        for (var i = 0; i < 7; i++)
        {
            await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent);
        }

        Assert.IsTrue((await fixture.ReserveAsync(3)).IsAllowed);
    }

    [TestMethod]
    public async Task RecipientCap_CountsReservedToo()
    {
        var policy = new DictionaryRecipientPolicy(new() { ["U1"] = 8 });
        using var fixture = new QuotaTestFixture(total: 10000, policy: policy);
        for (var i = 0; i < 7; i++)
        {
            await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent);
        }

        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Reserved);

        var decision = await fixture.ReserveAsync(2);

        Assert.IsFalse(decision.IsAllowed);
        Assert.AreEqual(LinePushDenialReasons.RecipientCap, decision.DenialReason);
    }

    [TestMethod]
    public async Task RecipientCap_ReleasedAndOtherMonthsDoNotCount()
    {
        var policy = new DictionaryRecipientPolicy(new() { ["U1"] = 2 });
        using var fixture = new QuotaTestFixture(total: 10000, policy: policy);
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Released);
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent, monthKey: "2026-02");
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent);

        Assert.IsTrue((await fixture.ReserveAsync(3)).IsAllowed);
    }

    [TestMethod]
    public async Task RecipientCap_MulticastMixed_ReturnsAllowedAndRejectedAndCostsTheAllowedCount()
    {
        var policy = new DictionaryRecipientPolicy(new() { ["A"] = 8, ["B"] = 8 });
        using var fixture = new QuotaTestFixture(total: 10000, policy: policy);
        for (var i = 0; i < 8; i++)
        {
            await fixture.SeedAsync("A", LinePushLedgerStatuses.Sent);
        }

        // C 沒有上限(政策回 null)。
        var result = await fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForMulticast(["A", "B", "C"], "test", 2));

        var decision = result.GetValueOrThrow();
        Assert.IsTrue(decision.IsAllowed);
        Assert.AreEqual("B,C", string.Join(",", decision.AllowedRecipients));
        Assert.AreEqual("A", decision.RejectedRecipients.Single().RecipientKey);
        Assert.AreEqual(LinePushDenialReasons.RecipientCap, decision.RejectedRecipients.Single().Reason);
        Assert.AreEqual(2L, decision.Reservation!.Cost);
        Assert.AreEqual(2, decision.Reservation.EntryIds.Count);
        Assert.AreEqual(8 + 2, (await fixture.LedgerAsync()).Count);
        Assert.AreEqual(2L, (await fixture.StatusAsync()).Reserved, "每位放行的收件人預留 1 則。");
    }

    [TestMethod]
    public async Task RecipientCap_AllRejected_WholeRequestRefused()
    {
        var policy = new DictionaryRecipientPolicy([], fallback: 1);
        using var fixture = new QuotaTestFixture(total: 10000, policy: policy);
        await fixture.SeedAsync("A", LinePushLedgerStatuses.Sent);
        await fixture.SeedAsync("B", LinePushLedgerStatuses.Sent);

        var decision = (await fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForMulticast(["A", "B"], "t", 3))).GetValueOrThrow();

        Assert.IsFalse(decision.IsAllowed);
        Assert.AreEqual(LinePushDenialReasons.RecipientCap, decision.DenialReason);
        Assert.AreEqual(2, decision.RejectedRecipients.Count);
        Assert.AreEqual(0, decision.AllowedRecipients.Count);
    }

    [TestMethod]
    public async Task RecipientCap_PolicyReturnsNull_MeansNoCap_AndMissingPolicyMeansNoCap()
    {
        var nullPolicy = new DictionaryRecipientPolicy([]);
        using var withPolicy = new QuotaTestFixture(total: 10000, policy: nullPolicy);
        using var withoutPolicy = new QuotaTestFixture(total: 10000);
        foreach (var fixture in new[] { withPolicy, withoutPolicy })
        {
            for (var i = 0; i < 50; i++)
            {
                await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent);
            }

            Assert.IsTrue((await fixture.ReserveAsync(3)).IsAllowed);
        }
    }

    [TestMethod]
    public async Task RecipientCap_PartialRejection_ThenSiteQuotaRefuses_KeepsRejectionInfoAndWritesNothing()
    {
        var policy = new DictionaryRecipientPolicy(new() { ["A"] = 1 });
        using var fixture = new QuotaTestFixture(total: 200, consumption: 199, policy: policy);
        await fixture.SeedAsync("A", LinePushLedgerStatuses.Sent);

        var decision = (await fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForMulticast(["A", "B", "C"], "t", 2))).GetValueOrThrow();

        Assert.IsFalse(decision.IsAllowed);
        Assert.AreEqual(LinePushDenialReasons.QuotaExhausted, decision.DenialReason);
        Assert.AreEqual(1, decision.RejectedRecipients.Count);
        Assert.AreEqual(1, (await fixture.LedgerAsync()).Count);
    }

    // ---------- 並行 ----------

    [TestMethod]
    public async Task TryReserve_Concurrent_NeverOversells()
    {
        for (var round = 0; round < 5; round++)
        {
            // 帳本每個操作都先讓出執行緒,否則同步完成的記憶體帳本會讓「少了鎖」也測不出來。
            // Every ledger operation yields first; a synchronously completing in-memory ledger would hide a missing lock.
            using var fixture = new QuotaTestFixture(total: 10, consumption: 0, store: new YieldingLedgerStore(new InMemoryLinePushLedgerStore()));

            var tasks = Enumerable.Range(0, 50)
                .Select(index => Task.Run(() => fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForPush("U" + index, "t", 1))))
                .ToArray();
            var results = await Task.WhenAll(tasks);

            Assert.AreEqual(10, results.Count(result => result.GetValueOrThrow().IsAllowed), $"第 {round} 輪");
            Assert.AreEqual(10, (await fixture.LedgerAsync()).Count);
        }
    }

    // ---------- 逾時 ----------

    [TestMethod]
    public async Task Reservation_StillHoldsAt959_ReleasedAt1000()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        var decision = await fixture.ReserveAsync(1);
        Assert.AreEqual(fixture.Clock.GetUtcNow() + TimeSpan.FromMinutes(10), decision.Reservation!.ExpiresAt);

        fixture.Clock.Advance(TimeSpan.FromSeconds(9 * 60 + 59));
        Assert.AreEqual(1L, (await fixture.StatusAsync()).Reserved);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.AreEqual(0L, (await fixture.StatusAsync()).Reserved);
        Assert.AreEqual(LinePushLedgerStatuses.Released, (await fixture.LedgerAsync()).Single().Status);
    }

    [TestMethod]
    public async Task Commit_Success_AfterTimeout_StillRecordsSent()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        var reservation = (await fixture.ReserveAsync(1)).Reservation!;
        fixture.Clock.Advance(TimeSpan.FromMinutes(11));
        await fixture.StatusAsync();
        Assert.AreEqual(LinePushLedgerStatuses.Released, (await fixture.LedgerAsync()).Single().Status);

        var commit = await fixture.Guard.CommitAsync(reservation, true);

        Assert.IsTrue(commit.IsSuccess);
        Assert.AreEqual(LinePushLedgerStatuses.Sent, (await fixture.LedgerAsync()).Single().Status, "訊息確實送出了,帳要對。");
    }

    // ---------- 提交 ----------

    [TestMethod]
    public async Task Commit_Success_MarksSent_Failure_Releases()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        var ok = (await fixture.ReserveAsync(1, "U1")).Reservation!;
        var bad = (await fixture.ReserveAsync(1, "U2")).Reservation!;

        Assert.IsTrue((await fixture.Guard.CommitAsync(ok, true)).IsSuccess);
        Assert.IsTrue((await fixture.Guard.CommitAsync(bad, false)).IsSuccess);

        var ledger = await fixture.LedgerAsync();
        Assert.AreEqual(LinePushLedgerStatuses.Sent, ledger.Single(entry => entry.RecipientKey == "U1").Status);
        Assert.AreEqual(LinePushLedgerStatuses.Released, ledger.Single(entry => entry.RecipientKey == "U2").Status);
        Assert.AreEqual(0L, (await fixture.StatusAsync()).Reserved);
    }

    [TestMethod]
    public async Task Commit_Partial_ListedAreSent_RestReleased()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        var reservation = (await fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForMulticast(["A", "B", "C"], "t", 2)))
            .GetValueOrThrow().Reservation!;

        var commit = await fixture.Guard.CommitAsync(reservation, PartialSent);

        Assert.IsTrue(commit.IsSuccess);
        var ledger = await fixture.LedgerAsync();
        Assert.AreEqual(LinePushLedgerStatuses.Sent, ledger.Single(entry => entry.RecipientKey == "A").Status);
        Assert.AreEqual(LinePushLedgerStatuses.Released, ledger.Single(entry => entry.RecipientKey == "B").Status);
        Assert.AreEqual(LinePushLedgerStatuses.Sent, ledger.Single(entry => entry.RecipientKey == "C").Status);
    }

    [TestMethod]
    public async Task Commit_Partial_OnBroadcastReservation_IsRejected()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        var reservation = (await fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForBroadcast(5, "t", 1)))
            .GetValueOrThrow().Reservation!;

        var commit = await fixture.Guard.CommitAsync(reservation, OnlyA);

        Assert.IsTrue(commit.IsFailure);
        Assert.AreEqual(LineErrorCodes.InvalidPushQuotaRequest, commit.Error!.Code);
    }

    [TestMethod]
    public async Task Commit_Twice_IsIdempotent_AndDoesNotMoveUpdatedAt()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        var reservation = (await fixture.ReserveAsync(1)).Reservation!;
        Assert.IsTrue((await fixture.Guard.CommitAsync(reservation, true)).IsSuccess);
        var firstUpdate = (await fixture.LedgerAsync()).Single().UpdatedAt;

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.IsTrue((await fixture.Guard.CommitAsync(reservation, true)).IsSuccess);
        Assert.IsTrue((await fixture.Guard.CommitAsync(reservation, false)).IsSuccess, "已送出的不會被後來的失敗提交改回。");

        var entry = (await fixture.LedgerAsync()).Single();
        Assert.AreEqual(LinePushLedgerStatuses.Sent, entry.Status);
        Assert.AreEqual(firstUpdate, entry.UpdatedAt);
    }

    [TestMethod]
    public async Task Commit_UnknownReservation_NotFound()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        var ghost = new LinePushReservation { EntryIds = ["nope"], MonthKey = QuotaTestFixture.MonthKey, Cost = 1 };

        var commit = await fixture.Guard.CommitAsync(ghost, true);

        Assert.IsTrue(commit.IsFailure);
        Assert.AreEqual(LineErrorCodes.QuotaReservationNotFound, commit.Error!.Code);
    }

    // ---------- 請求驗證 ----------

    [TestMethod]
    public async Task TryReserve_InvalidRequests_FailWithValidationCodeAndWriteNothing()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        var invalid = new[]
        {
            LinePushReservationRequest.ForPush("U1", "t", 0),
            LinePushReservationRequest.ForPush("U1", "t", 4),
            LinePushReservationRequest.ForPush("U1", " ", 1),
            LinePushReservationRequest.ForPush(" ", "t", 1),
            LinePushReservationRequest.ForMulticast([], "t", 1),
            LinePushReservationRequest.ForMulticast(["A", "A"], "t", 1),
            LinePushReservationRequest.ForBroadcast(0, "t", 1),
            LinePushReservationRequest.ForNarrowcast(-5, "t", 1),
        };

        foreach (var request in invalid)
        {
            var result = await fixture.Guard.TryReserveAsync(request);
            Assert.IsTrue(result.IsFailure);
            Assert.AreEqual(LineErrorCodes.InvalidPushQuotaRequest, result.Error!.Code);
        }

        Assert.AreEqual(0, (await fixture.LedgerAsync()).Count);
        Assert.AreEqual(0, fixture.Handler.Requests.Count, "請求不合法不該打 LINE。");
    }

    // ---------- 已送計數 ----------

    [TestMethod]
    public async Task GetRecipientSentCount_CountsSentOnly_DefaultsToThisMonth()
    {
        using var fixture = new QuotaTestFixture(total: 10000);
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent);
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent);
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Reserved);
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Released);
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent, monthKey: "2026-02");

        Assert.AreEqual(2L, (await fixture.Guard.GetRecipientSentCountAsync("U1")).GetValueOrThrow());
        Assert.AreEqual(1L, (await fixture.Guard.GetRecipientSentCountAsync("U1", "2026-02")).GetValueOrThrow());
        Assert.AreEqual(0L, (await fixture.Guard.GetRecipientSentCountAsync("nobody")).GetValueOrThrow());
        Assert.IsTrue((await fixture.Guard.GetRecipientSentCountAsync("U1", "2026/02")).IsFailure);
        Assert.IsTrue((await fixture.Guard.GetRecipientSentCountAsync(" ")).IsFailure);
    }

    [TestMethod]
    public async Task Guard_ByDefault_NeverPurgesTheLedger()
    {
        using var fixture = new QuotaTestFixture(total: 10000);
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent, monthKey: "2025-01");
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent, monthKey: "2026-01");
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent, monthKey: "2026-02");

        Assert.IsNull(fixture.GuardOptions.AutoPurgeKeepMonths);
        await fixture.StatusAsync();

        Assert.AreEqual(1, (await fixture.LedgerAsync("2025-01")).Count, "預設不得自動清除宿主的資料。");
        Assert.AreEqual(1, (await fixture.LedgerAsync("2026-01")).Count);
        Assert.AreEqual(1, (await fixture.LedgerAsync("2026-02")).Count);
    }

    [TestMethod]
    public async Task Guard_AutoPurgeKeepTwoMonths_PurgesRecordsOlderThanPreviousMonth_KeepsPreviousMonth()
    {
        using var fixture = new QuotaTestFixture(total: 10000, configure: options => options.AutoPurgeKeepMonths = 2);
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent, monthKey: "2026-01");
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent, monthKey: "2026-02");
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent, monthKey: "2026-03");

        await fixture.StatusAsync();

        Assert.AreEqual(0, (await fixture.LedgerAsync("2026-01")).Count);
        Assert.AreEqual(1, (await fixture.LedgerAsync("2026-02")).Count);
        Assert.AreEqual(1, (await fixture.LedgerAsync("2026-03")).Count);
    }

    [TestMethod]
    public async Task Guard_AutoPurgeKeepOneMonth_KeepsOnlyTheCurrentMonth()
    {
        using var fixture = new QuotaTestFixture(total: 10000, configure: options => options.AutoPurgeKeepMonths = 1);
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent, monthKey: "2026-02");
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent, monthKey: "2026-03");

        await fixture.StatusAsync();

        Assert.AreEqual(0, (await fixture.LedgerAsync("2026-02")).Count);
        Assert.AreEqual(1, (await fixture.LedgerAsync("2026-03")).Count);
    }

    [TestMethod]
    public async Task Guard_AutoPurgeKeepThreeMonths_KeepsTwoMonthsBack()
    {
        using var fixture = new QuotaTestFixture(total: 10000, configure: options => options.AutoPurgeKeepMonths = 3);
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent, monthKey: "2025-12");
        await fixture.SeedAsync("U1", LinePushLedgerStatuses.Sent, monthKey: "2026-01");

        await fixture.StatusAsync();

        Assert.AreEqual(0, (await fixture.LedgerAsync("2025-12")).Count);
        Assert.AreEqual(1, (await fixture.LedgerAsync("2026-01")).Count);
    }

    [TestMethod]
    public async Task Guard_Logs_NeverContainRecipientKeys_OnMulticastDenialOrLineLookupFailure()
    {
        const string KeyA = "RECIPIENT-KEY-AAA-7f3";
        const string KeyB = "RECIPIENT-KEY-BBB-9c1";
        string[] keys = [KeyA, KeyB];

        // 路徑一:multicast 因額度不足被拒絕(Denied)。
        // Path one: a multicast refused for exhausted quota (Denied).
        var deniedLogger = new QuotaRecordingLogger<LinePushQuotaGuard>();
        using (var fixture = new QuotaTestFixture(total: 200, consumption: 199, logger: deniedLogger))
        {
            var decision = (await fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForMulticast(keys, "test", 1))).GetValueOrThrow();
            Assert.IsFalse(decision.IsAllowed);
        }

        // 路徑二:每人上限拒絕(Denied)。
        // Path two: a per-person cap refusal (Denied).
        var capLogger = new QuotaRecordingLogger<LinePushQuotaGuard>();
        using (var fixture = new QuotaTestFixture(
            total: 10000,
            policy: new DictionaryRecipientPolicy(new Dictionary<string, int> { [KeyA] = 1, [KeyB] = 1 }),
            logger: capLogger))
        {
            await fixture.SeedAsync(KeyA, LinePushLedgerStatuses.Sent);
            await fixture.SeedAsync(KeyB, LinePushLedgerStatuses.Sent);
            var decision = (await fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForMulticast(keys, "test", 2))).GetValueOrThrow();
            Assert.IsFalse(decision.IsAllowed);
        }

        // 路徑三:LINE 查詢失敗(LineLookupFailed),查不到額度時 multicast 被拒。
        // Path three: the LINE lookup fails (LineLookupFailed) and a multicast is refused for the unknown quota.
        var failureLogger = new QuotaRecordingLogger<LinePushQuotaGuard>();
        using (var fixture = new QuotaTestFixture(total: 200, logger: failureLogger))
        {
            fixture.LineFails = true;
            var decision = (await fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForMulticast(keys, "test", 2))).GetValueOrThrow();
            Assert.IsFalse(decision.IsAllowed);
        }

        // 沒有任何記錄就什麼都證明不了,先確認各路徑真的有寫日誌。
        // Without any entries nothing is proved, so first confirm each path really logged.
        Assert.IsTrue(deniedLogger.Entries.Any(entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Information), "額度不足的拒絕必須有日誌。");
        Assert.IsTrue(capLogger.Entries.Any(entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Information), "每人上限的拒絕必須有日誌。");
        Assert.IsTrue(failureLogger.Entries.Any(entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Warning), "LINE 查詢失敗必須有日誌。");

        foreach (var entry in deniedLogger.Entries.Concat(capLogger.Entries).Concat(failureLogger.Entries))
        {
            Assert.IsFalse(entry.Text.Contains(KeyA, StringComparison.Ordinal), $"日誌含有收件人鍵:{entry.Text}");
            Assert.IsFalse(entry.Text.Contains(KeyB, StringComparison.Ordinal), $"日誌含有收件人鍵:{entry.Text}");
        }
    }
}
