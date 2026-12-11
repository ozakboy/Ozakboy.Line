using Microsoft.Extensions.Time.Testing;
using Ozakboy.Line.Mcp.Tests.TestSupport;
using Ozakboy.Line.Tests.TestSupport;
using static Ozakboy.Line.Mcp.Tests.TestSupport.OutboxTestKit;

namespace Ozakboy.Line.Mcp.Tests;

/// <summary>
/// 核准、取消與抹除並發時的行為,以及卡住的核准回收。
/// How approval, cancellation and erasure behave when they overlap, and reclaiming stuck approvals.
/// </summary>
[TestClass]
public sealed class LineMcpOutboxConcurrencyTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    [TestMethod]
    public async Task Redact_WaitsForAnInFlightApproval_ThenMasksTheRecord()
    {
        var (service, store, messaging, gate) = Create();
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId)));

        var approve = service.ApproveAndSendAsync(added.Id);
        await gate.Entered.Task.WaitAsync(Patience);
        var redact = service.RedactRecipientAsync(UserId);
        await Task.Delay(200);

        Assert.IsFalse(redact.IsCompleted, "核准已佔用、正在送出時,抹除必須等它做完才能回傳。");

        gate.Release.SetResult();
        var approved = await approve;
        var redacted = await redact;

        Assert.AreEqual(LineMcpOutboxStatus.Sent, approved.GetValueOrThrow().Status);
        Assert.AreEqual(1, messaging.Pushes.Count, "LINE 只收到一次送出。");
        Assert.AreEqual(UserId, messaging.Pushes[0].To, "送出發生在抹除之前,收件人是原本那個人。");
        Assert.AreEqual(Tally(0, 1, 0), redacted.GetValueOrThrow());
        var item = (await store.GetAsync(added.Id))!;
        Assert.AreEqual(LineMcpOutboxStatus.Sent, item.Status);
        Assert.IsFalse(item.PayloadJson.Contains(UserId, StringComparison.Ordinal), "送完之後歷史紀錄被遮蔽。");
    }

    [TestMethod]
    public async Task ApprovalArrivingWhileErasureWaits_QueuesBehindIt_AndNeverSendsToTheErasedUser()
    {
        var (service, store, messaging, gate) = Create();
        var first = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId)));
        var second = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId)));

        var approveFirst = service.ApproveAndSendAsync(first.Id);
        await gate.Entered.Task.WaitAsync(Patience);
        var redact = service.RedactRecipientAsync(UserId);
        var approveSecond = service.ApproveAndSendAsync(second.Id);
        await Task.Delay(200);

        Assert.IsFalse(redact.IsCompleted);
        Assert.AreEqual(1, messaging.Pushes.Count, "等待中的抹除之後到的核准要排在它後面、不能插隊:第二筆還沒進到送出。");

        gate.Release.SetResult();
        await approveFirst;
        await redact;
        var secondResult = await approveSecond;

        Assert.IsTrue(secondResult.IsFailure, "第二筆在抹除時已被取消,核准要失敗。");
        Assert.AreEqual(LineErrorCodes.McpOutboxInvalidStatus, secondResult.Error!.Code);
        Assert.AreEqual(1, messaging.Pushes.Count, "抹除完成之後不得再以原收件人送出。");
        Assert.AreEqual(LineMcpOutboxStatus.Canceled, (await store.GetAsync(second.Id))!.Status);
    }

    [TestMethod]
    public async Task Approve_AfterErasureCancelledIt_IsInvalidStatus_AndSendsNothing()
    {
        var (service, store, messaging, _) = Create();
        messaging.PushGate = null;
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId)));

        await service.RedactRecipientAsync(UserId);
        var result = await service.ApproveAndSendAsync(added.Id);

        Assert.IsTrue(result.IsFailure);
        Assert.AreEqual(LineErrorCodes.McpOutboxInvalidStatus, result.Error!.Code);
        Assert.AreEqual(0, messaging.Pushes.Count);
    }

    [TestMethod]
    public async Task TwoConcurrentApprovals_SendOnlyOnce()
    {
        var store = new RacingOutboxStore();
        var messaging = new FakeLineMessagingClient();
        var service = NewService(store, messaging);
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));

        var results = await Task.WhenAll(
            Task.Run(() => service.ApproveAndSendAsync(added.Id)),
            Task.Run(() => service.ApproveAndSendAsync(added.Id)));

        Assert.AreEqual(1, results.Count(result => result.IsSuccess), "兩次並發核准只能有一次成功。");
        var loser = results.Single(result => result.IsFailure);
        Assert.AreEqual(LineErrorCodes.McpOutboxInvalidStatus, loser.Error!.Code);
        Assert.AreEqual(1, messaging.Pushes.Count, "同一則訊息不得送兩次。");
    }

    [TestMethod]
    public async Task SecondApproval_WhileFirstIsSending_FailsImmediately()
    {
        var (service, store, messaging, gate) = Create();
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));

        var first = service.ApproveAndSendAsync(added.Id);
        await gate.Entered.Task.WaitAsync(Patience);
        var second = await service.ApproveAndSendAsync(added.Id).WaitAsync(Patience);

        Assert.AreEqual(LineErrorCodes.McpOutboxInvalidStatus, second.Error!.Code);
        Assert.AreEqual(LineMcpOutboxStatus.Approved, (await store.GetAsync(added.Id))!.Status, "第一次送出中,狀態是已核准。");

        gate.Release.SetResult();
        Assert.AreEqual(LineMcpOutboxStatus.Sent, (await first).GetValueOrThrow().Status);
        Assert.AreEqual(1, messaging.Pushes.Count);
    }

    [TestMethod]
    public async Task ApproveAndCancel_Race_ExactlyOneWins_AndCancelIsNeverOverwrittenBySent()
    {
        var store = new RacingOutboxStore();
        var messaging = new FakeLineMessagingClient();
        var service = NewService(store, messaging);
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));

        // 先讓取消出發。若它(錯誤地)用「讀出、檢查、寫回」的做法,會卡在 store 的讀取上、手上握著過期的「待審」;
        // 正確的實作走原子操作、不讀取,這裡會等到逾時就略過,取消已經先做完。
        // Cancel goes first. If it (wrongly) read, checked and wrote back, it would sit in the store's read holding a
        // stale "pending"; a correct one goes through the atomic operation, never reads, and has already finished by
        // the time this wait times out.
        var cancel = Task.Run(() => service.CancelAsync(added.Id));
        await Task.WhenAny(store.FirstGetArrived, Task.Delay(300));
        var approved = await service.ApproveAndSendAsync(added.Id);
        store.ReleaseGets();
        var canceled = await cancel;

        Assert.AreEqual(1, new[] { approved.IsSuccess, canceled.IsSuccess }.Count(success => success), "核准與取消只有一邊能贏。");
        var final = (await store.GetAsync(added.Id))!;
        if (canceled.IsSuccess)
        {
            Assert.AreEqual(LineMcpOutboxStatus.Canceled, final.Status);
            Assert.AreEqual(0, messaging.Pushes.Count, "取消贏了就一則都不能送。");
        }
        else
        {
            Assert.AreEqual(LineMcpOutboxStatus.Sent, final.Status);
            Assert.AreEqual(1, messaging.Pushes.Count);
        }
    }

    [TestMethod]
    public async Task Cancel_WhileApprovalIsSending_IsRefused_AndSentSticks()
    {
        var (service, store, _, gate) = Create();
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));

        var approve = service.ApproveAndSendAsync(added.Id);
        await gate.Entered.Task.WaitAsync(Patience);
        var cancel = await service.CancelAsync(added.Id);

        Assert.AreEqual(LineErrorCodes.McpOutboxInvalidStatus, cancel.Error!.Code);

        gate.Release.SetResult();
        await approve;
        Assert.AreEqual(LineMcpOutboxStatus.Sent, (await store.GetAsync(added.Id))!.Status);
    }

    [TestMethod]
    public async Task FinishingAnApproval_TouchesOnlyTheStatusFields()
    {
        var (service, store, _, gate) = Create();
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));

        var approve = service.ApproveAndSendAsync(added.Id);
        await gate.Entered.Task.WaitAsync(Patience);

        // 送出途中,宿主另外改了摘要與內容(例如自己的後台編輯):核准的收尾不得把它們蓋回舊值。
        // While it is sending, the host edits the summary and payload elsewhere; finishing the approval must not
        // write the old values back over them.
        var edited = PushPayload(OtherUserId).Replace("嗨", "已改過", StringComparison.Ordinal);
        await ((ILineMcpOutboxAtomicStore)store).UpdateManyAsync<bool>(
            items =>
            {
                items[0].Summary = "宿主改過";
                items[0].PayloadJson = edited;
                return (true, true);
            });

        gate.Release.SetResult();
        var result = await approve;

        var item = (await store.GetAsync(added.Id))!;
        Assert.AreEqual(LineMcpOutboxStatus.Sent, item.Status);
        Assert.AreEqual("宿主改過", item.Summary);
        Assert.AreEqual(edited, item.PayloadJson);
        Assert.AreEqual("宿主改過", result.GetValueOrThrow().Summary);
        Assert.IsNotNull(item.SentAt);
    }

    [TestMethod]
    public async Task StuckApproval_IsFailedAfterTimeout_NeverReturnedToPending()
    {
        var clock = new FakeTimeProvider(Start);
        var store = new InMemoryLineMcpOutboxStore();
        var service = NewService(store, new FakeLineMessagingClient(), clock);
        var decided = Start.AddMinutes(-30);
        var stuck = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId), LineMcpOutboxStatus.Approved, decidedAt: decided));
        var pending = await store.AddAsync(NewItem(LineMcpOutboxKind.Broadcast, $$"""{"messages":{{Messages}}}"""));

        // 回收只在核准的入口做。
        await service.ApproveAndSendAsync(pending.Id);

        var item = (await store.GetAsync(stuck.Id))!;
        Assert.AreEqual(LineMcpOutboxStatus.Failed, item.Status, "卡住的核准只能轉失敗,回到待審會重送。");
        Assert.AreEqual(LineMcpOutboxErrors.Interrupted, item.Error);
        StringAssert.Contains(item.Error, "送出中斷");
        StringAssert.Contains(item.Error, "Sending interrupted");
        Assert.AreEqual(decided, item.DecidedAt);
    }

    [TestMethod]
    public async Task Redact_DoesNotReclaimStuckApprovals_OnlyApproveDoes()
    {
        var store = new InMemoryLineMcpOutboxStore();
        var service = NewService(store, new FakeLineMessagingClient(), new FakeTimeProvider(Start));
        var stuck = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId), LineMcpOutboxStatus.Approved, decidedAt: Start.AddMinutes(-30)));
        var target = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId)));

        var result = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(Tally(1, 1, 0), result.GetValueOrThrow(), "統計只算被抹除的那位,卡住的項目不算。");
        var item = (await store.GetAsync(stuck.Id))!;
        Assert.AreEqual(LineMcpOutboxStatus.Approved, item.Status, "抹除不做卡住回收,項目維持已核准。");
        Assert.IsNull(item.Error);
        Assert.AreEqual(LineMcpOutboxStatus.Canceled, (await store.GetAsync(target.Id))!.Status);
    }

    [TestMethod]
    public async Task Redact_UnknownUser_WithStuckApproval_IsAllZero_AndDoesNotWriteTheFile()
    {
        using var directory = new TempDirectory();
        var path = Path.Combine(directory.Path, "outbox.json");
        using var store = new JsonFileLineMcpOutboxStore(path);
        var service = NewService(store, new FakeLineMessagingClient(), new FakeTimeProvider(Start));
        var stuck = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId), LineMcpOutboxStatus.Approved, decidedAt: Start.AddMinutes(-30)));

        var stamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, stamp);
        var before = await File.ReadAllBytesAsync(path);

        var result = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(Tally(0, 0, 0), result.GetValueOrThrow());
        Assert.AreEqual(stamp, File.GetLastWriteTimeUtc(path), "查無此人且有卡住項目時,仍不得寫檔。");
        CollectionAssert.AreEqual(before, await File.ReadAllBytesAsync(path));
        Assert.AreEqual(LineMcpOutboxStatus.Approved, (await store.GetAsync(stuck.Id))!.Status);
    }

    [TestMethod]
    public async Task StuckApproval_WithoutDecidedAt_FallsBackToCreatedAt()
    {
        var store = new InMemoryLineMcpOutboxStore();
        var service = NewService(store, new FakeLineMessagingClient(), new FakeTimeProvider(Start));
        var old = NewItem(LineMcpOutboxKind.Broadcast, "{}", LineMcpOutboxStatus.Approved);
        old.CreatedAt = Start.AddMinutes(-30);
        var oldAdded = await store.AddAsync(old);
        var fresh = NewItem(LineMcpOutboxKind.Broadcast, "{}", LineMcpOutboxStatus.Approved);
        fresh.CreatedAt = Start.AddMinutes(-5);
        var freshAdded = await store.AddAsync(fresh);
        var pending = await store.AddAsync(NewItem(LineMcpOutboxKind.Broadcast, $$"""{"messages":{{Messages}}}"""));

        await service.ApproveAndSendAsync(pending.Id);

        Assert.AreEqual(LineMcpOutboxStatus.Failed, (await store.GetAsync(oldAdded.Id))!.Status, "沒有 DecidedAt 的已核准項目改看 CreatedAt,才不會永遠不被回收。");
        Assert.AreEqual(LineMcpOutboxStatus.Approved, (await store.GetAsync(freshAdded.Id))!.Status, "CreatedAt 還沒過逾時門檻就不回收。");
    }

    [TestMethod]
    public async Task StuckApproval_Boundary_ExactlyTenMinutesIsKept_OneMillisecondMoreIsReclaimed()
    {
        var clock = new FakeTimeProvider(Start);
        var store = new InMemoryLineMcpOutboxStore();
        var service = NewService(store, new FakeLineMessagingClient(), clock);
        var nine = await store.AddAsync(NewItem(LineMcpOutboxKind.Broadcast, "{}", LineMcpOutboxStatus.Approved, decidedAt: Start.AddMinutes(-9)));
        var exactlyTen = await store.AddAsync(NewItem(LineMcpOutboxKind.Broadcast, "{}", LineMcpOutboxStatus.Approved, decidedAt: Start.AddMinutes(-10)));
        var over = await store.AddAsync(NewItem(LineMcpOutboxKind.Broadcast, "{}", LineMcpOutboxStatus.Approved, decidedAt: Start.AddMinutes(-10).AddMilliseconds(-1)));
        var pending = await store.AddAsync(NewItem(LineMcpOutboxKind.Broadcast, $$"""{"messages":{{Messages}}}"""));

        await service.ApproveAndSendAsync(pending.Id);

        Assert.AreEqual(LineMcpOutboxStatus.Approved, (await store.GetAsync(nine.Id))!.Status);
        Assert.AreEqual(LineMcpOutboxStatus.Approved, (await store.GetAsync(exactlyTen.Id))!.Status, "剛好 10 分鐘還不回收。");
        Assert.AreEqual(LineMcpOutboxStatus.Failed, (await store.GetAsync(over.Id))!.Status);
    }

    [TestMethod]
    public async Task ApproveAnotherItem_AlsoReclaimsStuckApprovals()
    {
        var clock = new FakeTimeProvider(Start);
        var store = new InMemoryLineMcpOutboxStore();
        var service = NewService(store, new FakeLineMessagingClient(), clock);
        var stuck = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId), LineMcpOutboxStatus.Approved, decidedAt: Start.AddMinutes(-11)));
        var pending = await store.AddAsync(NewItem(LineMcpOutboxKind.Broadcast, $$"""{"messages":{{Messages}}}"""));

        await service.ApproveAndSendAsync(pending.Id);

        Assert.AreEqual(LineMcpOutboxStatus.Failed, (await store.GetAsync(stuck.Id))!.Status);
        Assert.AreEqual(LineMcpOutboxStatus.Sent, (await store.GetAsync(pending.Id))!.Status);
    }

    [TestMethod]
    public async Task InFlightApproval_IsNotReclaimed_EvenPastTheTimeout()
    {
        var clock = new FakeTimeProvider(Start);
        var store = new InMemoryLineMcpOutboxStore();
        var messaging = new FakeLineMessagingClient();
        var gate = InstallGate(messaging);
        var service = NewService(store, messaging, clock);
        var slow = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));
        var other = await store.AddAsync(NewItem(LineMcpOutboxKind.Broadcast, $$"""{"messages":{{Messages}}}"""));

        var approveSlow = service.ApproveAndSendAsync(slow.Id);
        await gate.Entered.Task.WaitAsync(Patience);
        clock.Advance(TimeSpan.FromMinutes(11));

        // 另一筆核准會掃描卡住的項目,但送出中的那筆是「進行中」,不是「卡住」。
        // Another approval scans for stuck items, but the one mid-send is "in flight", not "stuck".
        await service.ApproveAndSendAsync(other.Id);
        Assert.AreEqual(LineMcpOutboxStatus.Approved, (await store.GetAsync(slow.Id))!.Status, "進行中的核准不得被回收。");

        gate.Release.SetResult();
        var result = await approveSlow;

        Assert.AreEqual(LineMcpOutboxStatus.Sent, result.GetValueOrThrow().Status);
        Assert.AreEqual(LineMcpOutboxStatus.Sent, (await store.GetAsync(slow.Id))!.Status);
    }

    [TestMethod]
    public async Task FileStore_ApprovalsAndErasureTogether_LeaveAConsistentFile()
    {
        using var directory = new TempDirectory();
        var path = Path.Combine(directory.Path, "outbox.json");
        using var store = new JsonFileLineMcpOutboxStore(path);
        var messaging = new FakeLineMessagingClient();
        var service = NewService(store, messaging);

        var ids = new List<string>();
        for (var index = 0; index < 20; index++)
        {
            var to = index == 7 ? UserId : $"U{index:D32}";
            ids.Add((await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(to)))).Id);
        }

        var tasks = ids.Select(id => Task.Run(() => service.ApproveAndSendAsync(id))).ToList();
        var redact = Task.Run(() => service.RedactRecipientAsync(UserId));
        await Task.WhenAll(tasks);
        await redact;

        var items = await store.ListAsync(limit: 100);
        Assert.AreEqual(20, items.Count);
        Assert.IsFalse(items.Any(item => item.Status == LineMcpOutboxStatus.Approved), "沒有項目停在已核准。");
        Assert.AreEqual(items.Count(item => item.Status == LineMcpOutboxStatus.Sent), messaging.Pushes.Count, "送出的筆數與已送狀態一致。");

        var erased = items.Single(item => item.Id == ids[7]);
        var sentToErased = messaging.Pushes.Any(push => push.To == UserId);
        Assert.AreEqual(sentToErased ? LineMcpOutboxStatus.Sent : LineMcpOutboxStatus.Canceled, erased.Status, "要嘛送出之後被遮蔽,要嘛在送出前被取消,不能兩者皆非。");
        Assert.IsFalse((await File.ReadAllTextAsync(path)).Contains(UserId, StringComparison.Ordinal));
    }

    private static (ILineMcpOutboxService Service, ILineMcpOutboxStore Store, FakeLineMessagingClient Messaging, PushGateHandle Gate) Create()
    {
        var store = new InMemoryLineMcpOutboxStore();
        var messaging = new FakeLineMessagingClient();
        var gate = InstallGate(messaging);
        return (NewService(store, messaging), store, messaging, gate);
    }

    private static PushGateHandle InstallGate(FakeLineMessagingClient messaging) => PushGateHandle.Install(messaging);
}
