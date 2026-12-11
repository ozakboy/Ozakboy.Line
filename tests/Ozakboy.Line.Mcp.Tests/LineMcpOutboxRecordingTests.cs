using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Ozakboy.Line.Mcp.Tests.TestSupport;
using Ozakboy.Line.Tests.TestSupport;
using static Ozakboy.Line.Mcp.Tests.TestSupport.OutboxTestKit;

namespace Ozakboy.Line.Mcp.Tests;

/// <summary>
/// 核准送出之後「怎麼記錄」的行為:送出時間、收尾時發現項目不對勁、store 能力不足時的警告。
/// How an approval is recorded after the send: the send time, finding the item changed at the end, and the warning
/// for a store without the atomic interface.
/// </summary>
[TestClass]
public sealed class LineMcpOutboxRecordingTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    [TestMethod]
    public async Task SentAt_IsTakenAfterTheSendFinishes_NotAtClaimTime()
    {
        var clock = new FakeTimeProvider(Start);
        var store = new InMemoryLineMcpOutboxStore();
        var messaging = new FakeLineMessagingClient();
        var gate = PushGateHandle.Install(messaging);
        var service = NewService(store, messaging, clock);
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));

        var approve = service.ApproveAndSendAsync(added.Id);
        await gate.Entered.Task.WaitAsync(Patience);
        clock.Advance(TimeSpan.FromMinutes(3));
        gate.Release.SetResult();
        var item = (await approve.WaitAsync(Patience)).GetValueOrThrow();

        Assert.AreEqual(Start, item.DecidedAt, "DecidedAt 是佔用的時間。");
        Assert.AreEqual(Start.AddMinutes(3), item.SentAt, "SentAt 是送出完成的時間,不是佔用的時間。");
    }

    [TestMethod]
    public async Task SentAt_NonAtomicStore_IsAlsoTakenAfterTheSend()
    {
        var clock = new FakeTimeProvider(Start);
        var store = new NonAtomicOutboxStore();
        var messaging = new FakeLineMessagingClient();
        var gate = PushGateHandle.Install(messaging);
        var service = NewService(store, messaging, clock);
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));

        var approve = service.ApproveAndSendAsync(added.Id);
        await gate.Entered.Task.WaitAsync(Patience);
        clock.Advance(TimeSpan.FromMinutes(3));
        gate.Release.SetResult();
        var item = (await approve.WaitAsync(Patience)).GetValueOrThrow();

        Assert.AreEqual(Start, item.DecidedAt);
        Assert.AreEqual(Start.AddMinutes(3), item.SentAt);
    }

    [TestMethod]
    public async Task ItemRemovedWhileSending_IsNotFoundMentioningSentButNotRecorded_AndLogsAWarning()
    {
        var logger = new RecordingLogger();
        var store = new InMemoryLineMcpOutboxStore();
        var messaging = new FakeLineMessagingClient();
        var gate = PushGateHandle.Install(messaging);
        var service = NewService(store, messaging, logger: logger);
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));

        var approve = service.ApproveAndSendAsync(added.Id);
        await gate.Entered.Task.WaitAsync(Patience);
        await store.UpdateManyAsync<bool>(items =>
        {
            items.Clear();
            return (true, true);
        });
        gate.Release.SetResult();
        var result = await approve.WaitAsync(Patience);

        Assert.IsTrue(result.IsFailure);
        Assert.AreEqual(LineErrorCodes.McpOutboxNotFound, result.Error!.Code);
        StringAssert.Contains(result.Error.Message, "已送出但無法記錄");
        StringAssert.Contains(result.Error.Message, "sent but could not be recorded");
        Assert.AreEqual(1, messaging.Pushes.Count, "訊息確實送出了。");

        var warning = logger.Entries.Single(entry => entry.EventId.Id == 5115);
        Assert.AreEqual(LogLevel.Warning, warning.Level);
        StringAssert.Contains(warning.Message, added.Id);
        Assert.IsFalse(warning.Message.Contains(OtherUserId, StringComparison.Ordinal), "日誌不得含 userId。");
    }

    [TestMethod]
    public async Task ItemChangedWhileSending_KeepsItsStatus_AndLogsAWarning()
    {
        var logger = new RecordingLogger();
        var store = new InMemoryLineMcpOutboxStore();
        var messaging = new FakeLineMessagingClient();
        var gate = PushGateHandle.Install(messaging);
        var service = NewService(store, messaging, logger: logger);
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));

        var approve = service.ApproveAndSendAsync(added.Id);
        await gate.Entered.Task.WaitAsync(Patience);
        await store.UpdateManyAsync<bool>(items =>
        {
            items[0].Status = LineMcpOutboxStatus.Failed;
            items[0].Error = "宿主改的";
            return (true, true);
        });
        gate.Release.SetResult();
        var result = await approve.WaitAsync(Patience);

        Assert.IsTrue(result.IsSuccess, "項目還在,回它目前的樣子。");
        Assert.AreEqual(LineMcpOutboxStatus.Failed, result.GetValueOrThrow().Status);
        Assert.AreEqual("宿主改的", (await store.GetAsync(added.Id))!.Error, "收尾不得蓋掉宿主改過的狀態。");
        var warning = logger.Entries.Single(entry => entry.EventId.Id == 5115);
        Assert.AreEqual(LogLevel.Warning, warning.Level);
        StringAssert.Contains(warning.Message, "Failed");
    }

    [TestMethod]
    public async Task NormalApproval_LogsNoRecordingWarning()
    {
        var logger = new RecordingLogger();
        var store = new InMemoryLineMcpOutboxStore();
        var service = NewService(store, new FakeLineMessagingClient(), logger: logger);
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));

        await service.ApproveAndSendAsync(added.Id);

        Assert.IsFalse(logger.Entries.Any(entry => entry.EventId.Id == 5115));
    }

    [TestMethod]
    public void NonAtomicStore_LogsAWarning_OnceAtConstruction()
    {
        var logger = new RecordingLogger();

        _ = NewService(new NonAtomicOutboxStore(), new FakeLineMessagingClient(), logger: logger);

        var warning = logger.Entries.Single(entry => entry.EventId.Id == 5114);
        Assert.AreEqual(LogLevel.Warning, warning.Level);
        StringAssert.Contains(warning.Message, "ILineMcpOutboxAtomicStore");
    }

    [TestMethod]
    public void AtomicStore_LogsNoConstructionWarning()
    {
        var logger = new RecordingLogger();

        _ = NewService(new InMemoryLineMcpOutboxStore(), new FakeLineMessagingClient(), logger: logger);

        Assert.AreEqual(0, logger.Entries.Count);
    }
}
