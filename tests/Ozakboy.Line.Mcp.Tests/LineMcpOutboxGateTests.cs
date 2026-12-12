using Microsoft.Extensions.Time.Testing;
using Ozakboy.Line.Mcp.Tests.TestSupport;
using Ozakboy.Line.Tests.TestSupport;
using static Ozakboy.Line.Mcp.Tests.TestSupport.OutboxTestKit;

namespace Ozakboy.Line.Mcp.Tests;

/// <summary>
/// 服務讀寫鎖的取消路徑,以及送出途中擲例外時鎖與「進行中」清單的收尾。鎖本身是內部型別,
/// 所以一律經由核准與抹除的行為來驗。
/// The service lock's cancellation paths, and how the lock and the in-flight list are wound up when a send throws
/// halfway. The lock itself is internal, so everything is checked through the behaviour of approving and erasing.
/// </summary>
[TestClass]
public sealed class LineMcpOutboxGateTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    [TestMethod]
    public async Task QueuedExclusive_Canceled_LetsTheSharedWaiterBehindItIn()
    {
        var (service, store, messaging, gate) = Create();
        var first = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));
        var second = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));

        var approveFirst = service.ApproveAndSendAsync(first.Id);
        await gate.Entered.Task.WaitAsync(Patience);

        // 抹除排在第一筆核准後面等獨佔鎖,第二筆核准又排在抹除後面。
        // The erasure queues behind the first approval waiting for the exclusive lock, and the second approval queues
        // behind the erasure.
        using var cancelRedact = new CancellationTokenSource();
        var redact = service.RedactRecipientAsync(UserId, cancelRedact.Token);
        var approveSecond = service.ApproveAndSendAsync(second.Id);
        await Task.Delay(200);
        Assert.AreEqual(1, messaging.Pushes.Count, "抹除排在前面時,第二筆核准還沒進到送出。");

        // 排隊中的獨佔者被取消:後面的共享者要被放行,不必等第一筆核准結束。
        // The queued exclusive waiter is cancelled: the shared waiter behind it must be let in, without waiting for
        // the first approval to finish.
        await cancelRedact.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => redact);
        Assert.IsTrue(await WaitForPushesAsync(messaging, 2), "取消排隊中的抹除後,第二筆核准應該立刻進到送出。");

        gate.Release.SetResult();
        Assert.AreEqual(LineMcpOutboxStatus.Sent, (await approveFirst.WaitAsync(Patience)).GetValueOrThrow().Status);
        Assert.AreEqual(LineMcpOutboxStatus.Sent, (await approveSecond.WaitAsync(Patience)).GetValueOrThrow().Status);
    }

    [TestMethod]
    public async Task QueuedShared_Canceled_LeavesTheQueue_AndLeaksNoHolder()
    {
        var (service, store, messaging, gate) = Create();
        var first = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));
        var third = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));

        var approveFirst = service.ApproveAndSendAsync(first.Id);
        await gate.Entered.Task.WaitAsync(Patience);

        var redact = service.RedactRecipientAsync(UserId);
        using var cancelSecond = new CancellationTokenSource();
        var approveSecond = service.ApproveAndSendAsync(third.Id, cancelSecond.Token);
        await Task.Delay(200);

        await cancelSecond.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => approveSecond);

        gate.Release.SetResult();
        await approveFirst.WaitAsync(Patience);
        await redact.WaitAsync(Patience);

        // 被取消的共享者若沒有從佇列拿掉,放行時會被當成持有者、永遠不放手,之後的抹除就卡死。
        // A cancelled shared waiter left in the queue would be granted the lock on release and never let go, and
        // every later erasure would hang.
        var again = await service.RedactRecipientAsync(UserId).WaitAsync(Patience);
        Assert.IsTrue(again.IsSuccess);
        Assert.AreEqual(1, messaging.Pushes.Count, "被取消的核准一則都不能送。");
        Assert.AreEqual(LineMcpOutboxStatus.PendingReview, (await store.GetAsync(third.Id))!.Status, "被取消的核准沒有動到項目。");
    }

    [TestMethod]
    public async Task Approve_WithAnAlreadyCanceledToken_ThrowsWithoutTakingTheLock()
    {
        var (service, store, messaging, _) = Create();
        messaging.PushGate = null;
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => service.ApproveAndSendAsync(added.Id, canceled.Token));

        var redact = await service.RedactRecipientAsync(UserId).WaitAsync(Patience);
        Assert.IsTrue(redact.IsSuccess, "權杖一開始就取消的核准不得留下鎖。");
        Assert.AreEqual(0, messaging.Pushes.Count);
        Assert.AreEqual(LineMcpOutboxStatus.PendingReview, (await store.GetAsync(added.Id))!.Status);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Approve_WhenTheSendThrows_ReleasesTheLock_AndRecordsFailedInterrupted(bool storeRerunsMutate)
    {
        ILineMcpOutboxAtomicStore store = storeRerunsMutate ? new RerunningOutboxStore() : new InMemoryLineMcpOutboxStore();
        var messaging = new FakeLineMessagingClient { PushGate = () => Task.FromException(new InvalidOperationException("boom")) };
        var service = NewService(store, messaging, new FakeTimeProvider(Start));
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApproveAndSendAsync(added.Id));

        // 0.6.2:送出擲例外時當場記成 Failed(不再停在 Approved 等回收)。
        // 0.6.2: a send that throws is recorded as Failed on the spot (no longer left at Approved awaiting reclamation).
        var recorded = (await store.GetAsync(added.Id))!;
        Assert.AreEqual(LineMcpOutboxStatus.Failed, recorded.Status);
        Assert.AreEqual(LineMcpOutboxErrors.Interrupted, recorded.Error);

        // 共享鎖釋放了:獨佔的抹除能完成。
        // The shared lock was released: the exclusive erasure completes.
        var redact = await service.RedactRecipientAsync(UserId).WaitAsync(Patience);
        Assert.IsTrue(redact.IsSuccess);

        if (store is RerunningOutboxStore rerunning)
        {
            Assert.IsTrue(rerunning.MutateCalls >= 6, "這個 store 每次呼叫都跑兩遍 mutate(佔用、記錄中斷、抹除共三次呼叫),測試才有意義。");
        }
    }

    [TestMethod]
    public async Task Approve_WhenTheSendThrowsAndRecordingFails_ClearsInFlight_SoLaterApprovalReclaimsIt()
    {
        // 記錄也失敗時項目仍停在 Approved:進行中清單必須已移除,逾時之後才會被回收。
        // When recording fails too the item stays Approved: the in-flight entry must be gone, or it would never be
        // reclaimed after the timeout.
        var store = new FaultyOutboxStore { FailUpdateManyFromCall = 2 };
        var clock = new FakeTimeProvider(Start);
        var messaging = new FakeLineMessagingClient { PushGate = () => Task.FromException(new InvalidOperationException("boom")) };
        var service = NewService(store, messaging, clock);
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApproveAndSendAsync(added.Id));

        Assert.AreEqual(LineMcpOutboxStatus.Approved, (await store.GetAsync(added.Id))!.Status);

        store.FailUpdateManyFromCall = 0;
        clock.Advance(TimeSpan.FromMinutes(11));
        var other = await store.AddAsync(NewItem(LineMcpOutboxKind.Broadcast, $$"""{"messages":{{Messages}}}"""));
        await service.ApproveAndSendAsync(other.Id);

        var reclaimed = (await store.GetAsync(added.Id))!;
        Assert.AreEqual(LineMcpOutboxStatus.Failed, reclaimed.Status);
        Assert.AreEqual(LineMcpOutboxErrors.Interrupted, reclaimed.Error);
    }

    private static (ILineMcpOutboxService Service, ILineMcpOutboxStore Store, FakeLineMessagingClient Messaging, PushGateHandle Gate) Create()
    {
        var store = new InMemoryLineMcpOutboxStore();
        var messaging = new FakeLineMessagingClient();
        var gate = PushGateHandle.Install(messaging);
        return (NewService(store, messaging), store, messaging, gate);
    }

    /// <summary>
    /// 輪詢等推播數到達,逾時回 <see langword="false"/>。
    /// Polls until the push count is reached, answering <see langword="false"/> on timeout.
    /// </summary>
    private static async Task<bool> WaitForPushesAsync(FakeLineMessagingClient messaging, int count)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (DateTime.UtcNow < deadline)
        {
            int current;
            lock (messaging.Pushes)
            {
                current = messaging.Pushes.Count;
            }

            if (current >= count)
            {
                return true;
            }

            await Task.Delay(10);
        }

        return false;
    }
}
