namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 推播額度月份鍵的公開計算工具,給宿主自己查帳本(例如 EF Core 查詢)時使用。
/// The public month key helper of the push quota, for hosts that query the ledger themselves (an EF Core query,
/// say).
/// </summary>
/// <remarks>
/// LINE 的額度以日本時間(固定 UTC+9)換月,帳本的 <see cref="LinePushLedgerEntry.MonthKey"/> 也是這個口徑;
/// 宿主查表時請用這裡算出的鍵,不要自己用 UTC 或本機時區推算。
/// LINE rolls its quota over at Japan time (a fixed UTC+9) and the ledger's
/// <see cref="LinePushLedgerEntry.MonthKey"/> follows the same rule; when querying the table, use the key computed
/// here rather than working it out in UTC or the local time zone.
/// </remarks>
public static class LinePushQuotaMonths
{
    /// <summary>
    /// 取得某時刻的月份鍵(日本時間)。
    /// Gets the month key of a moment, in Japan time.
    /// </summary>
    /// <param name="instant">時刻(任何偏移)。The moment, with any offset.</param>
    /// <returns><c>yyyy-MM</c>(日本時間);例如 UTC 的 2026-01-31 15:00 是 <c>2026-02</c>。<c>yyyy-MM</c> in Japan time; for example 2026-01-31 15:00 UTC is <c>2026-02</c>.</returns>
    public static string GetMonthKey(DateTimeOffset instant) => LinePushQuotaMonth.Of(instant);
}
