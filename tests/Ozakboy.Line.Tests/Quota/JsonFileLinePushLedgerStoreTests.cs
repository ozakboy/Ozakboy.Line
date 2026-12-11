using System.Text.Json;
using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// JSON 檔帳本:契約測試加上檔案專屬的行為。
/// The JSON file ledger: the contract tests plus the file-specific behaviour.
/// </summary>
[TestClass]
public sealed class JsonFileLinePushLedgerStoreTests : LinePushLedgerStoreContractTests
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ozl-quota-" + Guid.NewGuid().ToString("N")[..8]);

    private static readonly string[] SpecFields =
        ["id", "recipientKey", "category", "tier", "cost", "monthKey", "status", "createdAt", "updatedAt"];

    private string FilePath => Path.Combine(_directory, "ledger.json");

    [TestCleanup]
    public void CleanDirectory()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    protected override ILinePushLedgerStore CreateStore() => Track(new JsonFileLinePushLedgerStore(FilePath));

    [TestMethod]
    public async Task Reopen_DataSurvives()
    {
        var first = CreateStore();
        await first.AddAsync([Entry("a", "U1", "sent", 2)]);

        var second = Track(new JsonFileLinePushLedgerStore(FilePath));

        var entry = (await second.ListMonthAsync("2026-03")).GetValueOrThrow().Single();
        Assert.AreEqual("a", entry.Id);
        Assert.AreEqual(2L, entry.Cost);
    }

    [TestMethod]
    public async Task Write_IsAtomic_NoTmpLeftBehind()
    {
        var store = CreateStore();

        await store.AddAsync([Entry("a", "U1", "reserved")]);
        await store.UpdateStatusAsync(["a"], LinePushLedgerStatuses.Sent, DateTimeOffset.UnixEpoch);

        Assert.IsTrue(File.Exists(FilePath));
        Assert.IsFalse(File.Exists(FilePath + ".tmp"));
        Assert.AreEqual(1, Directory.GetFiles(_directory).Length);
    }

    [TestMethod]
    public async Task OnlySpecFieldsAreStored_NoMessageContent()
    {
        var store = CreateStore();
        await store.AddAsync([Entry("a", "U1", "sent")]);

        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(FilePath));
        var names = document.RootElement[0].EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ToList();

        CollectionAssert.AreEqual(SpecFields.Order(StringComparer.Ordinal).ToList(), names);
    }

    [TestMethod]
    public async Task BroadcastEntry_OmitsRecipientKey()
    {
        var store = CreateStore();
        await store.AddAsync([Entry("a", null, "reserved", 50)]);

        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(FilePath));

        Assert.IsFalse(document.RootElement[0].TryGetProperty("recipientKey", out _));
        Assert.IsNull((await store.ListMonthAsync("2026-03")).GetValueOrThrow().Single().RecipientKey);
    }

    [TestMethod]
    public async Task CorruptFile_EveryOperationFails_NeverReadAsEmpty_AndFileIsNotOverwritten()
    {
        Directory.CreateDirectory(_directory);
        const string Garbage = "{ this is not json";
        await File.WriteAllTextAsync(FilePath, Garbage);
        var store = CreateStore();

        var results = new[]
        {
            await store.AddAsync([Entry("a", "U1", "reserved")]),
            (await store.UpdateStatusAsync(["a"], "sent", Epoch())).ToFailureOrSuccess(),
            (await store.ListMonthAsync("2026-03")).ToFailureOrSuccess(),
            (await store.GetRecipientUsageAsync(["U1"], "2026-03", true)).ToFailureOrSuccess(),
            (await store.ReleaseExpiredAsync(Epoch(), Epoch())).ToFailureOrSuccess(),
            (await store.PurgeBeforeAsync("2026-03")).ToFailureOrSuccess(),
        };

        foreach (var result in results)
        {
            Assert.IsTrue(result.IsFailure);
            Assert.AreEqual(LineErrorCodes.QuotaLedgerUnavailable, result.Error!.Code);
        }

        Assert.AreEqual(Garbage, await File.ReadAllTextAsync(FilePath), "壞檔不可被空清單覆蓋。");
    }

    [TestMethod]
    public async Task Guard_WithCorruptLedger_RefusesToLetAnythingThrough()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(FilePath, "[[[");
        var store = CreateStore();
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0, store: store);

        var reserve = await fixture.Guard.TryReserveAsync(LinePushReservationRequest.ForPush("U1", "t", 1));
        var status = await fixture.Guard.GetStatusAsync();

        Assert.IsTrue(reserve.IsFailure, "帳本壞掉不得當成空帳本放行。");
        Assert.AreEqual(LineErrorCodes.QuotaLedgerUnavailable, reserve.Error!.Code);
        Assert.IsTrue(status.IsFailure);
        Assert.AreEqual(0, fixture.SendRequests);
    }

    private static DateTimeOffset Epoch() => new(2026, 3, 10, 0, 0, 0, TimeSpan.Zero);
}
