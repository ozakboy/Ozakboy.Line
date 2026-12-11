using Ozakboy.Core.Abstractions;

namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 推播帳本的儲存體。宿主可以用 EF Core 等自行實作,所以介面刻意簡單、容易用 LINQ 實作。
/// The storage of the push ledger. A host may implement it with EF Core or the like, so the interface is kept
/// simple and easy to implement with LINQ.
/// </summary>
/// <remarks>
/// <para>
/// <b>並行保護由守門員負責</b>:守門員在自己的鎖內完成「讀 → 算 → 寫」,所以實作<b>不需要</b>做原子的
/// 「檢查後新增」。實作只需要讓各個方法各自執行緒安全。
/// <b>The guard is responsible for concurrency protection</b>: it does "read, work out, write" inside its own
/// lock, so an implementation need <b>not</b> make check-then-add atomic. Each method only has to be thread-safe
/// on its own.
/// </para>
/// <para>
/// 失敗(讀寫不到、檔案損毀)請回失敗的 Result,建議用 <see cref="LineErrorCodes.QuotaLedgerUnavailable"/>。
/// 守門員遇到失敗一律不放行,絕不當成空帳本。
/// Report failures (cannot read or write, a damaged file) as a failed Result, preferably with
/// <see cref="LineErrorCodes.QuotaLedgerUnavailable"/>. The guard never lets anything through on a failure and
/// never treats it as an empty ledger.
/// </para>
/// <para>
/// 註冊為 singleton,而且會被 singleton 的守門員一直持有。EF Core 實作<b>不可</b>直接注入 scoped 的 DbContext,
/// 請注入 <c>IDbContextFactory&lt;T&gt;</c> 或 <c>IServiceScopeFactory</c>,每次呼叫各建一個新的 scope / context。
/// Register it as a singleton; the singleton guard holds on to it for good. An EF Core implementation must
/// <b>not</b> take a scoped DbContext directly: inject <c>IDbContextFactory&lt;T&gt;</c> or
/// <c>IServiceScopeFactory</c> and create a fresh scope or context on every call.
/// </para>
/// <para>
/// <b>狀態轉移</b>:允許 reserved → sent、reserved → released、released → sent(逾時釋放後訊息其實送出了,帳要補回來);
/// sent 不會被改回其他狀態(守門員不會呼叫)。<see cref="UpdateStatusAsync"/> 照單全收,<b>不得自行依原狀態過濾</b>
/// —— 該不該改由守門員判斷。
/// <b>State transitions</b>: reserved → sent, reserved → released and released → sent are allowed (the message
/// went out after the reservation had timed out, so the books must be corrected); a sent record is never moved
/// back (the guard never asks). <see cref="UpdateStatusAsync"/> applies what it is told and <b>must not filter by
/// the previous status itself</b> — whether to change is the guard's call.
/// </para>
/// <para>
/// <b>逾時預留是被動釋放</b>:只有在下一次 <c>TryReserveAsync</c> / <c>GetStatusAsync</c> 時才呼叫
/// <see cref="ReleaseExpiredAsync"/>,沒有背景計時器。直接查表統計用量的人,要自行濾掉
/// <c>CreatedAt ≤ 現在 − ReservationTimeout</c> 的 reserved 紀錄。
/// <b>Timed-out reservations are released passively</b>: <see cref="ReleaseExpiredAsync"/> is called only on the
/// next <c>TryReserveAsync</c> / <c>GetStatusAsync</c>, with no background timer. Anyone totalling usage by
/// querying the table directly must filter out reserved records with <c>CreatedAt ≤ now − ReservationTimeout</c>
/// themselves.
/// </para>
/// <para>
/// 其他約定:<see cref="GetRecipientUsageAsync"/> 應為每個傳入的鍵都回一筆(沒有紀錄為 0;守門員對漏回的鍵也視為 0);
/// <see cref="ReleaseExpiredAsync"/> 跨所有月份,不限本月;broadcast / narrowcast 的紀錄
/// (<see cref="LinePushLedgerEntry.RecipientKey"/> 為 <see langword="null"/>)不計入任何人的每人上限;
/// 跨月的預留算在<b>預留當月</b>(<see cref="LinePushLedgerEntry.MonthKey"/> 不會因為提交時已換月而改變)。
/// Other conventions: <see cref="GetRecipientUsageAsync"/> should return an entry for every key passed in (0 when
/// there are no records; the guard also treats a key left out as 0); <see cref="ReleaseExpiredAsync"/> spans all
/// months, not just the current one; broadcast and narrowcast records
/// (<see cref="LinePushLedgerEntry.RecipientKey"/> <see langword="null"/>) count toward no one's per-person cap;
/// a reservation that crosses a month boundary counts in the month it was <b>reserved</b> in
/// (<see cref="LinePushLedgerEntry.MonthKey"/> does not change because the month rolled over before the commit).
/// </para>
/// <para>
/// SQLite 提醒:EF Core 的 SQLite 提供者無法把 <see cref="DateTimeOffset"/> 的比較(例如 <c>CreatedAt &lt;= createdBefore</c>)
/// 轉成 SQL,會在執行期擲例外;請改存 UTC ticks / <c>DateTime</c> 欄位,或把比較拉到記憶體做。
/// A SQLite note: EF Core's SQLite provider cannot translate <see cref="DateTimeOffset"/> comparisons (such as
/// <c>CreatedAt &lt;= createdBefore</c>) to SQL and throws at run time; store UTC ticks or a <c>DateTime</c>
/// column instead, or do the comparison in memory.
/// </para>
/// </remarks>
public interface ILinePushLedgerStore
{
    /// <summary>
    /// 新增紀錄。
    /// Adds records.
    /// </summary>
    /// <param name="entries">紀錄。The records.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>結果。The result.</returns>
    Task<Result> AddAsync(IReadOnlyList<LinePushLedgerEntry> entries, CancellationToken cancellationToken = default);

