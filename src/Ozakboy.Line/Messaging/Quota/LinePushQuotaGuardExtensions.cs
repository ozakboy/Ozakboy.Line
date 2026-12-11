using Ozakboy.Core.Abstractions;
using Ozakboy.Http;
using Ozakboy.Line.Messaging.Messages;

namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 「先預留、再送出、最後提交」的便利包裝,不改動 <see cref="ILineMessagingClient"/>。
/// Convenience wrappers for "reserve, send, then commit", leaving <see cref="ILineMessagingClient"/> untouched.
/// </summary>
/// <remarks>
/// <para>
/// 收件人鍵就是 LINE userId。
/// The recipient key is the LINE user id.
/// </para>
/// <para>
/// <b>結果不明時記成已送(寧可多算)</b>:額度守門員的目的是不超賣,所以只有「確定沒送出去」才釋放預留。
/// 成功 → 記為已送;LINE 確定拒收(HTTP 4xx,但 408 與 429 除外)、以及請求根本沒送出的本地失敗
/// (<see cref="LineErrorCodes.NotConfigured"/>、<c>line.validation.*</c>)→ 釋放;
/// 其他失敗(沒有狀態碼的網路錯誤與逾時、408、429、5xx、<see cref="LineErrorCodes.ApiInvalidResponse"/> 等,
/// 請求可能已抵達 LINE)→ 仍記為已送;送出擲出例外(含取消)→ 記為已送後把原例外往外丟,
/// 提交本身若再擲例外只會被吞掉,不會蓋掉原例外。代價是偶爾多算幾則,換來月額度不會被「看似失敗、其實已送」的訊息默默超用。
/// <b>An unknown outcome counts as sent (better to over-count)</b>: the guard exists to prevent overselling, so
/// the reservation is released only when the message is known not to have gone out. A success is recorded as sent;
/// a definite refusal by LINE (HTTP 4xx other than 408 and 429) and a local failure where no request was sent at
/// all (<see cref="LineErrorCodes.NotConfigured"/>, <c>line.validation.*</c>) release it; any other failure (a
/// network error or timeout without a status code, 408, 429, 5xx, <see cref="LineErrorCodes.ApiInvalidResponse"/>
/// and so on, where the request may have reached LINE) is still recorded as sent; a send that throws
/// (cancellation included) is recorded as sent and the original exception then propagates, and a commit that
/// throws on top of that is swallowed so it never replaces the original exception. The cost is an occasional
/// over-count; the gain is that the monthly quota is not silently overspent by messages that looked failed but
/// went out.
/// </para>
/// </remarks>
public static class LinePushQuotaGuardExtensions
{
    /// <summary>本地驗證失敗的錯誤代碼前綴。The error code prefix of local validation failures.</summary>
    private const string LocalValidationPrefix = "line.validation.";

