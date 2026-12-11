using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 每個操作先讓出執行緒再轉給內層帳本的包裝,讓「讀 → 算 → 寫」之間真的有機會被別的請求插進來。
/// A wrapper that yields before forwarding each operation to the inner ledger, so another request really can slip
/// in between "read, work out, write" (a store that completes synchronously hides a missing lock).
/// </summary>
internal sealed class YieldingLedgerStore(ILinePushLedgerStore inner) : ILinePushLedgerStore
{
    public async Task<Result> AddAsync(IReadOnlyList<LinePushLedgerEntry> entries, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        return await inner.AddAsync(entries, cancellationToken);
    }

    public async Task<Result<int>> UpdateStatusAsync(IReadOnlyCollection<string> entryIds, string status, DateTimeOffset updatedAt, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        return await inner.UpdateStatusAsync(entryIds, status, updatedAt, cancellationToken);
    }

    public async Task<Result<IReadOnlyList<LinePushLedgerEntry>>> ListMonthAsync(string monthKey, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        return await inner.ListMonthAsync(monthKey, cancellationToken);
    }

    public async Task<Result<IReadOnlyDictionary<string, long>>> GetRecipientUsageAsync(IReadOnlyCollection<string> recipientKeys, string monthKey, bool includeReserved, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        return await inner.GetRecipientUsageAsync(recipientKeys, monthKey, includeReserved, cancellationToken);
    }

    public async Task<Result<int>> ReleaseExpiredAsync(DateTimeOffset createdBefore, DateTimeOffset updatedAt, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        return await inner.ReleaseExpiredAsync(createdBefore, updatedAt, cancellationToken);
    }

    public async Task<Result<int>> PurgeBeforeAsync(string monthKey, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        return await inner.PurgeBeforeAsync(monthKey, cancellationToken);
    }
}
