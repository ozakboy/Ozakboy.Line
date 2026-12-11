namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 推播被拒絕的原因字串。
/// The reason strings for a refused push.
/// </summary>
public static class LinePushDenialReasons
{
    /// <summary>
    /// 收件人本月已達每人上限(分級 1 不受此限)。
    /// The recipient has reached the monthly per-person cap (tier 1 is exempt).
    /// </summary>
    public const string RecipientCap = "recipient_cap";

    /// <summary>
    /// 全站剩餘比例低於該分級的保留線。
    /// The site-wide remaining ratio is below this tier's reserve line.
    /// </summary>
    public const string TierReserve = "tier_reserve";

    /// <summary>
    /// 剩餘額度不足以支付這次的成本。
    /// The remaining quota cannot cover this cost.
    /// </summary>
    public const string QuotaExhausted = "quota_exhausted";

    /// <summary>
    /// 查不到額度(LINE 失敗且無預算、無有效快照),只放行分級 1。
    /// The quota cannot be found out (LINE failed and there is neither a budget nor a usable snapshot); only
    /// tier 1 is let through.
    /// </summary>
    public const string QuotaUnknown = "quota_unknown";
}
