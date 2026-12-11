namespace Ozakboy.Line.Mcp.Tests.TestSupport;

/// <summary>
/// 把 <see cref="AddAsync"/> 卡在「已到達、尚未寫入」的 store,用來驗證提案寫入期間抹除必須等待。
/// A store that holds <see cref="AddAsync"/> at "arrived but not yet written", to verify that an erasure has to wait
/// while a proposal is being written.
/// </summary>
/// <remarks>
/// 預設不卡(測試先用它塞資料),<see cref="Arm"/> 之後才卡;只卡 <c>AddAsync</c>,其他成員直接轉給內層。
/// It does not stall by default (tests seed through it), and only after <see cref="Arm"/> does it hold; only
/// <c>AddAsync</c> is held, everything else goes straight to the inner store.
/// </remarks>
internal sealed class StallingOutboxStore : ILineMcpOutboxAtomicStore
{
    private readonly InMemoryLineMcpOutboxStore _inner = new();
    private volatile bool _armed;

    /// <summary>
    /// 卡住的 <see cref="AddAsync"/> 已到達時完成。
    /// Completes when a held <see cref="AddAsync"/> has arrived.
    /// </summary>
    internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// 放行卡住的 <see cref="AddAsync"/>。
    /// Lets the held <see cref="AddAsync"/> go.
    /// </summary>
    internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// 從現在起,<see cref="AddAsync"/> 會卡住。
    /// From now on <see cref="AddAsync"/> is held.
    /// </summary>
    internal void Arm() => _armed = true;

    /// <inheritdoc />
    public Task<IReadOnlyList<LineMcpOutboxItem>> ListAsync(LineMcpOutboxStatus? status = null, int limit = 20, CancellationToken cancellationToken = default) =>
        _inner.ListAsync(status, limit, cancellationToken);

    /// <inheritdoc />
    public Task<LineMcpOutboxItem?> GetAsync(string id, CancellationToken cancellationToken = default) =>
        _inner.GetAsync(id, cancellationToken);

    /// <inheritdoc />
    public async Task<LineMcpOutboxItem> AddAsync(LineMcpOutboxItem item, CancellationToken cancellationToken = default)
    {
        if (_armed)
        {
            Entered.TrySetResult();
            await Release.Task.ConfigureAwait(false);
        }

        return await _inner.AddAsync(item, cancellationToken).ConfigureAwait(false);
    }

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
