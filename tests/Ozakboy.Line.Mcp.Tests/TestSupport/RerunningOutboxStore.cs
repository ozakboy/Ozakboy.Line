namespace Ozakboy.Line.Mcp.Tests.TestSupport;

/// <summary>
/// 每次 <see cref="UpdateManyAsync{TResult}"/> 都把 <c>mutate</c> 跑兩次的 store(第一次跑在複本上、結果丟掉,
/// 第二次才是真的),模擬樂觀並發重試的實作。
/// A store that runs <c>mutate</c> twice on every <see cref="UpdateManyAsync{TResult}"/> — the first time on a copy
/// whose result is discarded, the second time for real — standing in for an optimistic-concurrency retry.
/// </summary>
/// <remarks>
/// <see cref="ILineMcpOutboxAtomicStore"/> 允許實作者重跑 <c>mutate</c>,所以服務不能假設它只跑一次。
/// <see cref="ILineMcpOutboxAtomicStore"/> lets an implementation rerun <c>mutate</c>, so the service cannot assume
/// it runs once.
/// </remarks>
internal sealed class RerunningOutboxStore : ILineMcpOutboxAtomicStore
{
    private readonly InMemoryLineMcpOutboxStore _inner = new();

    /// <summary>
    /// <c>mutate</c> 被呼叫的總次數。
    /// How many times <c>mutate</c> was called in total.
    /// </summary>
    internal int MutateCalls => Volatile.Read(ref _mutateCalls);

    private int _mutateCalls;

    /// <inheritdoc />
    public Task<IReadOnlyList<LineMcpOutboxItem>> ListAsync(LineMcpOutboxStatus? status = null, int limit = 20, CancellationToken cancellationToken = default) =>
        _inner.ListAsync(status, limit, cancellationToken);

    /// <inheritdoc />
    public Task<LineMcpOutboxItem?> GetAsync(string id, CancellationToken cancellationToken = default) =>
        _inner.GetAsync(id, cancellationToken);

    /// <inheritdoc />
    public Task<LineMcpOutboxItem> AddAsync(LineMcpOutboxItem item, CancellationToken cancellationToken = default) =>
        _inner.AddAsync(item, cancellationToken);

    /// <inheritdoc />
    public Task<bool> UpdateAsync(LineMcpOutboxItem item, CancellationToken cancellationToken = default) =>
        _inner.UpdateAsync(item, cancellationToken);

    /// <inheritdoc />
    public Task<TResult> UpdateManyAsync<TResult>(
        Func<IList<LineMcpOutboxItem>, (TResult Result, bool Changed)> mutate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        return _inner.UpdateManyAsync(
            items =>
            {
                // 第一次跑在複本上,結果丟掉;第二次才套到真的清單。
                // The first run is on a copy and its result is thrown away; only the second is applied to the list.
                var copy = items.Select(Copy).ToList();
                Interlocked.Increment(ref _mutateCalls);
                _ = mutate(copy);

                Interlocked.Increment(ref _mutateCalls);
                return mutate(items);
            },
            cancellationToken);
    }

    // LineMcpOutboxItem.Clone 是 internal,測試專案看不到,所以逐欄位複製。
    // LineMcpOutboxItem.Clone is internal and invisible to this project, so the fields are copied one by one.
    private static LineMcpOutboxItem Copy(LineMcpOutboxItem item) => new()
    {
        Id = item.Id,
        Kind = item.Kind,
        PayloadJson = item.PayloadJson,
        Summary = item.Summary,
        Status = item.Status,
        CreatedAt = item.CreatedAt,
        DecidedAt = item.DecidedAt,
        SentAt = item.SentAt,
        Error = item.Error,
        Source = item.Source,
    };

    /// <inheritdoc />
    public Task<int> CountCreatedBetweenAsync(DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken = default) =>
        _inner.CountCreatedBetweenAsync(from, until, cancellationToken);
}
