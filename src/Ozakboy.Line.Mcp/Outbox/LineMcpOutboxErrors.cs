namespace Ozakboy.Line.Mcp.Outbox;

/// <summary>
/// 待發服務寫進 <see cref="LineMcpOutboxItem.Error"/> 的固定錯誤文字(0.6.1)。
/// The fixed error text the outbox service writes to <see cref="LineMcpOutboxItem.Error"/> (0.6.1).
/// </summary>
/// <remarks>
/// 字面值是<b>契約</b>:宿主的後台可能依它辨識「送出中斷」的項目,發佈後不改。中英雙語(先中後英,以 <c> / </c> 分隔)。
/// The literal is a <b>contract</b>: a host's admin pages may recognise interrupted items by it, so it does not
/// change once published. Bilingual — Chinese first, then English, separated by <c> / </c>.
/// </remarks>
public static class LineMcpOutboxErrors
{
    /// <summary>
    /// 卡在核准中、不在進行中清單、超過逾時門檻的項目被回收為失敗時寫進的錯誤文字:訊息可能已送出也可能沒有。
    /// The error written when an item stuck in Approved, absent from the in-flight list and past the timeout is
    /// reclaimed as Failed: the message may or may not have gone out.
    /// </summary>
    public const string Interrupted = "送出中斷,結果不明 / Sending interrupted, outcome unknown";
}
