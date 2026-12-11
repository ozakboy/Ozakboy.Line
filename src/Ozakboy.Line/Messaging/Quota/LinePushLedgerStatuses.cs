namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 帳本項目的狀態字串。
/// The status strings of a ledger entry.
/// </summary>
public static class LinePushLedgerStatuses
{
    /// <summary>
    /// 已預留、尚未確認。
    /// Reserved and not yet confirmed.
    /// </summary>
    public const string Reserved = "reserved";

    /// <summary>
    /// 已送出。
    /// Sent.
    /// </summary>
    public const string Sent = "sent";

    /// <summary>
    /// 已釋放(送出失敗、部分未送,或預留逾時)。
    /// Released (the send failed, was partial, or the reservation timed out).
    /// </summary>
    public const string Released = "released";
}
