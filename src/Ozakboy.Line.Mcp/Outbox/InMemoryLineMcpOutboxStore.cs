using Ozakboy.Line.Storage;

namespace Ozakboy.Line.Mcp.Outbox;

/// <summary>
/// 存在記憶體裡的待發佇列。
/// An outbox that lives in memory.
/// </summary>
/// <remarks>
/// 行程結束就沒了。這在<b>正式環境是個問題</b>而不只是不方便:重啟一次,待審的項目與已送的紀錄一起消失,
/// 而稽核紀錄的價值正好建立在它不會消失上。這個實作是給測試與試跑用的。
/// It is gone when the process ends, which in <b>production is a problem</b> rather than an inconvenience: one
/// restart takes the pending items and the record of what was sent with it, and an audit trail is worth
/// something precisely because it does not disappear. This implementation is for tests and trial runs.
/// </remarks>
public sealed class InMemoryLineMcpOutboxStore : ILineMcpOutboxAtomicStore
{
    // 0.6.1 起以一把 lock 保護整份清單(原本的 ConcurrentDictionary 只保護單筆,做不出「全表一次讀改寫」)。
    // 鎖內沒有任何 await,所以用同步 lock 即可。
    // Since 0.6.1 one lock guards the whole list; the former ConcurrentDictionary protected single entries only
    // and could not give a read-modify-write across the table. Nothing awaits inside it, so a plain lock will do.
    private readonly object _sync = new();
    private readonly List<LineMcpOutboxItem> _items = [];

    /// <inheritdoc />
    public Task<IReadOnlyList<LineMcpOutboxItem>> ListAsync(
        LineMcpOutboxStatus? status = null,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        List<LineMcpOutboxItem> items;
        lock (_sync)
        {
            items = _items
                .Where(item => status is null || item.Status == status)
                .OrderByDescending(item => item.CreatedAt)
                .Take(Math.Max(limit, 1))
                .Select(item => item.Clone())
                .ToList();
        }

        return Task.FromResult<IReadOnlyList<LineMcpOutboxItem>>(items);
    }

    /// <inheritdoc />
    public Task<LineMcpOutboxItem?> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        lock (_sync)
        {
            var found = _items.Find(item => string.Equals(item.Id, id, StringComparison.Ordinal));
            return Task.FromResult(found?.Clone());
        }
    }

    /// <inheritdoc />
    public Task<LineMcpOutboxItem> AddAsync(LineMcpOutboxItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        var stored = item.Clone();
        if (string.IsNullOrWhiteSpace(stored.Id))
        {
            stored.Id = LineStoreIds.New();
        }

        lock (_sync)
        {
            var index = _items.FindIndex(existing => string.Equals(existing.Id, stored.Id, StringComparison.Ordinal));
            if (index >= 0)
            {
                _items[index] = stored;
            }
            else
            {
                _items.Add(stored);
            }

            return Task.FromResult(stored.Clone());
        }
    }

    /// <inheritdoc />
    public Task<bool> UpdateAsync(LineMcpOutboxItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentException.ThrowIfNullOrWhiteSpace(item.Id);

        lock (_sync)
        {
            var index = _items.FindIndex(existing => string.Equals(existing.Id, item.Id, StringComparison.Ordinal));
            if (index < 0)
            {
                return Task.FromResult(false);
            }

            _items[index] = item.Clone();
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task<TResult> UpdateManyAsync<TResult>(
        Func<IList<LineMcpOutboxItem>, (TResult Result, bool Changed)> mutate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        lock (_sync)
        {
            // 給 mutate 的是複本:它擲例外時原清單毫髮無傷(對應檔案版「例外不寫檔」)。
            // mutate gets copies, so when it throws the real list is untouched — the in-memory counterpart of the
            // file store's "nothing is written on an exception".
            var working = _items.Select(item => item.Clone()).ToList();
            var (result, changed) = mutate(working);

            if (changed)
            {
                _items.Clear();
                _items.AddRange(working);
            }

            return Task.FromResult(result);
        }
    }

    /// <inheritdoc />
    public Task<int> CountCreatedBetweenAsync(
        DateTimeOffset from,
        DateTimeOffset until,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            return Task.FromResult(_items.Count(item => item.CreatedAt >= from && item.CreatedAt < until));
        }
    }
}
