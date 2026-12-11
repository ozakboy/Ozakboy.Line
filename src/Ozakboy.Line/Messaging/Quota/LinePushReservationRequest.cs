using Ozakboy.Core.Abstractions;

namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 一次推播額度預留請求(不可變)。請用靜態工廠建立。
/// One push quota reservation request (immutable). Create it through the static factories.
/// </summary>
/// <remarks>
/// 工廠本身不擲例外、不驗證;不合法的請求(分級不在 1~3、類別為空、收件人為空或重複、成本不是正數)
/// (成本上限 1,000,000,000)由 <see cref="ILinePushQuotaGuard.TryReserveAsync"/> 回
/// <see cref="LineErrorCodes.InvalidPushQuotaRequest"/>。
/// The factories neither throw nor validate; an invalid request (a tier outside 1 to 3, an empty category,
/// empty or repeated recipients, a non-positive cost or one above 1,000,000,000) is answered by
/// <see cref="ILinePushQuotaGuard.TryReserveAsync"/> with <see cref="LineErrorCodes.InvalidPushQuotaRequest"/>.
/// </remarks>
public sealed class LinePushReservationRequest
{
    /// <summary>
    /// 單次請求成本的上限(10 億則),超過視為不合法;避免荒謬的預估值讓加總溢位。
    /// The cap on one request's cost (one billion messages); anything above is invalid, so an absurd estimate
    /// cannot overflow the sums.
    /// </summary>
    internal const long MaxCost = 1_000_000_000L;

    private LinePushReservationRequest(
        string category,
        int tier,
        IReadOnlyList<string> recipientKeys,
        long cost,
        bool perRecipient)
    {
        Category = category;
        Tier = tier;
        RecipientKeys = recipientKeys;
        Cost = cost;
        PerRecipient = perRecipient;
    }

    /// <summary>
    /// 推播類別(例如 <c>reminder</c>),只用於帳本與統計。
    /// The push category (for example <c>reminder</c>), used for the ledger and statistics only.
    /// </summary>
    public string Category { get; }

    /// <summary>
    /// 重要性分級:1 最重要、3 最不重要。
    /// The importance tier: 1 is the most important and 3 the least.
    /// </summary>
    public int Tier { get; }

    /// <summary>
    /// 收件人鍵(通常是 LINE userId);broadcast / narrowcast 為空清單。
    /// The recipient keys (usually LINE user ids); an empty list for broadcast and narrowcast.
    /// </summary>
    public IReadOnlyList<string> RecipientKeys { get; }

    /// <summary>
    /// 成本(則數)。有收件人鍵的請求,實際成本以放行人數為準。
    /// The cost in messages. For a request with recipient keys, the real cost is the number let through.
    /// </summary>
    public long Cost { get; }

    /// <summary>
    /// 是否逐收件人計算(push / multicast 為 <see langword="true"/>)。
    /// Whether the request is counted per recipient (<see langword="true"/> for push and multicast).
    /// </summary>
    internal bool PerRecipient { get; }

    /// <summary>
    /// 單人推播。
    /// A push to one recipient.
    /// </summary>
    /// <param name="recipientKey">收件人鍵。The recipient key.</param>
    /// <param name="category">類別。The category.</param>
    /// <param name="tier">分級(1~3)。The tier (1 to 3).</param>
    /// <returns>請求。The request.</returns>
    public static LinePushReservationRequest ForPush(string recipientKey, string category, int tier) =>
        new(category, tier, [recipientKey], 1, perRecipient: true);

    /// <summary>
    /// 多人推播;成本等於放行的人數。
    /// A multicast; the cost equals the number of recipients let through.
    /// </summary>
    /// <param name="recipientKeys">收件人鍵清單。The recipient keys.</param>
    /// <param name="category">類別。The category.</param>
    /// <param name="tier">分級(1~3)。The tier (1 to 3).</param>
    /// <returns>請求。The request.</returns>
    public static LinePushReservationRequest ForMulticast(IReadOnlyList<string> recipientKeys, string category, int tier)
    {
        var keys = recipientKeys is null ? [] : recipientKeys.ToArray();
        return new(category, tier, keys, keys.Length, perRecipient: true);
    }

    /// <summary>
    /// 對所有好友廣播;沒有收件人鍵,成本由呼叫端提供(例如好友數)。
    /// A broadcast to every friend; there are no recipient keys and the caller supplies the cost (for example the
    /// friend count).
    /// </summary>
    /// <param name="estimatedRecipients">預估收件人數。The estimated number of recipients.</param>
    /// <param name="category">類別。The category.</param>
    /// <param name="tier">分級(1~3)。The tier (1 to 3).</param>
    /// <returns>請求。The request.</returns>
    public static LinePushReservationRequest ForBroadcast(long estimatedRecipients, string category, int tier) =>
        new(category, tier, [], estimatedRecipients, perRecipient: false);

    /// <summary>
    /// 分眾推播;沒有收件人鍵,成本由呼叫端提供。
    /// A narrowcast; there are no recipient keys and the caller supplies the cost.
    /// </summary>
    /// <param name="estimatedRecipients">預估收件人數。The estimated number of recipients.</param>
    /// <param name="category">類別。The category.</param>
    /// <param name="tier">分級(1~3)。The tier (1 to 3).</param>
    /// <returns>請求。The request.</returns>
    public static LinePushReservationRequest ForNarrowcast(long estimatedRecipients, string category, int tier) =>
        new(category, tier, [], estimatedRecipients, perRecipient: false);

    /// <summary>
    /// 檢查請求是否合法。
    /// Checks that the request is valid.
    /// </summary>
    /// <returns>合法為 <see langword="null"/>,否則為錯誤。<see langword="null"/> when valid, the error otherwise.</returns>
    internal Error? Validate()
    {
        if (Tier is < 1 or > 3)
        {
            return Invalid($"分級必須是 1~3,收到 {Tier}。The tier must be 1 to 3 but was {Tier}.");
        }

        if (string.IsNullOrWhiteSpace(Category))
        {
            return Invalid("類別不可為空。The category must not be empty.");
        }

        // 收件人為空先檢查:ForMulticast(null 或空清單)的成本是 0,不先擋會誤報成「成本必須大於 0」。
        // Empty recipients are checked first: ForMulticast(null or empty) has a cost of 0 and would otherwise be
        // misreported as "the cost must be greater than zero".
        if (PerRecipient && RecipientKeys.Count == 0)
        {
            return Invalid("收件人不可為空。The recipients must not be empty.");
        }

        if (Cost <= 0)
        {
            return Invalid("成本必須大於 0。The cost must be greater than zero.");
        }

        if (Cost > MaxCost)
        {
            return Invalid($"成本不可超過 {MaxCost}。The cost must not exceed {MaxCost}.");
        }

        if (PerRecipient)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in RecipientKeys)
            {
                if (string.IsNullOrWhiteSpace(key))
                {
                    return Invalid("收件人鍵不可為空白。A recipient key must not be blank.");
                }

                if (!seen.Add(key))
                {
                    return Invalid("收件人鍵不可重複。Recipient keys must not repeat.");
                }
            }
        }

        return null;
    }

    private static Error Invalid(string message) => Error.Validation(LineErrorCodes.InvalidPushQuotaRequest, message);
}
