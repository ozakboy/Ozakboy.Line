namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 額度基準的來源字串。
/// The strings naming where the quota basis came from.
/// </summary>
public static class LinePushQuotaSources
{
    /// <summary>
    /// 剛從 LINE 查到(或仍在快取期內)。
    /// Freshly read from LINE (or still within the cache period).
    /// </summary>
    public const string Line = "line";

    /// <summary>
    /// LINE 查詢失敗,沿用上一次成功的快照。
    /// The LINE lookup failed and the last successful snapshot is used.
    /// </summary>
    public const string LineSnapshot = "line_snapshot";

    /// <summary>
    /// 用本地設定的月預算與帳本計算。
    /// Computed from the locally configured monthly budget and the ledger.
    /// </summary>
    public const string LocalBudget = "local_budget";

    /// <summary>
    /// 不限量:不分級、不檢查全站剩餘。
    /// Unlimited: no tiers and no site-wide check.
    /// </summary>
    public const string Unlimited = "unlimited";

    /// <summary>
    /// 不明:查不到額度。
    /// Unknown: the quota could not be found out.
    /// </summary>
    public const string Unknown = "unknown";
}
