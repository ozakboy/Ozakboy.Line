using Microsoft.Extensions.Logging;

namespace Ozakboy.Line.Mcp.Outbox;

/// <summary>
/// 待發服務的日誌訊息定義(EventId 沿用 51xx)。
/// The outbox service's log message definitions (EventIds continue in the 51xx range).
/// </summary>
/// <remarks>
/// 這裡的訊息<b>只放筆數與項目 id</b>(項目 id 是隨機產生的,不是個資),絕不放 userId:抹除個資的動作本身不能把個資寫進日誌。
/// These messages carry <b>counts and item ids only</b> (an item id is randomly generated, not personal data) and
/// never a userId: erasing personal data must not write that data into the log.
/// </remarks>
internal static partial class LineMcpOutboxLog
{
    [LoggerMessage(
        EventId = 5111,
        Level = LogLevel.Information,
        Message = "MCP 待發佇列抹除了一位收件人:取消 {CanceledCount} 筆、改寫 {RedactedCount} 筆、從群發移除 {RemovedFromMulticastCount} 筆。An MCP outbox recipient was erased: {CanceledCount} cancelled, {RedactedCount} rewritten, {RemovedFromMulticastCount} multicasts trimmed.")]
    internal static partial void RecipientRedacted(ILogger logger, int canceledCount, int redactedCount, int removedFromMulticastCount);

    [LoggerMessage(
        EventId = 5112,
        Level = LogLevel.Warning,
        Message = "抹除收件人時有 {Count} 筆內容無法解析為 JSON,改以字串替換抹除(未取消、未移除收件人,請宿主檢視)。{Count} payloads could not be parsed as JSON during an erasure and were erased by string replacement instead (not cancelled, no recipient removed; the host should review them).")]
    internal static partial void UnparsablePayloadsRedactedAsText(ILogger logger, int count);

    [LoggerMessage(
        EventId = 5113,
        Level = LogLevel.Warning,
        Message = "{Count} 筆卡在核准中的項目已標為失敗(送出中斷,結果不明)。{Count} approved items stuck mid-send were marked Failed (interrupted, outcome unknown).")]
    internal static partial void StuckApprovalsReclaimed(ILogger logger, int count);

    [LoggerMessage(
        EventId = 5114,
        Level = LogLevel.Warning,
        Message = "待發佇列的儲存體未實作 ILineMcpOutboxAtomicStore:核准、退回、取消沒有並發保證,RedactRecipientAsync 無法使用。The outbox store does not implement ILineMcpOutboxAtomicStore: approve, reject and cancel have no concurrency guarantee and RedactRecipientAsync is unavailable.")]
    internal static partial void StoreNotAtomic(ILogger logger);

    [LoggerMessage(
        EventId = 5115,
        Level = LogLevel.Warning,
        Message = "待發項目 {Id} 已送出,但收尾時無法照原樣記錄結果(目前狀態:{Status})。Outbox item {Id} was sent, but its outcome could not be recorded as intended at the end (current state: {Status}).")]
    internal static partial void SentButNotRecorded(ILogger logger, string id, string status);

    [LoggerMessage(
        EventId = 5116,
        Level = LogLevel.Warning,
        Message = "待發項目 {Id} 送出途中擲出例外,但無法記錄為「送出中斷」;原例外照常往外擲。Outbox item {Id} threw mid-send and could not be recorded as interrupted; the original exception propagates as usual.")]
    internal static partial void InterruptedNotRecorded(ILogger logger, string id);

    [LoggerMessage(
        EventId = 5117,
        Level = LogLevel.Warning,
        Message = "直送模式({Kind})送出途中擲出例外,也無法寫入「送出中斷」紀錄;原例外照常往外擲。A direct-mode send ({Kind}) threw and the interrupted record could not be written either; the original exception propagates as usual.")]
    internal static partial void DirectInterruptedNotRecorded(ILogger logger, string kind);
}
