using System.Text.Json.Serialization;

namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 推播帳本的一筆紀錄。<b>只存計數需要的欄位,不存訊息內容</b>。
/// One record of the push ledger. <b>It holds only what counting needs, never the message content.</b>
/// </summary>
public sealed record LinePushLedgerEntry
{
    /// <summary>
    /// 識別碼。
    /// The identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    /// <summary>
    /// 收件人鍵;broadcast / narrowcast 為 <see langword="null"/>。
    /// The recipient key, or <see langword="null"/> for broadcast and narrowcast.
    /// </summary>
    [JsonPropertyName("recipientKey")]
    public string? RecipientKey { get; init; }

    /// <summary>
    /// 推播類別。
    /// The push category.
    /// </summary>
    [JsonPropertyName("category")]
    public string Category { get; init; } = string.Empty;

    /// <summary>
    /// 分級(1~3)。
    /// The tier (1 to 3).
    /// </summary>
    [JsonPropertyName("tier")]
    public int Tier { get; init; }

    /// <summary>
    /// 成本(則數)。
    /// The cost in messages.
    /// </summary>
    [JsonPropertyName("cost")]
    public long Cost { get; init; }

    /// <summary>
    /// 月份鍵 <c>yyyy-MM</c>(日本時間)。
    /// The month key <c>yyyy-MM</c> (Japan time).
    /// </summary>
    [JsonPropertyName("monthKey")]
    public string MonthKey { get; init; } = string.Empty;

    /// <summary>
    /// 狀態,見 <see cref="LinePushLedgerStatuses"/>。
    /// The status; see <see cref="LinePushLedgerStatuses"/>.
    /// </summary>
    [JsonPropertyName("status")]
    public string Status { get; init; } = LinePushLedgerStatuses.Reserved;

    /// <summary>
    /// 建立時間。
    /// When the record was created.
    /// </summary>
    [JsonPropertyName("createdAt")]
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// 最後更新時間。
    /// When the record was last updated.
    /// </summary>
    [JsonPropertyName("updatedAt")]
    public DateTimeOffset UpdatedAt { get; init; }
}