    /// <summary>
    /// 單人推播,送出前先經守門員預留額度。
    /// Pushes to one user, reserving quota through the guard first.
    /// </summary>
    /// <param name="guard">守門員。The guard.</param>
    /// <param name="client">Messaging 用戶端。The Messaging client.</param>
    /// <param name="userId">收件人 LINE userId。The recipient's LINE user id.</param>
    /// <param name="messages">訊息。The messages.</param>
    /// <param name="category">類別。The category.</param>
    /// <param name="tier">分級(1~3)。The tier (1 to 3).</param>
    /// <param name="options">送出選項。The send options.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>
    /// 被拒絕時是成功的結果且 <see cref="LineGuardedSendResult.Sent"/> 為 <see langword="false"/>;
    /// 送出失敗時是該失敗(保留原錯誤分類)。
    /// A refusal is a successful result with <see cref="LineGuardedSendResult.Sent"/> <see langword="false"/>; a
    /// failed send is that failure, keeping its error category.
    /// </returns>
    public static async Task<Result<LineGuardedSendResult>> PushWithQuotaAsync(
        this ILinePushQuotaGuard guard,
        ILineMessagingClient client,
        string userId,
        IReadOnlyList<LineMessage> messages,
        string category,
        int tier,
        LinePushOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(messages);

        return await SendGuardedAsync(
            guard,
            LinePushReservationRequest.ForPush(userId, category, tier),
            async _ =>
            {
                var sent = await client.PushAsync(userId, messages, options, cancellationToken).ConfigureAwait(false);
                return sent.IsSuccess ? Result.Success() : Result.Failure(sent.Error!);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 多人推播,只送守門員放行的名單。
    /// Multicasts, sending only to the list the guard lets through.
    /// </summary>
    /// <param name="guard">守門員。The guard.</param>
    /// <param name="client">Messaging 用戶端。The Messaging client.</param>
    /// <param name="userIds">收件人 LINE userId(最多 500)。The recipients' LINE user ids (at most 500).</param>
    /// <param name="messages">訊息。The messages.</param>
    /// <param name="category">類別。The category.</param>
    /// <param name="tier">分級(1~3)。The tier (1 to 3).</param>
    /// <param name="options">送出選項。The send options.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>
    /// 超過 500 人回 <see cref="LineErrorCodes.TooManyRecipients"/>(不預留、不送);其餘同
    /// <see cref="PushWithQuotaAsync"/>。
    /// More than 500 recipients fail with <see cref="LineErrorCodes.TooManyRecipients"/> (nothing is reserved or
    /// sent); otherwise as <see cref="PushWithQuotaAsync"/>.
    /// </returns>
    public static async Task<Result<LineGuardedSendResult>> MulticastWithQuotaAsync(
        this ILinePushQuotaGuard guard,
        ILineMessagingClient client,
        IReadOnlyList<string> userIds,
        IReadOnlyList<LineMessage> messages,
        string category,
        int tier,
        LinePushOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(userIds);
        ArgumentNullException.ThrowIfNull(messages);

        if (userIds.Count > LineMessagingLimits.MulticastRecipients)
        {
            return Result.Failure<LineGuardedSendResult>(Error.Validation(
                LineErrorCodes.TooManyRecipients,
                $"收件人 {userIds.Count} 人,超過單次上限 {LineMessagingLimits.MulticastRecipients}。{userIds.Count} recipients is over the limit of {LineMessagingLimits.MulticastRecipients} per call."));
        }

        return await SendGuardedAsync(
            guard,
            LinePushReservationRequest.ForMulticast(userIds, category, tier),
            decision => client.MulticastAsync(decision.AllowedRecipients, messages, options, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 預留 → 送出 → 提交的共用流程;依「結果不明記成已送」的規則決定提交成已送或釋放。
    /// The shared reserve, send, commit flow; it commits as sent or released by the "an unknown outcome counts as
    /// sent" rule.
    /// </summary>
    /// <param name="guard">守門員。The guard.</param>
    /// <param name="request">預留請求。The reservation request.</param>
    /// <param name="send">實際送出的動作。The action that actually sends.</param>
    /// <param name="cancellationToken">取消權杖(只用於預留;提交一律不受取消影響)。The cancellation token (used for the reservation only; the commit is never affected by cancellation).</param>
    /// <returns>結果。The result.</returns>
    internal static async Task<Result<LineGuardedSendResult>> SendGuardedAsync(
        ILinePushQuotaGuard guard,
        LinePushReservationRequest request,
        Func<LinePushQuotaDecision, Task<Result>> send,
        CancellationToken cancellationToken)
    {
        var reserved = await guard.TryReserveAsync(request, cancellationToken).ConfigureAwait(false);
        if (reserved.IsFailure)
        {
            return Result.Failure<LineGuardedSendResult>(reserved.Error!);
        }

        var decision = reserved.GetValueOrThrow();
        if (!decision.IsAllowed || decision.Reservation is null)
        {
            return Result.Success(new LineGuardedSendResult { Sent = false, Decision = decision });
        }

        Result outcome;
        try
        {
            outcome = await send(decision).ConfigureAwait(false);
        }
        catch
        {
            // 送出擲例外:訊息有沒有出去不明,依規則記為已送(寧可多算),再重擲原例外。提交用 None,免得取消讓預留懸著;
            // 提交若也擲例外就吞掉,不能蓋掉原例外。
            // The send threw: whether the message went out is unknown, so by the rule it counts as sent (better to
            // over-count) and the original exception is rethrown. None is used for the commit so a cancellation
            // cannot strand the reservation; a commit that throws too is swallowed so it cannot replace the original.
            await CommitQuietlyAsync(guard, decision.Reservation).ConfigureAwait(false);
            throw;
        }

        var counted = outcome.IsSuccess || !IsKnownNotSent(outcome.Error!);
        var committed = await guard.CommitAsync(decision.Reservation, counted, CancellationToken.None).ConfigureAwait(false);
        if (outcome.IsFailure)
        {
            return Result.Failure<LineGuardedSendResult>(outcome.Error!);
        }

        // 訊息已送出,提交失敗不能把它說成送出失敗(呼叫端重送會變成重複);把帳本問題放在 CommitError。
        // The message is out, so a failed commit must not be reported as a failed send (a retry would duplicate
        // it); the ledger problem is carried in CommitError.
        return Result.Success(new LineGuardedSendResult
        {
            Sent = true,
            Decision = decision,
            CommitError = committed.IsFailure ? committed.Error : null,
        });
    }

    /// <summary>
    /// 判斷失敗是不是「確定沒送出去」:LINE 確定拒收(HTTP 4xx,408 與 429 除外),或請求根本沒送出的本地失敗。
    /// Tells whether a failure means "known not to have been sent": a definite refusal by LINE (HTTP 4xx other than
    /// 408 and 429), or a local failure where no request went out at all.
    /// </summary>
    /// <param name="error">失敗內容。The failure.</param>
    /// <returns>確定沒送出為 <see langword="true"/>;結果不明(網路、逾時、408、429、5xx、回應格式錯誤等)為 <see langword="false"/>。<see langword="true"/> when known not sent; <see langword="false"/> when the outcome is unknown (network, timeout, 408, 429, 5xx, a malformed response and so on).</returns>
    internal static bool IsKnownNotSent(Error error)
    {
        // 有狀態碼就以它為準:LINE 真的回了答案。
        // A status code is decisive: LINE really answered.
        if (error.TryGetInt64(HttpErrorDataKeys.StatusCode, out var status))
        {
            return status is >= 400 and < 500 and not 408 and not 429;
        }

        // 沒有狀態碼:只有本地就擋下的失敗(沒設定、送出前驗證)確定沒送;其餘(網路、逾時、回應異常)不明。
        // No status code: only failures stopped locally (not configured, validation before sending) are known not
        // sent; the rest (network, timeout, a bad response) are unknown.
        return string.Equals(error.Code, LineErrorCodes.NotConfigured, StringComparison.Ordinal)
            || error.Code.StartsWith(LocalValidationPrefix, StringComparison.Ordinal);
    }

    private static async Task CommitQuietlyAsync(ILinePushQuotaGuard guard, LinePushReservation reservation)
    {
#pragma warning disable CA1031 // 這裡刻意吞掉提交的例外:呼叫端要看到的是送出時的原例外,不是善後的例外。
        try
        {
            await guard.CommitAsync(reservation, true, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // 吞掉:原例外由呼叫端重擲。Swallowed: the caller rethrows the original exception.
        }
#pragma warning restore CA1031
    }
}
