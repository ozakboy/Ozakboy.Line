namespace Ozakboy.Line.Tests.TestSupport;

/// <summary>
/// <see cref="FakeLineMessagingClient"/> 的推播卡關支援:讓測試把一次 <c>PushRawJsonAsync</c> 停在「已收到、尚未完成」,
/// 用來驗證並發情境(核准送出到一半時發生的事)。
/// Push gating for <see cref="FakeLineMessagingClient"/>: lets a test hold one <c>PushRawJsonAsync</c> at
/// "received but not finished", to verify concurrency (what happens while an approval is mid-send).
/// </summary>
internal sealed partial class FakeLineMessagingClient
{
    /// <summary>
    /// 推播被記錄之後、完成之前要等的工作;為 <see langword="null"/> 時立刻完成。
    /// What a push waits for after being recorded and before completing, or <see langword="null"/> to finish at once.
    /// </summary>
    internal Func<Task>? PushGate { get; set; }
}
