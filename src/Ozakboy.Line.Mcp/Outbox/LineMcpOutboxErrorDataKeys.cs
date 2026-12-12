namespace Ozakboy.Line.Mcp.Outbox;

/// <summary>
/// 待發服務放在 <c>Error.Data</c> 的資料鍵(0.6.2)。字面值是契約,發佈後不改。
/// The keys the outbox service puts into <c>Error.Data</c> (0.6.2). The literals are a contract and do not change
/// once published.
/// </summary>
public static class LineMcpOutboxErrorDataKeys
{
    /// <summary>
    /// 訊息已經送出,但收尾時找不到項目所以無法記錄;值為 <c>true</c>(以 <c>Error.TryGetBoolean</c> 讀取)。
    /// 帶這個旗標的 <see cref="LineErrorCodes.McpOutboxNotFound"/> 絕不能當成「沒送出」。
    /// The message was sent but the item could not be found at the end to record it; the value is <c>true</c>
    /// (read it with <c>Error.TryGetBoolean</c>). A <see cref="LineErrorCodes.McpOutboxNotFound"/> carrying this
    /// flag must never be taken for "not sent".
    /// </summary>
    public const string SentButNotRecorded = "sentButNotRecorded";
}
