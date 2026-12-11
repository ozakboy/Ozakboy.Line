namespace Ozakboy.Line.Mcp.Tests.TestSupport;

/// <summary>
/// 只實作 <see cref="ILineMcpOutboxStore"/>、<b>沒有</b>原子介面的 store,模擬宿主自訂、尚未跟上 0.6.1 的實作。
/// A store implementing only <see cref="ILineMcpOutboxStore"/> and <b>not</b> the atomic interface, standing in
/// for a host's custom store that has not caught up with 0.6.1.
/// </summary>
internal sealed class NonAtomicOutboxStore : ILineMcpOutboxStore
{
    private readonly InMemoryLineMcpOutboxStore _inner = new();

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
    public Task<int> CountCreatedBetweenAsync(DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken = default) =>
        _inner.CountCreatedBetweenAsync(from, until, cancellationToken);
}