    /// <summary>
    /// 把指定識別碼的紀錄改成某狀態並更新時間(不論原狀態)。
    /// Sets the records with the given ids to a status and updates their time (whatever the previous status).
    /// </summary>
    /// <param name="entryIds">識別碼。The ids.</param>
    /// <param name="status">新狀態。The new status.</param>
    /// <param name="updatedAt">更新時間。The update time.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>實際更新的筆數。The number of records actually updated.</returns>
    Task<Result<int>> UpdateStatusAsync(
        IReadOnlyCollection<string> entryIds,
        string status,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 列出某月份鍵的所有紀錄。
    /// Lists every record of a month key.
    /// </summary>
    /// <param name="monthKey">月份鍵 <c>yyyy-MM</c>。The month key.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>紀錄。The records.</returns>
    Task<Result<IReadOnlyList<LinePushLedgerEntry>>> ListMonthAsync(
        string monthKey,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 批次取得各收件人某月的成本合計(已送,加上選擇性的預留中)。
    /// Gets, in one batch, each recipient's cost total for a month (sent, plus reserved when asked).
    /// </summary>
    /// <param name="recipientKeys">收件人鍵。The recipient keys.</param>
    /// <param name="monthKey">月份鍵。The month key.</param>
    /// <param name="includeReserved">是否把預留中也算進去。Whether reserved records count too.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>每個傳入的收件人鍵都有一筆(沒有紀錄為 0)。An entry for every key passed in (0 when it has no records).</returns>
    Task<Result<IReadOnlyDictionary<string, long>>> GetRecipientUsageAsync(
        IReadOnlyCollection<string> recipientKeys,
        string monthKey,
        bool includeReserved,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 把「預留中且建立時間 ≤ <paramref name="createdBefore"/>」的紀錄改成已釋放。
    /// Sets reserved records created at or before <paramref name="createdBefore"/> to released.
    /// </summary>
    /// <param name="createdBefore">建立時間的上界(含)。The inclusive upper bound of the creation time.</param>
    /// <param name="updatedAt">更新時間。The update time.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>釋放的筆數。The number released.</returns>
    Task<Result<int>> ReleaseExpiredAsync(
        DateTimeOffset createdBefore,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 刪除月份鍵小於指定值的紀錄,避免帳本無限成長。
    /// Deletes records whose month key is below the given one, so the ledger does not grow without bound.
    /// </summary>
    /// <param name="monthKey">月份鍵(不含)。The month key (exclusive).</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>刪除的筆數。The number deleted.</returns>
    Task<Result<int>> PurgeBeforeAsync(string monthKey, CancellationToken cancellationToken = default);
}
