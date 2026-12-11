namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 一位被拒絕的收件人與原因。
/// One refused recipient and the reason.
/// </summary>
public sealed class LinePushRecipientRejection
{
    /// <summary>
    /// 收件人鍵。
    /// The recipient key.
    /// </summary>
    public string RecipientKey { get; init; } = string.Empty;

    /// <summary>
    /// 原因,見 <see cref="LinePushDenialReasons"/>。
    /// The reason; see <see cref="LinePushDenialReasons"/>.
    /// </summary>
    public string Reason { get; init; } = string.Empty;
}
