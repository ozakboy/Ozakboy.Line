using Ozakboy.Core.Abstractions;

namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 把帳本放在記憶體裡的儲存體。行程重啟後歸零,適合測試與單機、可接受重啟後從 LINE 重新對帳的情境。
/// A ledger store kept in memory. It starts from empty after a restart, which suits tests and single-machine
/// setups that can accept re-syncing from LINE after one.
/// </summary>
/// <remarks>
/// 紀錄只增不減:除非開啟守門員的自動清除(<see cref="LinePushQuotaOptions.AutoPurgeKeepMonths"/>),否則會隨使用量
/// 在記憶體裡無限成長。
/// Records only accumulate: unless the guard's automatic purge
/// (<see cref="LinePushQuotaOptions.AutoPurgeKeepMonths"/>) is turned on, it grows without bound in memory with use.
/// </remarks>
public sealed class InMemoryLinePushLedgerStore : ILinePushLedgerStore
{
    private readonly object _lock = new();
    private readonly List<LinePushLedgerEntry> _items = [];

    /// <inheritdoc />
    public Task<Result> AddAsync(IReadOnlyList<LinePushLedgerEntry> entries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);

        lock (_lock)
        {
            _items.AddRange(entries);
        }

        return Task.FromResult(Result.Success());
    }

    /// <inheritdoc />
    public Task<Result<int>> UpdateStatusAsync(
        IReadOnlyCollection<string> entryIds,
        string status,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entryIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(status);

        lock (_lock)
        {
            return Task.FromResult(Result.Success(LinePushLedgerOperations.UpdateStatus(_items, entryIds, status, updatedAt)));
        }
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<LinePushLedgerEntry>>> ListMonthAsync(string monthKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(monthKey);

        lock (_lock)
        {
            return Task.FromResult(Result.Success<IReadOnlyList<LinePushLedgerEntry>>(LinePushLedgerOperations.Month(_items, monthKey)));
        }
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyDictionary<string, long>>> GetRecipientUsageAsync(
        IReadOnlyCollection<string> recipientKeys,
        string monthKey,
        bool includeReserved,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recipientKeys);
        ArgumentException.ThrowIfNullOrWhiteSpace(monthKey);

        lock (_lock)
        {
            return Task.FromResult(Result.Success<IReadOnlyDictionary<string, long>>(
                LinePushLedgerOperations.RecipientUsage(_items, recipientKeys, monthKey, includeReserved)));
        }
    }

    /// <inheritdoc />
    public Task<Result<int>> ReleaseExpiredAsync(
        DateTimeOffset createdBefore,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult(Result.Success(LinePushLedgerOperations.ReleaseExpired(_items, createdBefore, updatedAt)));
        }
    }

    /// <inheritdoc />
    public Task<Result<int>> PurgeBeforeAsync(string monthKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(monthKey);

        lock (_lock)
        {
            return Task.FromResult(Result.Success(LinePushLedgerOperations.PurgeBefore(_items, monthKey)));
        }
    }
}
