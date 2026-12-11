using Microsoft.Extensions.DependencyInjection;
using Ozakboy.Line.Messaging.Messages;
using Ozakboy.Line.Messaging.Quota;
using Ozakboy.Line.Tests.TestSupport;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 便利包裝、選項驗證與相依注入的測試。全部離線。
/// Tests for the convenience wrappers, option validation and dependency injection. Entirely offline.
/// </summary>
[TestClass]
public sealed class LinePushQuotaWrapperAndDiTests
{
    private static readonly string[] ThreeUsers = ["A", "B", "C"];

    // ---------- 便利包裝 ----------

    [TestMethod]
    public async Task PushWithQuota_Allowed_Sends_ThenMarksSent()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);

        var result = await fixture.Guard.PushWithQuotaAsync(fixture.Messaging, "U1", [new TextMessage("hi")], "test", 1);

        var sent = result.GetValueOrThrow();
        Assert.IsTrue(sent.Sent);
        Assert.IsTrue(sent.Decision.IsAllowed);
        Assert.IsNull(sent.CommitError);
        Assert.AreEqual(1, fixture.SendRequests);
        Assert.AreEqual(LinePushLedgerStatuses.Sent, (await fixture.LedgerAsync()).Single().Status);
    }

    [TestMethod]
    public async Task PushWithQuota_Refused_SendsNoHttpRequestAtAll()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 200);

        var result = await fixture.Guard.PushWithQuotaAsync(fixture.Messaging, "U1", [new TextMessage("hi")], "test", 1);

        var sent = result.GetValueOrThrow();
        Assert.IsFalse(sent.Sent);
        Assert.AreEqual(LinePushDenialReasons.QuotaExhausted, sent.Decision.DenialReason);
        Assert.AreEqual(0, fixture.SendRequests);
        Assert.AreEqual(0, (await fixture.LedgerAsync()).Count);
    }

    [TestMethod]
    public async Task PushWithQuota_SendFails_ReturnsTheOriginalError_AndKeepsTheStatusCodeCategory()
    {
        // 400 是 LINE 確定拒收,釋放;結果不明(5xx 等)的分類見 LinePushQuotaWrapperOutcomeTests。
        // 400 is a definite refusal by LINE, so it releases; the unknown-outcome classes are in LinePushQuotaWrapperOutcomeTests.
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        fixture.PushFails = true;
        fixture.PushFailureStatus = System.Net.HttpStatusCode.BadRequest;

        var direct = await fixture.Messaging.PushAsync("U1", [new TextMessage("hi")]);
        var guarded = await fixture.Guard.PushWithQuotaAsync(fixture.Messaging, "U1", [new TextMessage("hi")], "test", 1);

        Assert.IsTrue(direct.IsFailure);
        Assert.IsTrue(guarded.IsFailure);
        Assert.AreEqual(direct.Error!.Code, guarded.Error!.Code);
        Assert.AreEqual(direct.Error.Category, guarded.Error.Category);
        var entry = (await fixture.LedgerAsync()).Single();
        Assert.AreEqual(LinePushLedgerStatuses.Released, entry.Status);
        Assert.AreEqual(0L, (await fixture.StatusAsync()).Reserved);
    }

    [TestMethod]
    public async Task PushWithQuota_SendThrows_CountsAsSentThenRethrows()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        var throwing = new FakeLineMessagingClient(); // PushAsync 未安排 = 擲 NotSupportedException。

        await Assert.ThrowsExactlyAsync<NotSupportedException>(() =>
            fixture.Guard.PushWithQuotaAsync(throwing, "U1", [new TextMessage("hi")], "test", 1));

        Assert.AreEqual(LinePushLedgerStatuses.Sent, (await fixture.LedgerAsync()).Single().Status, "擲例外 = 結果不明,寧可多算。");
    }

    [TestMethod]
    public async Task MulticastWithQuota_SendsOnlyTheAllowedList()
    {
        var policy = new DictionaryRecipientPolicy(new() { ["B"] = 1 });
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0, policy: policy);
        await fixture.SeedAsync("B", LinePushLedgerStatuses.Sent);

        var result = await fixture.Guard.MulticastWithQuotaAsync(fixture.Messaging, ThreeUsers, [new TextMessage("hi")], "test", 2);

        var sent = result.GetValueOrThrow();
        Assert.IsTrue(sent.Sent);
        CollectionAssert.AreEqual(new List<string> { "A", "C" }, sent.Decision.AllowedRecipients.ToList());
        var body = fixture.Handler.Requests.Single(request => request.Uri.AbsolutePath.EndsWith("/multicast", StringComparison.Ordinal)).Json();
        CollectionAssert.AreEqual(new List<string> { "A", "C" }, body.GetProperty("to").EnumerateArray().Select(item => item.GetString()!).ToList());
        var ledger = await fixture.LedgerAsync();
        Assert.AreEqual(2, ledger.Count(entry => entry.Status == LinePushLedgerStatuses.Sent && entry.RecipientKey != "B"));
    }

    [TestMethod]
    public async Task MulticastWithQuota_SendFails_WithDefiniteRefusal_ReleasesAll()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        fixture.PushFails = true;
        fixture.PushFailureStatus = System.Net.HttpStatusCode.BadRequest;

        var result = await fixture.Guard.MulticastWithQuotaAsync(fixture.Messaging, ThreeUsers, [new TextMessage("hi")], "test", 1);

        Assert.IsTrue(result.IsFailure);
        var ledger = await fixture.LedgerAsync();
        Assert.AreEqual(3, ledger.Count);
        Assert.IsTrue(ledger.All(entry => entry.Status == LinePushLedgerStatuses.Released));
    }

    [TestMethod]
    public async Task MulticastWithQuota_Over500_FailsWithoutReservingOrSending()
    {
        using var fixture = new QuotaTestFixture(total: 10000, consumption: 0);
        var users = Enumerable.Range(0, 501).Select(index => "U" + index).ToList();

        var result = await fixture.Guard.MulticastWithQuotaAsync(fixture.Messaging, users, [new TextMessage("hi")], "test", 1);

        Assert.IsTrue(result.IsFailure);
        Assert.AreEqual(LineErrorCodes.TooManyRecipients, result.Error!.Code);
        Assert.AreEqual(0, (await fixture.LedgerAsync()).Count);
        Assert.AreEqual(0, fixture.Handler.Requests.Count);
    }

    // ---------- 選項驗證 ----------

    [TestMethod]
    [DataRow(1.1, 0.3)]
    [DataRow(0.6, -0.1)]
    [DataRow(double.NaN, 0.3)]
    [DataRow(0.2, 0.3)]
    public void Options_BadRatios_Throw(double tier3, double tier2)
    {
        var services = new ServiceCollection();

        Assert.ThrowsExactly<InvalidOperationException>(() => services.AddLinePushQuotaGuard(o =>
        {
            o.Tier3MinRemainingRatio = tier3;
            o.Tier2MinRemainingRatio = tier2;
        }));
    }

    [TestMethod]
    public void Options_NonPositiveDurationsOrBudget_Throw()
    {
        var services = new ServiceCollection();

        Assert.ThrowsExactly<InvalidOperationException>(() => services.AddLinePushQuotaGuard(o => o.CacheDuration = TimeSpan.Zero));
        Assert.ThrowsExactly<InvalidOperationException>(() => services.AddLinePushQuotaGuard(o => o.SnapshotMaxAge = TimeSpan.FromSeconds(-1)));
        Assert.ThrowsExactly<InvalidOperationException>(() => services.AddLinePushQuotaGuard(o => o.ReservationTimeout = TimeSpan.Zero));
        Assert.ThrowsExactly<InvalidOperationException>(() => services.AddLinePushQuotaGuard(o => o.MonthlyBudget = 0));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(-1)]
    public void Options_AutoPurgeKeepMonthsBelowOne_Throws(int keepMonths)
    {
        var services = new ServiceCollection();

        Assert.ThrowsExactly<InvalidOperationException>(() => services.AddLinePushQuotaGuard(o => o.AutoPurgeKeepMonths = keepMonths));
    }

    [TestMethod]
    public void Options_AutoPurgeKeepMonthsOneOrNull_IsAccepted()
    {
        var services = new ServiceCollection();

        services.AddLinePushQuotaGuard(o => o.AutoPurgeKeepMonths = 1);
        services.AddLinePushQuotaGuard(o => o.AutoPurgeKeepMonths = null);
    }

    [TestMethod]
    public void Options_ValidEdgeValues_AreAccepted()
    {
        var services = new ServiceCollection();

        services.AddLinePushQuotaGuard(o =>
        {
            o.Tier3MinRemainingRatio = 1;
            o.Tier2MinRemainingRatio = 0;
            o.MonthlyBudget = 1;
        });
    }

    // ---------- DI ----------

    [TestMethod]
    public void Di_Default_UsesInMemoryLedger_AndSingletonGuard()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLineMessaging(o => o.ChannelAccessToken = "test-channel-access-token");
        services.AddLinePushQuotaGuard();

        using var provider = services.BuildServiceProvider();

        Assert.IsInstanceOfType<InMemoryLinePushLedgerStore>(provider.GetRequiredService<ILinePushLedgerStore>());
        Assert.IsInstanceOfType<LinePushQuotaGuard>(provider.GetRequiredService<ILinePushQuotaGuard>());
        Assert.AreSame(provider.GetRequiredService<ILinePushQuotaGuard>(), provider.GetRequiredService<ILinePushQuotaGuard>());
    }

    [TestMethod]
    public void Di_UseJsonFile_UsesTheJsonLedger()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLinePushQuotaGuard(o => o.UseJsonFile(Path.Combine(Path.GetTempPath(), "ozl-quota-di", "x.json")));

        using var provider = services.BuildServiceProvider();

        Assert.IsInstanceOfType<JsonFileLinePushLedgerStore>(provider.GetRequiredService<ILinePushLedgerStore>());
    }

    [TestMethod]
    public void Di_HostLedger_RegisteredFirst_IsKept()
    {
        var host = new InMemoryLinePushLedgerStore();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ILinePushLedgerStore>(host);
        services.AddLinePushQuotaGuard(o => o.UseJsonFile("ignored.json"));

        using var provider = services.BuildServiceProvider();

        Assert.AreSame(host, provider.GetRequiredService<ILinePushLedgerStore>());
    }

    [TestMethod]
    public async Task Di_RecipientPolicy_IsPickedUp_WhenRegistered()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLinePushQuotaGuard(o => o.MonthlyBudget = 1000);
        services.AddSingleton<ILinePushRecipientPolicy>(new DictionaryRecipientPolicy([], fallback: 0));

        using var provider = services.BuildServiceProvider();
        var guard = provider.GetRequiredService<ILinePushQuotaGuard>();

        var decision = (await guard.TryReserveAsync(LinePushReservationRequest.ForPush("U1", "t", 2))).GetValueOrThrow();

        Assert.AreEqual(LinePushDenialReasons.RecipientCap, decision.DenialReason);
    }

    [TestMethod]
    public async Task Di_NamedChannel_MissingFromFactory_NeverFallsBackToAnotherAccount()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLineMessaging(o => o.ChannelAccessToken = "test-channel-access-token");
        services.AddLinePushQuotaGuard(o => o.ChannelName = "other");

        using var provider = services.BuildServiceProvider();
        var status = (await provider.GetRequiredService<ILinePushQuotaGuard>().GetStatusAsync()).GetValueOrThrow();

        Assert.AreEqual(LinePushQuotaSources.Unknown, status.Source);
    }
}
