namespace Ozakboy.Line;

/// <summary>
/// 本套件回傳的錯誤代碼(推播額度守門員相關)。
/// The error codes this package returns — push quota guard related.
/// </summary>
public static partial class LineErrorCodes
{
    /// <summary>
    /// 推播額度預留請求不合法:分級不在 1~3、類別為空、收件人為空或重複、成本不是正數,
    /// 或提交時給的參數不合法。本地擋下,帳本沒有任何變動。
    /// The push quota reservation request is invalid: the tier is outside 1 to 3, the category is empty, the
    /// recipients are empty or repeated, the cost is not positive, or the arguments of a commit are invalid. It
    /// is refused locally and the ledger is left untouched.
    /// </summary>
    public const string InvalidPushQuotaRequest = "line.validation.invalid_push_quota_request";

    /// <summary>
    /// 推播額度帳本無法使用(檔案損毀、讀寫失敗)。守門員在這種情況下<b>不放行</b>,
    /// 絕不把壞掉的帳本當成空帳本。
    /// The push quota ledger is unavailable (a damaged file, a read or write failure). The guard does <b>not</b>
    /// let anything through in that case, and never treats a damaged ledger as an empty one.
    /// </summary>
    public const string QuotaLedgerUnavailable = "line.quota.ledger_unavailable";

    /// <summary>
    /// 提交時找不到對應的預留紀錄(已被清除,或根本不是這個帳本發出的)。
    /// The reservation to commit cannot be found in the ledger (it was purged, or never came from this ledger).
    /// </summary>
    public const string QuotaReservationNotFound = "line.quota.reservation_not_found";
}
