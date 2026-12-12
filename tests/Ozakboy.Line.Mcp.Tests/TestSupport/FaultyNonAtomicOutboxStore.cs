namespace Ozakboy.Line.Mcp.Tests.TestSupport;

/// <summary>
/// 沒有原子介面、可在 <see cref="UpdateAsync"/> 擲例外的 store(legacy 路徑的記錄失敗測試用)。
/// A store without the atomic interface that can throw from <see cref="UpdateAsync"/> (for the legacy path's
/// recording-failure test).
/// </summary>
internal sealed class FaultyNonAtomicOutboxStore : ILineMcpOutboxStore
{
    private readonly InMemoryLineMcpOutboxStore _inner = new();

    /// <summary>
    /// <see cref="UpdateAsync"/> 是否擲例外。
    /// Whether <see cref="UpdateAsync"/> throws.
    /// </summary>
    internal bool FailUpdate { get; set; }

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
        FailUpdate ? throw new IOException("測試用:更新失敗。") : _inner.UpdateAsync(item, cancellationToken);

    /// <inheritdoc />
    public Task<int> CountCreatedBetweenAsync(DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken = default) =>
        _inner.CountCreatedBetweenAsync(from, until, cancellationToken);
}
