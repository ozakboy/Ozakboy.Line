namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 守門員對一次請求的判決。拒絕是<b>成功的結果</b>,原因在這裡。
/// The guard's decision on a request. A refusal is a <b>successful result</b> and the reason is here.
/// </summary>
public sealed class LinePushQuotaDecision
{
    /// <summary>
    /// 是否放行(至少放行一位收件人或整筆放行)。
    /// Whether the request is let through.
    /// </summary>
    public bool IsAllowed { get; init; }

    /// <summary>
    /// 整筆被拒絕時的原因,見 <see cref="LinePushDenialReasons"/>;放行時為 <see langword="null"/>。
    /// The reason when the whole request is refused (see <see cref="LinePushDenialReasons"/>); <see langword="null"/>
    /// when let through.
    /// </summary>
    public string? DenialReason { get; init; }

    /// <summary>
    /// 放行時的預留憑證;拒絕時為 <see langword="null"/>。
    /// The reservation receipt when let through; <see langword="null"/> when refused.
    /// </summary>
    public LinePushReservation? Reservation { get; init; }

    /// <summary>
    /// 放行的收件人鍵(broadcast / narrowcast 為空)。
    /// The recipient keys let through (empty for broadcast and narrowcast).
    /// </summary>
    public IReadOnlyList<string> AllowedRecipients { get; init; } = [];

    /// <summary>
    /// 被拒絕的收件人與原因。
    /// The refused recipients and their reasons.
    /// </summary>
    public IReadOnlyList<LinePushRecipientRejection> RejectedRecipients { get; init; } = [];

    /// <summary>
    /// 判決當下的額度狀態(預留之前)。其中的 <see cref="LinePushQuotaStatus.RemainingRatio"/> 是<b>送出之前</b>的比例;
    /// 分級 2、3 的保留線判斷看的是送出之後的比例,即 <c>(Remaining − 本次成本) / Total</c>。
    /// The quota status at the time of the decision (before this reservation). Its
    /// <see cref="LinePushQuotaStatus.RemainingRatio"/> is the ratio <b>before sending</b>; the tier 2 and 3 reserve
    /// lines judge the ratio after sending, <c>(Remaining − this cost) / Total</c>.
    /// </summary>
    public LinePushQuotaStatus Quota { get; init; } = new();
}
