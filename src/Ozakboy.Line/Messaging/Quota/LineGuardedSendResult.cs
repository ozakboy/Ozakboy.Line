using Ozakboy.Core.Abstractions;

namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 經守門員送出的結果。
/// The outcome of a send that went through the guard.
/// </summary>
public sealed class LineGuardedSendResult
{
    /// <summary>
    /// 是否真的送出;被守門員拒絕時為 <see langword="false"/>(此時沒有送出任何 HTTP 請求)。
    /// Whether a send really happened; <see langword="false"/> when the guard refused (no HTTP request was sent).
    /// </summary>
    public bool Sent { get; init; }

    /// <summary>
    /// 守門員的判決。
    /// The guard's decision.
    /// </summary>
    public LinePushQuotaDecision Decision { get; init; } = new();

    /// <summary>
    /// 訊息已送出但把結果寫進帳本失敗時的錯誤;否則為 <see langword="null"/>。
    /// The error when the message went out but writing the outcome to the ledger failed; otherwise
    /// <see langword="null"/>.
    /// </summary>
    public Error? CommitError { get; init; }
}
