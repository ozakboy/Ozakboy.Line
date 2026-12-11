using Microsoft.Extensions.Logging;
using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 守門員的健壯性:政策在鎖外、並行下每人上限、成本上限與溢位、帳本漏回鍵、清除失敗、選項複本、請求訊息。全部離線。
/// Robustness of the guard: the policy outside the lock, per-person caps under concurrency, cost cap and overflow,
/// ledger keys left out, a failing purge, the options copy and request messages. Entirely offline.
/// </summary>
[TestClass]
public sealed class LinePushQuotaGuardRobustnessTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    // ---------- 政策在鎖外 ----------

    [TestMethod]
    public async Task Policy_Throws_ExceptionPropagates_AndTheGuardStaysUsable()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0, policy: new ThrowingRecipientPolicy());

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForPush("U1", "t", 2)));

        // 鎖沒有被卡住、帳本沒有殘留:分級 1 不問政策,仍能正常預留。
        // Nothing holds the lock and the ledger is clean: tier 1 never asks the policy and still reserves.
        Assert.AreEqual(0, (await fixture.LedgerAsync()).Count);
        Assert.IsTrue((await fixture.Guard.GetStatusAsync().WaitAsync(Patience)).IsSuccess);
        Assert.IsTrue((await fixture.ReserveAsync(1)).IsAllowed);
    }

    [TestMethod]
    public async Task Policy_RunsOutsideTheLock_ASlowPolicyDoesNotStallOthers()
    {
        var policy = new BlockingRecipientPolicy(cap: 5);
        using var fixture = new QuotaTestFixture(total: 10000, consumption: 0, policy: policy);
        var reservation = (await fixture.ReserveAsync(1, "other")).Reservation!;

        var slow = fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForPush("U1", "t", 2));
        await policy.Reached.Task.WaitAsync(Patience);

        // 政策還在等的時候,別人的提交與取得狀態都要能完成。
        // While the policy still waits, other callers' commit and status must complete.
        Assert.IsTrue((await fixture.Guard.CommitAsync(reservation, true).WaitAsync(Patience)).IsSuccess);
        Assert.IsTrue((await fixture.Guard.GetStatusAsync().WaitAsync(Patience)).IsSuccess);
        Assert.IsFalse(slow.IsCompleted);

        policy.Release.SetResult();
        Assert.IsTrue((await slow.WaitAsync(Patience)).GetValueOrThrow().IsAllowed);
    }

    // ---------- 並行下每人上限 ----------

    [TestMethod]
    public async Task RecipientCap_ConcurrentTier2ToTheSamePerson_NeverExceedsTheCap()
    {
        for (var round = 0; round < 5; round++)
        {
            var policy = new DictionaryRecipientPolicy(new() { ["U1"] = 3 });
            using var fixture = new QuotaTestFixture(total: 10000, policy: policy, store: new YieldingLedgerStore(new InMemoryLinePushLedgerStore()));

            var tasks = Enumerable.Range(0, 12)
                .Select(_ => Task.Run(() => fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForPush("U1", "t", 2))))
                .ToArray();
            var results = await Task.WhenAll(tasks);

            Assert.AreEqual(3, results.Count(result => result.GetValueOrThrow().IsAllowed), $"第 {round} 輪");
            Assert.AreEqual(3, (await fixture.LedgerAsync()).Count);
        }
    }

    // ---------- 成本上限與溢位 ----------

    [TestMethod]
    [DataRow(1_000_000_001L)]
    [DataRow(long.MaxValue)]
    public async Task BroadcastAndNarrowcast_CostAboveTheCap_IsInvalid(long cost)
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);

        foreach (var request in new[]
        {
            LinePushReservationRequest.ForBroadcast(cost, "t", 1),
            LinePushReservationRequest.ForNarrowcast(cost, "t", 1),
        })
        {
            var result = await fixture.Guard.TryReserveAsync(request);
            Assert.IsTrue(result.IsFailure);
            Assert.AreEqual(LineErrorCodes.InvalidPushQuotaRequest, result.Error!.Code);
        }

        Assert.AreEqual(0, (await fixture.LedgerAsync()).Count);
    }

    [TestMethod]
    public async Task Broadcast_CostExactlyAtTheCap_IsValid()
    {
        using var fixture = new QuotaTestFixture(total: 5_000_000_000L, consumption: 0);

        var decision = await fixture.ReserveBroadcastAsync(1, 1_000_000_000L);

        Assert.IsTrue(decision.IsAllowed);
    }

    [TestMethod]
    public async Task Status_HugeLedgerFigures_SaturateInsteadOfThrowingOverflow()
    {
        using var fixture = new QuotaTestFixture(total: null, configure: o => o.MonthlyBudget = 100);
        await fixture.SeedAsync("A", LinePushLedgerStatuses.Sent, cost: long.MaxValue);
        await fixture.SeedAsync("B", LinePushLedgerStatuses.Sent, cost: long.MaxValue);
        await fixture.SeedAsync(null, LinePushLedgerStatuses.Reserved, cost: long.MaxValue);
        await fixture.SeedAsync(null, LinePushLedgerStatuses.Reserved, cost: long.MaxValue);

        var status = await fixture.StatusAsync();

        Assert.AreEqual(long.MaxValue, status.Used);
        Assert.AreEqual(long.MaxValue, status.Reserved);
        Assert.AreEqual(0L, status.Remaining);
        Assert.AreEqual(0d, status.RemainingRatio);
    }

    // ---------- 帳本漏回鍵 ----------

    [TestMethod]
    public async Task RecipientUsage_KeyLeftOutByTheStore_CountsAsZero_SoCapZeroStillRefuses()
    {
        var store = new FaultInjectingLedgerStore(new InMemoryLinePushLedgerStore()) { OmitUsageKeys = true };
        var policy = new DictionaryRecipientPolicy(new() { ["Z"] = 0, ["Five"] = 5 });
        using var fixture = new QuotaTestFixture(total: 10000, policy: policy, store: store);

        var refused = await fixture.ReserveAsync(2, "Z");
        var allowed = await fixture.ReserveAsync(2, "Five");

        Assert.IsFalse(refused.IsAllowed);
        Assert.AreEqual(LinePushDenialReasons.RecipientCap, refused.DenialReason);
        Assert.IsTrue(allowed.IsAllowed, "漏回視為 0 用量,上限 5 的人照常放行。");
    }

    // ---------- 清除失敗 ----------

    [TestMethod]
    public async Task AutoPurge_Fails_OnlyAWarning_VerdictsStillWork_AndItIsRetriedUntilItSucceeds()
    {
        var store = new FaultInjectingLedgerStore(new InMemoryLinePushLedgerStore()) { PurgeFails = true };
        var logger = new QuotaRecordingLogger<LinePushQuotaGuard>();
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0, configure: o => o.AutoPurgeKeepMonths = 2, store: store, logger: logger);

        var first = await fixture.StatusAsync();
        var decision = await fixture.ReserveAsync(1);

        Assert.AreEqual(LinePushQuotaSources.Line, first.Source);
        Assert.IsTrue(decision.IsAllowed, "清除失敗不擋判決。");
        Assert.AreEqual(2, store.PurgeCalls, "失敗的清除下次判決會再試。");
        Assert.AreEqual(2, logger.Entries.Count(entry => entry.Level == LogLevel.Warning && entry.Text.Contains("清除", StringComparison.Ordinal)));

        store.PurgeFails = false;
        await fixture.StatusAsync();
        await fixture.StatusAsync();
        Assert.AreEqual(3, store.PurgeCalls, "成功之後同一個月不再清。");
    }

    // ---------- 選項複本 ----------

    [TestMethod]
    public async Task Options_AreCopiedAtConstruction_LaterChangesDoNotAffectTheGuard()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 80);

        // 建構之後把門檻全部放寬、加上預算:對已建好的守門員不該有任何影響。
        // After construction, loosen every threshold and add a budget: the existing guard must not notice.
        fixture.GuardOptions.Tier3MinRemainingRatio = 0;
        fixture.GuardOptions.Tier2MinRemainingRatio = 0;
        fixture.GuardOptions.MonthlyBudget = 100000;
        fixture.GuardOptions.ReservationTimeout = TimeSpan.FromDays(1);

        var decision = await fixture.ReserveAsync(3);

        Assert.IsFalse(decision.IsAllowed);
        Assert.AreEqual(LinePushDenialReasons.TierReserve, decision.DenialReason);
        Assert.AreEqual(LinePushQuotaSources.Line, decision.Quota.Source);
        Assert.AreEqual(fixture.Clock.GetUtcNow(), (await fixture.ReserveAsync(1, "U2")).Reservation!.ExpiresAt - TimeSpan.FromMinutes(10));
    }

    // ---------- 請求訊息 ----------

    [TestMethod]
    public async Task ForMulticast_NullOrEmpty_SaysTheRecipientsMustNotBeEmpty()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);

        foreach (var request in new[]
        {
            LinePushReservationRequest.ForMulticast(null!, "t", 1),
            LinePushReservationRequest.ForMulticast([], "t", 1),
        })
        {
            var result = await fixture.Guard.TryReserveAsync(request);

            Assert.IsTrue(result.IsFailure);
            Assert.AreEqual(LineErrorCodes.InvalidPushQuotaRequest, result.Error!.Code);
            Assert.IsTrue(result.Error.Message.Contains("收件人不可為空", StringComparison.Ordinal), result.Error.Message);
        }
    }
}
