namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 每位收件人每月可收推播則數上限的政策,由宿主實作(例如依會員等級回 4 / 8 / 15)。
/// The policy of how many pushes one recipient may receive a month, implemented by the host (for example
/// answering 4, 8 or 15 by membership level).
/// </summary>
/// <remarks>
/// <para>
/// 沒有註冊時沒有每人上限。實作必須能在 singleton 的守門員裡使用(不要依賴 scoped 服務):
/// 需要資料庫時請注入 <c>IDbContextFactory&lt;T&gt;</c> 或 <c>IServiceScopeFactory</c>,每次呼叫建新的 scope。
/// Without a registration there is no per-person cap. The implementation must be usable from the singleton
/// guard (do not depend on scoped services): when it needs a database, inject <c>IDbContextFactory&lt;T&gt;</c> or
/// <c>IServiceScopeFactory</c> and create a new scope on each call.
/// </para>
/// <para>
/// 守門員對分級 2、3 的每位收件人<b>逐人</b>呼叫一次(multicast 最多 500 次),而且是在守門員的鎖<b>之外</b>呼叫。
/// 建議宿主自行快取(例如依會員等級的記憶體快取),不要每次都查資料庫;實作擲出的例外會直接往外傳給
/// <see cref="ILinePushQuotaGuard.TryReserveAsync"/> 的呼叫端。
/// For tiers 2 and 3 the guard calls it <b>once per recipient</b> (up to 500 times for a multicast), and does so
/// <b>outside</b> the guard's lock. The host is advised to cache on its own (an in-memory cache by membership level,
/// say) rather than hit the database every time; an exception thrown by the implementation propagates straight to
/// the caller of <see cref="ILinePushQuotaGuard.TryReserveAsync"/>.
/// </para>
/// </remarks>
public interface ILinePushRecipientPolicy
{
    /// <summary>
    /// 取得某位收件人本月的推播上限。
    /// Gets one recipient's push cap for the month.
    /// </summary>
    /// <param name="recipientKey">收件人鍵。The recipient key.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>上限則數;<see langword="null"/> 表示不設上限。The cap, or <see langword="null"/> for no cap.</returns>
    ValueTask<int?> GetMonthlyCapAsync(string recipientKey, CancellationToken cancellationToken = default);
}
