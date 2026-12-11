using Ozakboy.Core.Abstractions;

namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 推播額度守門員:送出前先預留額度,送出後提交結果。
/// The push quota guard: reserve quota before sending, commit the outcome after.
/// </summary>
/// <remarks>
/// 「算剩餘 → 寫預留」是不可分割的,所以並行的請求不會超賣。拒絕是<b>成功的 Result</b>
/// (原因在 <see cref="LinePushQuotaDecision"/>),Result 失敗只用於請求不合法與帳本故障。
/// "Work out the remainder, then write the reservation" is indivisible, so concurrent requests cannot oversell.
/// A refusal is a <b>successful Result</b> (the reason is in <see cref="LinePushQuotaDecision"/>); a failed
/// Result is for invalid requests and ledger faults only.
/// </remarks>
public interface ILinePushQuotaGuard
{
    /// <summary>
    /// 嘗試預留額度。
    /// Tries to reserve quota.
    /// </summary>
    /// <remarks>
    /// 分級 2、3 會先逐人問 <see cref="ILinePushRecipientPolicy"/>(在鎖外),政策擲出的例外不會被轉成失敗的 Result,
    /// 而是原樣往外丟;守門員的鎖與狀態不受影響。
    /// For tiers 2 and 3 it first asks <see cref="ILinePushRecipientPolicy"/> per recipient (outside the lock); an
    /// exception thrown by the policy is not turned into a failed Result but propagates as it is, leaving the
    /// guard's lock and state unaffected.
    /// </remarks>
    /// <param name="request">請求。The request.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>判決;請求不合法或帳本故障時為失敗。The decision; a failure for an invalid request or a ledger fault.</returns>
    Task<Result<LinePushQuotaDecision>> TryReserveAsync(
        LinePushReservationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 提交一次預留的結果:成功 → 已送;失敗 → 已釋放。
    /// Commits a reservation's outcome: success marks it sent, failure releases it.
    /// </summary>
    /// <param name="reservation">預留憑證。The reservation receipt.</param>
    /// <param name="succeeded">送出是否成功。Whether the send succeeded.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>結果。The result.</returns>
    Task<Result> CommitAsync(
        LinePushReservation reservation,
        bool succeeded,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 部分成功的提交:列出的收件人標為已送,其餘釋放。
    /// A partial commit: the listed recipients are marked sent and the rest released.
    /// </summary>
    /// <param name="reservation">預留憑證(必須有收件人鍵)。The reservation receipt (it must carry recipient keys).</param>
    /// <param name="sentRecipientKeys">確實送出的收件人鍵。The recipient keys actually sent.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>結果。The result.</returns>
    Task<Result> CommitAsync(
        LinePushReservation reservation,
        IReadOnlyCollection<string> sentRecipientKeys,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 取得當下的額度狀態。
    /// Gets the quota status right now.
    /// </summary>
    /// <remarks>
    /// 每次呼叫都會觸發逾時預留的釋放(寫帳本)、快取過期時還會向 LINE 查額度,並且要取得守門員的主鎖,
    /// 因此<b>不適合高頻輪詢</b>(例如每秒呼叫);要顯示在儀表板請自行快取結果。
    /// Every call triggers the release of timed-out reservations (a ledger write), may ask LINE for the quota when
    /// the cache has expired, and takes the guard's main lock, so it is <b>not meant for high-frequency polling</b>
    /// (once a second, say); cache the result yourself for a dashboard.
    /// </remarks>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>狀態。The status.</returns>
    Task<Result<LinePushQuotaStatus>> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 取得某位收件人某月已送出的則數(只算已送,不含預留中)。
    /// Gets how many messages one recipient has been sent in a month (sent only, reserved excluded).
    /// </summary>
    /// <param name="recipientKey">收件人鍵。The recipient key.</param>
    /// <param name="monthKey">月份鍵 <c>yyyy-MM</c>(日本時間);<see langword="null"/> 為本月。The month key, or <see langword="null"/> for this month.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>則數。The count.</returns>
    Task<Result<long>> GetRecipientSentCountAsync(
        string recipientKey,
        string? monthKey = null,
        CancellationToken cancellationToken = default);
}
