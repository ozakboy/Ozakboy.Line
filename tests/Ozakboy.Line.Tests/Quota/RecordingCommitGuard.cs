using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 包住真守門員、記下每次提交的結果,並可讓提交擲例外的測試替身。
/// A test double wrapping a real guard that records the outcome of every commit and can make commits throw.
/// </summary>
internal sealed class RecordingCommitGuard(ILinePushQuotaGuard inner) : ILinePushQuotaGuard
{
    /// <summary>每次 <c>CommitAsync(bool)</c> 收到的 succeeded 旗標,依序。The succeeded flag of every <c>CommitAsync(bool)</c>, in order.</summary>
    internal List<bool> Commits { get; } = [];

    /// <summary>為 <see langword="true"/> 時,提交擲 <see cref="InvalidOperationException"/>。When <see langword="true"/>, commits throw <see cref="InvalidOperationException"/>.</summary>
    internal bool CommitThrows { get; set; }

    public Task<Result<LinePushQuotaDecision>> TryReserveAsync(LinePushReservationRequest request, CancellationToken cancellationToken = default) =>
        inner.TryReserveAsync(request, cancellationToken);

    public Task<Result> CommitAsync(LinePushReservation reservation, bool succeeded, CancellationToken cancellationToken = default)
    {
        Commits.Add(succeeded);
        return CommitThrows
            ? throw new InvalidOperationException("commit failed (test)")
            : inner.CommitAsync(reservation, succeeded, cancellationToken);
    }

    public Task<Result> CommitAsync(LinePushReservation reservation, IReadOnlyCollection<string> sentRecipientKeys, CancellationToken cancellationToken = default) =>
        inner.CommitAsync(reservation, sentRecipientKeys, cancellationToken);

    public Task<Result<LinePushQuotaStatus>> GetStatusAsync(CancellationToken cancellationToken = default) =>
        inner.GetStatusAsync(cancellationToken);

    public Task<Result<long>> GetRecipientSentCountAsync(string recipientKey, string? monthKey = null, CancellationToken cancellationToken = default) =>
        inner.GetRecipientSentCountAsync(recipientKey, monthKey, cancellationToken);
}
