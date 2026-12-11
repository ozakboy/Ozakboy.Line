namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 預留成功後的憑證,提交時交還給守門員。
/// The receipt of a successful reservation, handed back to the guard on commit.
/// </summary>
public sealed class LinePushReservation
{
    /// <summary>
    /// 帳本項目識別碼。
    /// The ledger entry ids.
    /// </summary>
    public IReadOnlyList<string> EntryIds { get; init; } = [];

    /// <summary>
    /// 放行的收件人鍵;broadcast / narrowcast 為空。
    /// The recipient keys let through; empty for broadcast and narrowcast.
    /// </summary>
    public IReadOnlyList<string> RecipientKeys { get; init; } = [];

    /// <summary>
    /// 預留的總成本。
    /// The total cost reserved.
    /// </summary>
    public long Cost { get; init; }

    /// <summary>
    /// 分級。
    /// The tier.
    /// </summary>
    public int Tier { get; init; }

    /// <summary>
    /// 類別。
    /// The category.
    /// </summary>
    public string Category { get; init; } = string.Empty;

    /// <summary>
    /// 預留當下的月份鍵(日本時間)。
    /// The month key (Japan time) at the moment of reservation.
    /// </summary>
    public string MonthKey { get; init; } = string.Empty;

    /// <summary>
    /// 逾時時間;過了之後未提交的預留會自動釋放。
    /// The expiry; an uncommitted reservation is released automatically after it.
    /// </summary>
    public DateTimeOffset ExpiresAt { get; init; }
}
