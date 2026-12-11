using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 帳本儲存體的契約測試:記憶體與 JSON 檔共用同一套。
/// Contract tests for ledger stores: the in-memory and the JSON file store share one set.
/// </summary>
public abstract class LinePushLedgerStoreContractTests
{
    private static readonly DateTimeOffset Base = new(2026, 3, 10, 0, 0, 0, TimeSpan.Zero);

    private readonly List<IDisposable> _disposables = [];

    [TestCleanup]
    public void Cleanup()
    {
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }
    }

    protected abstract ILinePushLedgerStore CreateStore();

    protected T Track<T>(T store)
        where T : ILinePushLedgerStore
    {
        if (store is IDisposable disposable)
        {
            _disposables.Add(disposable);
        }

        return store;
    }

    [TestMethod]
    public async Task AddThenListMonth_ReturnsOnlyThatMonth()
    {
        var store = CreateStore();
        Assert.IsTrue((await store.AddAsync([Entry("a", "U1", "reserved", 1, "2026-03"), Entry("b", "U1", "sent", 1, "2026-02")])).IsSuccess);

        var march = (await store.ListMonthAsync("2026-03")).GetValueOrThrow();

        Assert.AreEqual("a", march.Single().Id);
        Assert.AreEqual(0, (await store.ListMonthAsync("2026-04")).GetValueOrThrow().Count);
    }

    [TestMethod]
    public async Task UpdateStatus_ChangesOnlyTheGivenIds_AndReportsTheCount()
    {
        var store = CreateStore();
        await store.AddAsync([Entry("a", "U1", "reserved"), Entry("b", "U2", "reserved")]);
        var later = Base.AddMinutes(5);

        var updated = (await store.UpdateStatusAsync(["a", "missing"], LinePushLedgerStatuses.Sent, later)).GetValueOrThrow();

        Assert.AreEqual(1, updated);
        var entries = (await store.ListMonthAsync("2026-03")).GetValueOrThrow();
        Assert.AreEqual(LinePushLedgerStatuses.Sent, entries.Single(entry => entry.Id == "a").Status);
        Assert.AreEqual(later, entries.Single(entry => entry.Id == "a").UpdatedAt);
        Assert.AreEqual(LinePushLedgerStatuses.Reserved, entries.Single(entry => entry.Id == "b").Status);
        Assert.AreEqual(Base, entries.Single(entry => entry.Id == "b").UpdatedAt);
    }

    [TestMethod]
    public async Task GetRecipientUsage_SumsSentAndOptionallyReserved_PerKeyInOneBatch()
    {
        var store = CreateStore();
        await store.AddAsync(
        [
            Entry("1", "U1", "sent"),
            Entry("2", "U1", "reserved"),
            Entry("3", "U1", "released"),
            Entry("4", "U2", "sent", 3),
            Entry("5", "U3", "sent", 1, "2026-02"),
            Entry("6", null, "sent", 100),
        ]);

        var sentOnly = (await store.GetRecipientUsageAsync(["U1", "U2", "U3", "U4"], "2026-03", includeReserved: false)).GetValueOrThrow();
        var withReserved = (await store.GetRecipientUsageAsync(["U1", "U2"], "2026-03", includeReserved: true)).GetValueOrThrow();

        Assert.AreEqual(1L, sentOnly["U1"]);
        Assert.AreEqual(3L, sentOnly["U2"]);
        Assert.AreEqual(0L, sentOnly["U3"]);
        Assert.AreEqual(0L, sentOnly["U4"]);
        Assert.AreEqual(2L, withReserved["U1"]);
        Assert.AreEqual(3L, withReserved["U2"]);
    }

    [TestMethod]
    public async Task ReleaseExpired_ReleasesReservedAtOrBeforeTheBound_Only()
    {
        var store = CreateStore();
        await store.AddAsync(
        [
            Entry("old", "U1", "reserved", created: Base),
            Entry("edge", "U2", "reserved", created: Base.AddMinutes(10)),
            Entry("fresh", "U3", "reserved", created: Base.AddMinutes(10).AddTicks(1)),
            Entry("sent", "U4", "sent", created: Base),
        ]);

        var released = (await store.ReleaseExpiredAsync(Base.AddMinutes(10), Base.AddMinutes(20))).GetValueOrThrow();

        Assert.AreEqual(2, released);
        var entries = (await store.ListMonthAsync("2026-03")).GetValueOrThrow().ToDictionary(entry => entry.Id);
        Assert.AreEqual(LinePushLedgerStatuses.Released, entries["old"].Status);
        Assert.AreEqual(Base.AddMinutes(20), entries["old"].UpdatedAt);
        Assert.AreEqual(LinePushLedgerStatuses.Released, entries["edge"].Status);
        Assert.AreEqual(LinePushLedgerStatuses.Reserved, entries["fresh"].Status);
        Assert.AreEqual(LinePushLedgerStatuses.Sent, entries["sent"].Status);
    }

    [TestMethod]
    public async Task PurgeBefore_DeletesOlderMonthKeys_KeepsTheGivenOneAndNewer()
    {
        var store = CreateStore();
        await store.AddAsync(
        [
            Entry("a", "U1", "sent", 1, "2025-12"),
            Entry("b", "U1", "sent", 1, "2026-01"),
            Entry("c", "U1", "sent", 1, "2026-02"),
            Entry("d", "U1", "sent", 1, "2026-03"),
        ]);

        var purged = (await store.PurgeBeforeAsync("2026-02")).GetValueOrThrow();

        Assert.AreEqual(2, purged);
        Assert.AreEqual(0, (await store.ListMonthAsync("2025-12")).GetValueOrThrow().Count);
        Assert.AreEqual(0, (await store.ListMonthAsync("2026-01")).GetValueOrThrow().Count);
        Assert.AreEqual(1, (await store.ListMonthAsync("2026-02")).GetValueOrThrow().Count);
        Assert.AreEqual(1, (await store.ListMonthAsync("2026-03")).GetValueOrThrow().Count);
    }

    [TestMethod]
    public async Task ConcurrentAdds_LoseNothing()
    {
        var store = CreateStore();

        await Task.WhenAll(Enumerable.Range(0, 30).Select(index => Task.Run(() => store.AddAsync([Entry("e" + index, "U" + index, "sent")]))));

        Assert.AreEqual(30, (await store.ListMonthAsync("2026-03")).GetValueOrThrow().Count);
    }

    protected static LinePushLedgerEntry Entry(
        string id,
        string? key,
        string status,
        long cost = 1,
        string monthKey = "2026-03",
        DateTimeOffset? created = null) =>
        new()
        {
            Id = id,
            RecipientKey = key,
            Category = "test",
            Tier = 2,
            Cost = cost,
            MonthKey = monthKey,
            Status = status,
            CreatedAt = created ?? Base,
            UpdatedAt = created ?? Base,
        };
}
