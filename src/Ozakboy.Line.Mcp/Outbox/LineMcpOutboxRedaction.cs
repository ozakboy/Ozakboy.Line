namespace Ozakboy.Line.Mcp.Outbox;

/// <summary>
/// 抹除收件人時寫進待發項目的固定字面值(0.6.1)。
/// The fixed literals written into outbox items when a recipient is erased (0.6.1).
/// </summary>
/// <remarks>
/// 這兩個字串是<b>契約</b>:宿主的後台可能依它們辨識「被抹除的紀錄」,發佈後不改字面值。
/// 面向人的文字一律中英雙語(先中後英,以 <c> / </c> 分隔)。
/// Both strings are a <b>contract</b>: a host's admin pages may recognise erased records by them, so the literals
/// do not change once published. Text meant for people is always bilingual — Chinese first, then English, separated
/// by <c> / </c>.
/// </remarks>
public static class LineMcpOutboxRedaction
{
    /// <summary>
    /// 取代 userId 的遮蔽值。
    /// The value that replaces a userId.
    /// </summary>
    public const string RedactedValue = "redacted";

    /// <summary>
    /// 因抹除收件人而被取消的項目,寫進 <see cref="LineMcpOutboxItem.Error"/> 的理由(中英雙語)。
    /// The reason written to <see cref="LineMcpOutboxItem.Error"/> on an item cancelled by erasing its recipient
    /// (bilingual).
    /// </summary>
    public const string CanceledReason = "收件人資料已刪除 / Recipient data erased";
}
