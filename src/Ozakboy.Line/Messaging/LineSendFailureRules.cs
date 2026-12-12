using Ozakboy.Core.Abstractions;
using Ozakboy.Http;

namespace Ozakboy.Line.Messaging;

/// <summary>
/// 送出失敗的分類規則:判斷一次失敗是不是「確定沒送出去」(0.6.2)。
/// Send-failure classification rules: whether a failure means "definitely not sent" (0.6.2).
/// </summary>
/// <remarks>
/// 推播額度守門員的包裝與 <c>Ozakboy.Line.Mcp</c> 的待發項目判斷共用這一份規則,
/// 兩邊不得各寫一套,否則額度結算與網站的判斷會在邊界狀態碼上悄悄分歧。
/// The push quota guard's wrappers and <c>Ozakboy.Line.Mcp</c>'s outbox classification share this one rule; the
/// two must not each carry their own copy, or quota settlement and the website's decision would quietly diverge on
/// boundary status codes.
/// </remarks>
internal static class LineSendFailureRules
{
    /// <summary>本地驗證失敗的錯誤代碼前綴。The error code prefix of local validation failures.</summary>
    private const string LocalValidationPrefix = "line.validation.";

    /// <summary>
    /// 依錯誤代碼與 HTTP 狀態碼判斷是不是確定沒送出。
    /// Decides from an error code and an HTTP status whether the message is definitely not sent.
    /// </summary>
    /// <param name="code">錯誤代碼;為 <see langword="null"/> 時一律視為結果不明。The error code; <see langword="null"/> is always treated as unknown.</param>
    /// <param name="httpStatus">LINE 回應的狀態碼;沒有(沒收到回應)為 <see langword="null"/>。LINE's response status, or <see langword="null"/> when no response was received.</param>
    /// <returns>
    /// 確定沒送出為 <see langword="true"/>:有狀態碼時是 4xx 但不含 408 與 429;沒有狀態碼時只有
    /// <see cref="LineErrorCodes.NotConfigured"/> 與 <c>line.validation.*</c>(請求根本沒送出)。
    /// <see langword="true"/> when definitely not sent: with a status, a 4xx other than 408 and 429; without one,
    /// only <see cref="LineErrorCodes.NotConfigured"/> and <c>line.validation.*</c> (no request went out at all).
    /// </returns>
    internal static bool IsDefinitelyNotSent(string? code, long? httpStatus)
    {
        // 有狀態碼就以它為準:LINE 真的回了答案。
        // A status code is decisive: LINE really answered.
        if (httpStatus is { } status)
        {
            return status is >= 400 and < 500 and not 408 and not 429;
        }

        if (code is null)
        {
            return false;
        }

        // 沒有狀態碼:只有本地就擋下的失敗(沒設定、送出前驗證)確定沒送;其餘(網路、逾時、回應異常)不明。
        // No status code: only failures stopped locally (not configured, validation before sending) are known not
        // sent; the rest (network, timeout, a bad response) are unknown.
        return string.Equals(code, LineErrorCodes.NotConfigured, StringComparison.Ordinal)
            || code.StartsWith(LocalValidationPrefix, StringComparison.Ordinal);
    }

    /// <summary>
    /// 從錯誤取出代碼與狀態碼後委派給另一個多載。
    /// Extracts the code and status from an error and delegates to the other overload.
    /// </summary>
    /// <param name="error">失敗內容。The failure.</param>
    /// <returns>確定沒送出為 <see langword="true"/>。<see langword="true"/> when definitely not sent.</returns>
    internal static bool IsDefinitelyNotSent(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);

        long? status = error.TryGetInt64(HttpErrorDataKeys.StatusCode, out var value) ? value : null;
        return IsDefinitelyNotSent(error.Code, status);
    }
}
