using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 包住內層帳本、可以注入兩種缺陷的測試替身:用量查詢漏回鍵、清除失敗。
/// A test double wrapping an inner ledger that can inject two faults: usage queries that leave keys out, and a
/// purge that fails.
/// </summary>
internal sealed class FaultInjectingLedgerStore(ILinePushLedgerStore inner) : ILinePushLedgerStore
{
    /// <summary>為 <see langword="true"/> 時,<c>GetRecipientUsageAsync</c> 成功但回空字典(漏回所有鍵)。When <see langword="true"/>, <c>GetRecipientUsageAsync</c> succeeds with an empty dictionary (every key left out).</summary>
    internal bool OmitUsageKeys { get; set; }

    /// <summary>為 <see langword="true"/> 時,<c>PurgeBeforeAsync</c> 回失敗。When <see langword="true"/>, <c>PurgeBeforeAsync</c> fails.</summary>
    internal bool PurgeFails { get; set; }

    /// <summary><c>PurgeBeforeAsync</c> 被呼叫的次數。How many times <c>PurgeBeforeAsync</c> was called.</summary>
    internal int PurgeCalls { get; private set; }

    public Task<Result> AddAsync(IReadOnlyList<LinePushLedgerEntry> entries, CancellationToken cancellationToken = default) =>
        inner.AddAsync(entries, cancellationToken);

    public Task<Result<int>> UpdateStatusAsync(IReadOnlyCollection<string> entryIds, string status, DateTimeOffset updatedAt, CancellationToken cancellationToken = default) =>
        inner.UpdateStatusAsync(entryIds, status, updatedAt, cancellationToken);

    public Task<Result<IReadOnlyList<LinePushLedgerEntry>>> ListMonthAsync(string monthKey, CancellationToken cancellationToken = default) =>
        inner.ListMonthAsync(monthKey, cancellationToken);

    public Task<Result<IReadOnlyDictionary<string, long>>> GetRecipientUsageAsync(IReadOnlyCollection<string> recipientKeys, string monthKey, bool includeReserved, CancellationToken cancellationToken = default) =>
        OmitUsageKeys
            ? Task.FromResult(Result.Success<IReadOnlyDictionary<string, long>>(new Dictionary<string, long>()))
            : inner.GetRecipientUsageAsync(recipientKeys, monthKey, includeReserved, cancellationToken);

    public Task<Result<int>> ReleaseExpiredAsync(DateTimeOffset createdBefore, DateTimeOffset updatedAt, CancellationToken cancellationToken = default) =>
        inner.ReleaseExpiredAsync(createdBefore, updatedAt, cancellationToken);

    public Task<Result<int>> PurgeBeforeAsync(string monthKey, CancellationToken cancellationToken = default)
    {
        PurgeCalls++;
        return PurgeFails
            ? Task.FromResult(Result.Failure<int>(Error.Internal(LineErrorCodes.QuotaLedgerUnavailable, "purge failed (test).")))
            : inner.PurgeBeforeAsync(monthKey, cancellationToken);
    }
}
