using Microsoft.Extensions.Time.Testing;
using Ozakboy.Core.Abstractions;
using Ozakboy.Http;
using Ozakboy.Line.Mcp.Tests.TestSupport;
using Ozakboy.Line.Tests.TestSupport;
using static Ozakboy.Line.Mcp.Tests.TestSupport.OutboxTestKit;

namespace Ozakboy.Line.Mcp.Tests;

/// <summary>
/// 核准失敗的分類(0.6.2)端到端:錯誤代碼與狀態碼寫進項目、判斷結果正確、例外路徑當場記錄再重擲。
/// End-to-end tests of approval-failure classification (0.6.2): the code and status land on the item, the
/// decision is right, and the exception path records on the spot and then rethrows.
/// </summary>
[TestClass]
public sealed class LineMcpOutboxFailureFlowTests
{
    private const string InterruptedCode = "line.mcp.outbox_send_interrupted";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private static Error LineRejected(long status) =>
        Error.Internal("line.api.error", "LINE 拒絕。LINE refused.").WithData(HttpErrorDataKeys.StatusCode, status);

    private static async Task<(LineMcpOutboxService Service, ILineMcpOutboxStore Store, FakeLineMessagingClient Messaging, string Id)> ArrangeAsync(
        ILineMcpOutboxStore? store = null,
        RecordingLogger? logger = null,
        LineMcpOutboxKind kind = LineMcpOutboxKind.Push,
        string? payload = null)
    {
        store ??= new InMemoryLineMcpOutboxStore();
        var messaging = new FakeLineMessagingClient();
        var service = NewService(store, messaging, logger: logger);
        var added = await store.AddAsync(NewItem(kind, payload ?? PushPayload(OtherUserId)));
        return (service, store, messaging, added.Id);
    }

    // ---------- 送出失敗:代碼與狀態碼 ----------

    [TestMethod]
    public async Task LineRefusesWith400_ItemKeepsCodeAndStatus_AndIsDefinitelyNotSent()
    {
        var (service, store, messaging, id) = await ArrangeAsync();
        messaging.SendFailure = LineRejected(400);

        var result = await service.ApproveAndSendAsync(id);

        var item = result.GetValueOrThrow();
        Assert.AreEqual(LineMcpOutboxStatus.Failed, item.Status);
        Assert.AreEqual("line.api.error", item.ErrorCode);
        Assert.AreEqual(400, item.HttpStatus);
        Assert.IsNotNull(item.Error);
        Assert.IsTrue(LineMcpOutboxFailure.IsDefinitelyNotSent(item));
        Assert.IsTrue(LineMcpOutboxFailure.IsDefinitelyNotSent(result));

        var stored = (await store.GetAsync(id))!;
        Assert.AreEqual("line.api.error", stored.ErrorCode);
        Assert.AreEqual(400, stored.HttpStatus);
    }

    [TestMethod]
    [DataRow(408L)]
    [DataRow(429L)]
    [DataRow(500L)]
    [DataRow(503L)]
    public async Task LineAnswersUnknownStatus_IsNotDefinitelyNotSent(long status)
    {
        var (service, _, messaging, id) = await ArrangeAsync();
        messaging.SendFailure = LineRejected(status);

        var result = await service.ApproveAndSendAsync(id);

        Assert.AreEqual((int)status, result.GetValueOrThrow().HttpStatus);
        Assert.IsFalse(LineMcpOutboxFailure.IsDefinitelyNotSent(result));
    }

    [TestMethod]
    public async Task NetworkError_HasNoStatus_AndIsNotDefinitelyNotSent()
    {
        var (service, _, messaging, id) = await ArrangeAsync();
        messaging.SendFailure = Error.Network("http.network", "連不上。Unreachable.");

        var result = await service.ApproveAndSendAsync(id);

        var item = result.GetValueOrThrow();
        Assert.AreEqual("http.network", item.ErrorCode);
        Assert.IsNull(item.HttpStatus);
        Assert.IsFalse(LineMcpOutboxFailure.IsDefinitelyNotSent(result));
    }

