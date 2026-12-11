namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 當下的推播額度狀態。
/// The push quota status at a moment.
/// </summary>
public sealed class LinePushQuotaStatus
{
    /// <summary>
    /// 月份鍵,格式 <c>yyyy-MM</c>,以日本時間(UTC+9)計 —— LINE 的額度以日本時間換月。
    /// The month key in <c>yyyy-MM</c>, in Japan time (UTC+9), because LINE rolls its quota over at Japan time.
    /// </summary>
    public string MonthKey { get; init; } = string.Empty;

    /// <summary>
    /// 額度基準來源,見 <see cref="LinePushQuotaSources"/>。
    /// Where the basis came from; see <see cref="LinePushQuotaSources"/>.
    /// </summary>
    public string Source { get; init; } = LinePushQuotaSources.Unknown;

    /// <summary>
    /// 本月總額度;不限量或不明時為 <see langword="null"/>。
    /// This month's total, or <see langword="null"/> when unlimited or unknown.
    /// </summary>
    public long? Total { get; init; }

    /// <summary>
    /// 已使用量。
    /// The amount used.
    /// </summary>
    public long Used { get; init; }

    /// <summary>
    /// 已預留、尚未確認的量。
    /// The amount reserved and not yet confirmed.
    /// </summary>
    public long Reserved { get; init; }

    /// <summary>
    /// 剩餘量(總額 − 已用 − 預留,下限 0);沒有總額時為 <see langword="null"/>。
    /// The remainder (total − used − reserved, floored at 0), or <see langword="null"/> without a total.
    /// </summary>
    public long? Remaining { get; init; }

    /// <summary>
    /// 剩餘比例(剩餘 / 總額,尚未扣掉任何待送的成本);沒有總額時為 <see langword="null"/>。
    /// The remaining ratio (remaining / total, with no pending cost deducted yet), or <see langword="null"/> without a total.
    /// </summary>
    public double? RemainingRatio { get; init; }

    /// <summary>
    /// 所用的 LINE 數字是何時取得的;沒用到 LINE 數字時為 <see langword="null"/>。
    /// When the LINE figures in use were fetched, or <see langword="null"/> when none are in use.
    /// </summary>
    public DateTimeOffset? LineFetchedAt { get; init; }
}
