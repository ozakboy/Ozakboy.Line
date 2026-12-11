namespace Ozakboy.Line.Mcp.Tests.TestSupport;

/// <summary>
/// 把「兩個呼叫端同時讀到待審」強制排成必然發生的 store:前兩個 <see cref="GetAsync"/> 呼叫會互相等待,
/// 到齊(或逾時)才一起放行。
/// A store that makes "two callers both read pending" certain: the first two <see cref="GetAsync"/> calls wait for
/// each other and are released together, once both have arrived or a timeout passes.
/// </summary>
/// <remarks>
/// 正確的實作走原子操作、<b>從不呼叫</b> <c>GetAsync</c>,所以這個閘門對它沒有影響;
/// 退回「讀出、檢查、再寫回」的實作會被它排成必然的競態,測試才抓得到。
/// A correct implementation goes through the atomic operation and <b>never calls</b> <c>GetAsync</c>, so the gate
/// does nothing to it; an implementation that reverts to read, check, write back is forced into a certain race,
/// which is what lets the test catch it.
/// </remarks>
internal sealed class RacingOutboxStore : ILineMcpOutboxAtomicStore
{
    private readonly InMemoryLineMcpOutboxStore _inner = new();
    private readonly TaskCompletionSource _bothArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _firstArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _arrivals;

    /// <summary>
    /// 第一個 <see cref="GetAsync"/> 呼叫抵達時完成。正確的實作從不呼叫它,所以這個工作永遠不會完成。
    /// Completes when the first <see cref="GetAsync"/> call arrives. A correct implementation never calls it, so this
    /// never completes for one.
    /// </summary>
    internal Task FirstGetArrived => _firstArrived.Task;

    /// <summary>
    /// 放行所有卡在 <see cref="GetAsync"/> 的呼叫。
    /// Lets every call held in <see cref="GetAsync"/> go.
    /// </summary>
    internal void ReleaseGets() => _bothArrived.TrySetResult();

    /// <inheritdoc />
    public Task<IReadOnlyList<LineMcpOutboxItem>> ListAsync(LineMcpOutboxStatus? status = null, int limit = 20, CancellationToken cancellationToken = default) =>
        _inner.ListAsync(status, limit, cancellationToken);

    /// <inheritdoc />
    public async Task<LineMcpOutboxItem?> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        var item = await _inner.GetAsync(id, cancellationToken).ConfigureAwait(false);

        _firstArrived.TrySetResult();
        if (Interlocked.Increment(ref _arrivals) == 2)
        {
            _bothArrived.TrySetResult();
        }

        await Task.WhenAny(_bothArrived.Task, Task.Delay(TimeSpan.FromSeconds(2), cancellationToken)).ConfigureAwait(false);
        return item;
    }

    /// <inheritdoc />
    public Task<LineMcpOutboxItem> AddAsync(LineMcpOutboxItem item, CancellationToken cancellationToken = default) =>
        _inner.AddAsync(item, cancellationToken);

    /// <inheritdoc />
    public Task<bool> UpdateAsync(LineMcpOutboxItem item, CancellationToken cancellationToken = default) =>
        _inner.UpdateAsync(item, cancellationToken);

    /// <inheritdoc />
    public Task<TResult> UpdateManyAsync<TResult>(
        Func<IList<LineMcpOutboxItem>, (TResult Result, bool Changed)> mutate,
        CancellationToken cancellationToken = default) =>
        _inner.UpdateManyAsync(mutate, cancellationToken);

    /// <inheritdoc />
    public Task<int> CountCreatedBetweenAsync(DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken = default) =>
        _inner.CountCreatedBetweenAsync(from, until, cancellationToken);
}