    [TestMethod]
    public async Task BrokenPayloadJson_FailsLocally_AndIsDefinitelyNotSent()
    {
        var (service, _, messaging, id) = await ArrangeAsync(payload: "{ not json");

        var result = await service.ApproveAndSendAsync(id);

        var item = result.GetValueOrThrow();
        Assert.AreEqual(LineMcpOutboxStatus.Failed, item.Status);
        Assert.AreEqual("line.validation.invalid_json", item.ErrorCode);
        Assert.IsNull(item.HttpStatus);
        Assert.AreEqual(0, messaging.Pushes.Count);
        Assert.IsTrue(LineMcpOutboxFailure.IsDefinitelyNotSent(result));
    }

    [TestMethod]
    public async Task Success_LeavesTheFailureFieldsNull()
    {
        var (service, _, _, id) = await ArrangeAsync();

        var item = (await service.ApproveAndSendAsync(id)).GetValueOrThrow();

        Assert.AreEqual(LineMcpOutboxStatus.Sent, item.Status);
        Assert.IsNull(item.ErrorCode);
        Assert.IsNull(item.HttpStatus);
        Assert.IsNull(item.Error);
    }

    [TestMethod]
    public async Task RejectedAndCanceled_LeaveTheFailureFieldsNull_AndAreDefinitelyNotSent()
    {
        var store = new InMemoryLineMcpOutboxStore();
        var service = NewService(store, new FakeLineMessagingClient());
        var a = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));
        var b = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));

        var rejected = (await service.RejectAsync(a.Id, "不要")).GetValueOrThrow();
        var canceled = (await service.CancelAsync(b.Id)).GetValueOrThrow();

        Assert.IsNull(rejected.ErrorCode);
        Assert.IsNull(rejected.HttpStatus);
        Assert.IsNull(canceled.ErrorCode);
        Assert.IsTrue(LineMcpOutboxFailure.IsDefinitelyNotSent(rejected));
        Assert.IsTrue(LineMcpOutboxFailure.IsDefinitelyNotSent(canceled));
    }

    [TestMethod]
    public async Task NotFoundAfterSend_CarriesTheFlag_AndIsNotDefinitelyNotSent()
    {
        var store = new InMemoryLineMcpOutboxStore();
        var messaging = new FakeLineMessagingClient();
        var gate = PushGateHandle.Install(messaging);
        var service = NewService(store, messaging);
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
        Assert.AreEqual(LineErrorCodes.McpOutboxNotFound, result.Error!.Code, "代碼維持不變。");
        Assert.IsTrue(result.Error.TryGetBoolean(LineMcpOutboxErrorDataKeys.SentButNotRecorded, out var flag));
        Assert.IsTrue(flag);
        Assert.IsFalse(LineMcpOutboxFailure.IsDefinitelyNotSent(result));
    }

    [TestMethod]
    public async Task UnknownItem_IsPlainNotFound_AndDefinitelyNotSent()
    {
        var (service, _, _, _) = await ArrangeAsync();

        var result = await service.ApproveAndSendAsync("no-such-id");

        Assert.IsTrue(result.IsFailure);
        Assert.IsFalse(result.Error!.TryGetBoolean(LineMcpOutboxErrorDataKeys.SentButNotRecorded, out _));
        Assert.IsTrue(LineMcpOutboxFailure.IsDefinitelyNotSent(result));
    }

    // ---------- 例外路徑:當場記 Failed 再重擲 ----------

    [TestMethod]
    public async Task Atomic_SendThrows_RecordsInterruptedOnTheSpot_AndRethrows()
    {
        var (service, store, messaging, id) = await ArrangeAsync();
        messaging.PushGate = () => throw new InvalidOperationException("送出炸了");

        var thrown = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => service.ApproveAndSendAsync(id));

        Assert.AreEqual("送出炸了", thrown.Message);
        AssertInterrupted((await store.GetAsync(id))!);
    }

    [TestMethod]
    public async Task Legacy_SendThrows_RecordsInterruptedOnTheSpot_AndRethrows()
    {
        var (service, store, messaging, id) = await ArrangeAsync(new NonAtomicOutboxStore());
        messaging.PushGate = () => throw new InvalidOperationException("送出炸了");

        var thrown = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => service.ApproveAndSendAsync(id));

        Assert.AreEqual("送出炸了", thrown.Message);
        AssertInterrupted((await store.GetAsync(id))!);
    }

    [TestMethod]
    public async Task Atomic_Cancellation_RecordsInterrupted_AndRethrowsCancellation()
    {
        var (service, store, messaging, id) = await ArrangeAsync();
        var gate = PushGateHandle.Install(messaging);
        using var cts = new CancellationTokenSource();

        var approve = service.ApproveAndSendAsync(id, cts.Token);
        await gate.Entered.Task.WaitAsync(Patience);
        await cts.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => approve.WaitAsync(Patience));
        AssertInterrupted((await store.GetAsync(id))!);
    }

    [TestMethod]
    public async Task Legacy_Cancellation_RecordsInterrupted_AndRethrowsCancellation()
    {
        var (service, store, messaging, id) = await ArrangeAsync(new NonAtomicOutboxStore());
        var gate = PushGateHandle.Install(messaging);
        using var cts = new CancellationTokenSource();

        var approve = service.ApproveAndSendAsync(id, cts.Token);
        await gate.Entered.Task.WaitAsync(Patience);
        await cts.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => approve.WaitAsync(Patience));
        AssertInterrupted((await store.GetAsync(id))!);
    }

    [TestMethod]
    public async Task Atomic_SendThrowsAndRecordingFails_StillRethrowsTheOriginal_AndLogsOneWarningWithoutUserId()
    {
        var logger = new RecordingLogger();
        var store = new FaultyOutboxStore { FailUpdateManyFromCall = 2 };
        var (service, _, messaging, id) = await ArrangeAsync(store, logger);
        messaging.PushGate = () => throw new InvalidOperationException("送出炸了");

        var thrown = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => service.ApproveAndSendAsync(id));

        Assert.AreEqual("送出炸了", thrown.Message, "要擲的是送出的原例外,不是記錄的例外。");
        var warnings = logger.Entries.Where(e => e.Level == Microsoft.Extensions.Logging.LogLevel.Warning && e.EventId.Id == 5116).ToList();
        Assert.AreEqual(1, warnings.Count);
        StringAssert.Contains(warnings[0].Message, id);
        Assert.IsFalse(warnings[0].Message.Contains(OtherUserId, StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task Legacy_SendThrowsAndRecordingFails_StillRethrowsTheOriginal()
    {
        var logger = new RecordingLogger();
        var store = new FaultyNonAtomicOutboxStore();
        var (service, _, messaging, id) = await ArrangeAsync(store, logger);
        store.FailUpdate = true;
        messaging.PushGate = () => throw new InvalidOperationException("送出炸了");

        var thrown = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => service.ApproveAndSendAsync(id));

        Assert.AreEqual("送出炸了", thrown.Message);
        Assert.AreEqual(1, logger.Entries.Count(e => e.EventId.Id == 5116));
    }

    [TestMethod]
    public async Task AfterAnInterruptedSend_TheItemCannotBeApprovedAgain()
    {
        var (service, _, messaging, id) = await ArrangeAsync();
        messaging.PushGate = () => throw new InvalidOperationException("送出炸了");
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => service.ApproveAndSendAsync(id));
        messaging.PushGate = null;

        var again = await service.ApproveAndSendAsync(id);

        Assert.IsTrue(again.IsFailure);
        Assert.AreEqual(LineErrorCodes.McpOutboxInvalidStatus, again.Error!.Code);
    }

    // ---------- 回收卡住的項目 ----------

    [TestMethod]
    public async Task ReclaimedStuckApproval_GetsTheInterruptedCode()
    {
        var clock = new FakeTimeProvider(Start);
        var store = new InMemoryLineMcpOutboxStore();
        var service = NewService(store, new FakeLineMessagingClient(), clock);
        var stuck = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId), LineMcpOutboxStatus.Approved, decidedAt: Start.AddMinutes(-30)));
        var pending = await store.AddAsync(NewItem(LineMcpOutboxKind.Broadcast, $$"""{"messages":{{Messages}}}"""));

        await service.ApproveAndSendAsync(pending.Id);

        var item = (await store.GetAsync(stuck.Id))!;
        Assert.AreEqual(LineMcpOutboxStatus.Failed, item.Status);
        Assert.AreEqual(InterruptedCode, item.ErrorCode);
        Assert.IsNull(item.HttpStatus);
        Assert.IsFalse(LineMcpOutboxFailure.IsDefinitelyNotSent(item));
    }

    // ---------- 抹除 ----------

    [TestMethod]
    public async Task Redact_KeepsErrorCodeAndHttpStatus_ButMasksTheErrorText()
    {
        var store = new InMemoryLineMcpOutboxStore();
        var service = NewService(store, new FakeLineMessagingClient());
        var added = await store.AddAsync(new LineMcpOutboxItem
        {
            Kind = LineMcpOutboxKind.Push,
            PayloadJson = PushPayload(UserId),
            Summary = "給某人",
            Status = LineMcpOutboxStatus.Failed,
            CreatedAt = Start,
            Error = $"LINE 拒絕了 {UserId}",
            ErrorCode = "line.api.error",
            HttpStatus = 400,
        });

        var result = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(1, result.GetValueOrThrow().RedactedCount);
        var item = (await store.GetAsync(added.Id))!;
        Assert.AreEqual("line.api.error", item.ErrorCode);
        Assert.AreEqual(400, item.HttpStatus);
        Assert.IsFalse(item.Error!.Contains(UserId, StringComparison.Ordinal));
        StringAssert.Contains(item.Error, "redacted");
        Assert.AreEqual(LineMcpOutboxStatus.Failed, item.Status);
    }

    // ---------- JSON 相容 ----------

    [TestMethod]
    public async Task OldJsonFile_WithoutNewKeys_LoadsAsNull_AndFailedItemIsNotDefinitelyNotSent()
    {
        using var directory = new TempDirectory();
        var path = Path.Combine(directory.Path, "outbox.json");
        const string old = """
            [{"id":"old1","kind":0,"payloadJson":"{}","summary":"舊項目","status":3,"createdAt":"2026-12-01T00:00:00+00:00","error":"舊的失敗","source":"mcp"}]
            """;
        await File.WriteAllTextAsync(path, old);
        using var store = new JsonFileLineMcpOutboxStore(path);

        var item = (await store.GetAsync("old1"))!;

        Assert.AreEqual(LineMcpOutboxStatus.Failed, item.Status);
        Assert.IsNull(item.ErrorCode);
        Assert.IsNull(item.HttpStatus);
        Assert.IsFalse(LineMcpOutboxFailure.IsDefinitelyNotSent(item));
    }

    [TestMethod]
    public async Task NewFields_ArePersisted_AndNullKeysAreNotWritten()
    {
        using var directory = new TempDirectory();
        var path = Path.Combine(directory.Path, "outbox.json");
        string failedId;
        string sentId;
        using (var store = new JsonFileLineMcpOutboxStore(path))
        {
            var failed = NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId), LineMcpOutboxStatus.Failed, error: "x");
            failed.ErrorCode = "line.api.error";
            failed.HttpStatus = 429;
            failedId = (await store.AddAsync(failed)).Id;
            sentId = (await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId), LineMcpOutboxStatus.Sent))).Id;
        }

        var text = await File.ReadAllTextAsync(path);
        Assert.AreEqual(1, CountOccurrences(text, "\"errorCode\""), "只有失敗的那筆寫出 errorCode;null 不寫鍵。");
        Assert.AreEqual(1, CountOccurrences(text, "\"httpStatus\""));

        using var reopened = new JsonFileLineMcpOutboxStore(path);
        var failedBack = (await reopened.GetAsync(failedId))!;
        Assert.AreEqual("line.api.error", failedBack.ErrorCode);
        Assert.AreEqual(429, failedBack.HttpStatus);
        var sentBack = (await reopened.GetAsync(sentId))!;
        Assert.IsNull(sentBack.ErrorCode);
        Assert.IsNull(sentBack.HttpStatus);
    }

    // ---------- Direct 模式 ----------

    [TestMethod]
    public async Task DirectSend_LineRefuses_RecordsCodeAndStatus()
    {
        var (tools, messaging, outbox) = CreateSendTools();
        messaging.SendFailure = LineRejected(400);

        await tools.SendPushAsync(OtherUserId, "嗨");

        var item = (await outbox.ListAsync()).Single();
        Assert.AreEqual(LineMcpOutboxStatus.Failed, item.Status);
        Assert.AreEqual("line.api.error", item.ErrorCode);
        Assert.AreEqual(400, item.HttpStatus);
        Assert.IsTrue(LineMcpOutboxFailure.IsDefinitelyNotSent(item));
    }

    [TestMethod]
    public async Task DirectSend_Throws_WritesAnInterruptedRecord_AndRethrows()
    {
        var (tools, messaging, outbox) = CreateSendTools();
        messaging.PushGate = () => throw new InvalidOperationException("送出炸了");

        var thrown = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => tools.SendPushAsync(OtherUserId, "嗨"));

        Assert.AreEqual("送出炸了", thrown.Message);
        AssertInterrupted((await outbox.ListAsync()).Single());
    }

    [TestMethod]
    public async Task DirectSend_ThrowsAndRecordingFails_StillRethrowsTheOriginal()
    {
        var store = new FaultyOutboxStore { FailAdd = true };
        var messaging = new FakeLineMessagingClient { };
        var tools = new LineSendTools(messaging, store, Microsoft.Extensions.Options.Options.Create(new LineMcpOptions { SendMode = LineMcpSendMode.Direct }));
        messaging.PushGate = () => throw new InvalidOperationException("送出炸了");

        var thrown = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => tools.SendPushAsync(OtherUserId, "嗨"));

        Assert.AreEqual("送出炸了", thrown.Message);
    }

    [TestMethod]
    public async Task DirectLiff_Throws_WritesAnInterruptedRecord_AndRethrows()
    {
        var liff = new FakeLineLiffClient { ThrowOnCall = new InvalidOperationException("LIFF 炸了") };
        var outbox = new InMemoryLineMcpOutboxStore();
        var tools = new LineLiffTools(outbox, Microsoft.Extensions.Options.Options.Create(new LineMcpOptions { SendMode = LineMcpSendMode.Direct }), liff);

        var thrown = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => tools.DeleteLiffAppAsync("1234567890-AbCdEfGh"));

        Assert.AreEqual("LIFF 炸了", thrown.Message);
        AssertInterrupted((await outbox.ListAsync()).Single());
    }

    [TestMethod]
    public async Task DirectLiff_Failure_RecordsCode()
    {
        var liff = new FakeLineLiffClient { Failure = LineRejected(404) };
        var outbox = new InMemoryLineMcpOutboxStore();
        var tools = new LineLiffTools(outbox, Microsoft.Extensions.Options.Options.Create(new LineMcpOptions { SendMode = LineMcpSendMode.Direct }), liff);

        await tools.DeleteLiffAppAsync("1234567890-AbCdEfGh");

        var item = (await outbox.ListAsync()).Single();
        Assert.AreEqual("line.api.error", item.ErrorCode);
        Assert.AreEqual(404, item.HttpStatus);
        Assert.IsTrue(LineMcpOutboxFailure.IsDefinitelyNotSent(item));
    }

    // ---------- 工具 ----------

    private static void AssertInterrupted(LineMcpOutboxItem item)
    {
        Assert.AreEqual(LineMcpOutboxStatus.Failed, item.Status);
        Assert.AreEqual(InterruptedCode, item.ErrorCode);
        Assert.AreEqual(LineMcpOutboxErrors.Interrupted, item.Error);
        Assert.IsNull(item.HttpStatus);
        Assert.IsNull(item.SentAt);
        Assert.IsFalse(LineMcpOutboxFailure.IsDefinitelyNotSent(item), "中斷的項目永遠不算確定沒送。");
    }

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static (LineSendTools Tools, FakeLineMessagingClient Messaging, ILineMcpOutboxStore Outbox) CreateSendTools()
    {
        var messaging = new FakeLineMessagingClient();
        var outbox = new InMemoryLineMcpOutboxStore();
        var options = Microsoft.Extensions.Options.Options.Create(new LineMcpOptions { SendMode = LineMcpSendMode.Direct });
        return (new LineSendTools(messaging, outbox, options), messaging, outbox);
    }
}
