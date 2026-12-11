namespace Ozakboy.Line.Mcp.Outbox;

/// <summary>
/// 抹除某位收件人之後的統計。
/// The tally after erasing one recipient.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="CanceledCount"/>、<see cref="RedactedCount"/>、<see cref="RemovedFromMulticastCount"/> 三個數字都是 0
/// 表示該 <c>userId</c> 沒有出現在任何項目裡(此時不會寫檔)。<see cref="UnparsableCount"/> 是
/// <see cref="RedactedCount"/> 的子集,所以這三個數字為 0 時它必為 0。
/// <see cref="CanceledCount"/>, <see cref="RedactedCount"/> and <see cref="RemovedFromMulticastCount"/> all being
/// zero means the <c>userId</c> appears in no item, and nothing was written. <see cref="UnparsableCount"/> is a
/// subset of <see cref="RedactedCount"/>, so it is zero whenever those are.
/// </para>
/// <para>
/// 這是具名的 <see langword="init"/> 屬性、不是位置參數:日後再加統計欄位不會破壞既有呼叫端。
/// The properties are named <see langword="init"/> ones rather than positional parameters, so adding a tally later
/// does not break existing callers.
/// </para>
/// </remarks>
public sealed record LineMcpOutboxRedactResult
{
    /// <summary>
    /// 因此被取消的待審項目數(單人推播,或群發移除後收件人清單變空)。
    /// How many pending items were cancelled by it (a push to that person, or a multicast left with nobody).
    /// </summary>
    public int CanceledCount { get; init; }

    /// <summary>
    /// 任何欄位被改寫的項目數(內容、摘要、錯誤訊息、狀態任一個被動到都算);被取消或被移除收件人的項目也算在內。
    /// How many items had any field rewritten — payload, summary, error message or status — including the cancelled
    /// ones and those the recipient was removed from.
    /// </summary>
    public int RedactedCount { get; init; }

    /// <summary>
    /// 從 <c>userIds</c> 移除了該人的群發項目數。
    /// How many multicast items the recipient was removed from.
    /// </summary>
    public int RemovedFromMulticastCount { get; init; }

    /// <summary>
    /// 內容不是可解析的 JSON(含重複屬性名稱),因此改以原始字串序數替換的方式抹除、且確實有改動的項目數;
    /// 已包含在 <see cref="RedactedCount"/> 內。這些項目<b>不會</b>被取消或移除收件人(無法判斷它寄給誰),
    /// 宿主要自己檢視。
    /// How many items had a payload that could not be parsed as JSON (duplicate property names included) and were
    /// therefore erased by an ordinal replacement on the raw string, with something actually changed; already
    /// counted in <see cref="RedactedCount"/>. Such items are <b>not</b> cancelled and no recipient is removed
    /// (there is no telling who they go to), so the host should look at them.
    /// </summary>
    public int UnparsableCount { get; init; }
}
