namespace Ozakboy.Line.Mcp.Outbox;

/// <summary>
/// 待發服務用的非同步讀寫鎖:共享(核准)可並行,獨佔(抹除)要等所有共享者放手,並依到達順序排隊。
/// The outbox service's asynchronous read-write lock: shared holders (approvals) run in parallel, the exclusive
/// holder (erasure) waits for every shared holder to let go, and waiters queue in arrival order.
/// </summary>
/// <remarks>
/// <para>
/// 先進先出,所以獨佔者在排隊時,後到的共享者排在它後面 —— 抹除期間(與等待抹除期間)新的核准一律排隊,
/// 不會讓連續的核准把抹除餓死。
/// First in, first out: while an exclusive waiter is queued, later shared requests line up behind it, so
/// approvals arriving during (and while waiting for) an erasure queue up, and a stream of approvals cannot starve
/// the erasure.
/// </para>
/// <para>
/// 不使用 <see cref="SemaphoreSlim"/>:那會讓這個型別(與服務)得實作 <see cref="IDisposable"/>。
/// 純粹以 <see cref="TaskCompletionSource"/> 與一把 lock 實作,沒有需要釋放的資源。
/// It does not use <see cref="SemaphoreSlim"/>, which would force this type (and the service) to be
/// <see cref="IDisposable"/>. It is built from <see cref="TaskCompletionSource"/> and one lock, with nothing to
/// release.
/// </para>
/// <para>
/// <b>鎖定順序</b>:這把鎖永遠先於 store 的鎖。
/// <b>Lock order</b>: this lock is always taken before the store's.
/// </para>
/// </remarks>
internal sealed class LineMcpOutboxGate
{
    private readonly object _sync = new();
    private readonly LinkedList<Waiter> _queue = new();
    private int _sharedHolders;
    private bool _exclusiveHeld;

    /// <summary>
    /// 取得共享鎖。
    /// Takes the shared lock.
    /// </summary>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>取得後完成的工作。A task that completes once it is held.</returns>
    internal Task EnterSharedAsync(CancellationToken cancellationToken) => EnterAsync(exclusive: false, cancellationToken);

    /// <summary>
    /// 取得獨佔鎖。
    /// Takes the exclusive lock.
    /// </summary>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>取得後完成的工作。A task that completes once it is held.</returns>
    internal Task EnterExclusiveAsync(CancellationToken cancellationToken) => EnterAsync(exclusive: true, cancellationToken);

    /// <summary>
    /// 放掉共享鎖。
    /// Releases the shared lock.
    /// </summary>
    internal void ExitShared()
    {
        lock (_sync)
        {
            _sharedHolders--;
            Pump();
        }
    }

    /// <summary>
    /// 放掉獨佔鎖。
    /// Releases the exclusive lock.
    /// </summary>
    internal void ExitExclusive()
    {
        lock (_sync)
        {
            _exclusiveHeld = false;
            Pump();
        }
    }

    private async Task EnterAsync(bool exclusive, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Waiter waiter;
        lock (_sync)
        {
            // 沒有人排隊、也沒有衝突的持有者時直接拿,否則排進佇列。
            // Taken straight away when nobody is queued and nothing conflicts; otherwise it joins the queue.
            if (_queue.Count == 0 && CanGrant(exclusive))
            {
                Grant(exclusive);
                return;
            }

            waiter = new Waiter(exclusive);
            waiter.Node = _queue.AddLast(waiter);
        }

        using var registration = cancellationToken.Register(() => Cancel(waiter, cancellationToken));
        await waiter.Completion.Task.ConfigureAwait(false);
    }

    private void Cancel(Waiter waiter, CancellationToken token)
    {
        lock (_sync)
        {
            if (waiter.Node?.List is null)
            {
                // 已經被放行了(取消來得太晚),讓呼叫端照常持有並放手。
                // Already granted — the cancellation came too late — so the caller holds it and lets go as usual.
                return;
            }

            _queue.Remove(waiter.Node);
            waiter.Node = null;

            // 移掉排頭的獨佔者可能讓後面的共享者能進了。
            // Removing a queued exclusive waiter may let the shared waiters behind it in.
            Pump();
        }

        waiter.Completion.TrySetCanceled(token);
    }

    private bool CanGrant(bool exclusive) =>
        !_exclusiveHeld && (!exclusive || _sharedHolders == 0);

    private void Grant(bool exclusive)
    {
        if (exclusive)
        {
            _exclusiveHeld = true;
        }
        else
        {
            _sharedHolders++;
        }
    }

    /// <summary>
    /// 依序放行佇列前端能放行的等待者;必須在持有 <see cref="_sync"/> 時呼叫。
    /// Grants whatever waiters at the front of the queue can go; must be called while holding
    /// <see cref="_sync"/>.
    /// </summary>
    private void Pump()
    {
        while (_queue.First is { } head && CanGrant(head.Value.Exclusive))
        {
            _queue.RemoveFirst();
            var waiter = head.Value;
            waiter.Node = null;
            Grant(waiter.Exclusive);
            waiter.Completion.TrySetResult();
        }
    }

    private sealed class Waiter(bool exclusive)
    {
        internal bool Exclusive { get; } = exclusive;

        internal TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal LinkedListNode<Waiter>? Node { get; set; }
    }
}
