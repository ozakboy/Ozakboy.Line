namespace Ozakboy.Line.Mcp.Tests.TestSupport;

/// <summary>
/// 可在指定時機擲例外的原子 store,用來驗證「記錄失敗時仍重擲原例外」。
/// An atomic store that can throw on demand, used to verify that the original exception is still rethrown when
/// recording fails.
/// </summary>
internal sealed class FaultyOutboxStore : ILineMcpOutboxAtomicStore
{
    private readonly InMemoryLineMcpOutboxStore _inner = new();
    private int _updateManyCalls;

    /// <summary>
    /// 從第幾次 <see cref="UpdateManyAsync{TResult}"/> 起擲例外(1 起算);0 = 不擲。
    /// From which <see cref="UpdateManyAsync{TResult}"/> call on to throw (1-based); 0 means never.
    /// </summary>
    internal int FailUpdateManyFromCall { get; set; }

    /// <summary>
    /// <see cref="AddAsync"/> 是否擲例外。
    /// Whether <see cref="AddAsync"/> throws.
    /// </summary>
    internal bool FailAdd { get; set; }

    /// <inheritdoc />
    public Task<IReadOnlyList<LineMcpOutboxItem>> ListAsync(LineMcpOutboxStatus? status = null, int limit = 20, CancellationToken cancellationToken = default) =>
        _inner.ListAsync(status, limit, cancellationToken);

    /// <inheritdoc />
    public Task<LineMcpOutboxItem?> GetAsync(string id, CancellationToken cancellationToken = default) =>
        _inner.GetAsync(id, cancellationToken);

    /// <inheritdoc />
    public Task<LineMcpOutboxItem> AddAsync(LineMcpOutboxItem item, CancellationToken cancellationToken = default) =>
        FailAdd ? throw new IOException("測試用:寫入失敗。") : _inner.AddAsync(item, cancellationToken);

    /// <inheritdoc />
    public Task<bool> UpdateAsync(LineMcpOutboxItem item, CancellationToken cancellationToken = default) =>
        _inner.UpdateAsync(item, cancellationToken);

    /// <inheritdoc />
    public Task<int> CountCreatedBetweenAsync(DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken = default) =>
        _inner.CountCreatedBetweenAsync(from, until, cancellationToken);

    /// <inheritdoc />
    public Task<TResult> UpdateManyAsync<TResult>(
        Func<IList<LineMcpOutboxItem>, (TResult Result, bool Changed)> mutate,
        CancellationToken cancellationToken = default)
    {
        var call = Interlocked.Increment(ref _updateManyCalls);
        if (FailUpdateManyFromCall > 0 && call >= FailUpdateManyFromCall)
        {
            throw new IOException("測試用:更新失敗。");
        }

        return _inner.UpdateManyAsync(mutate, cancellationToken);
    }
}
