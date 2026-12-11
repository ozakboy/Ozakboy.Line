using System.Globalization;
using System.Text;
using Ozakboy.Core.Abstractions;
using Ozakboy.Line.Messaging.Messages;

namespace Ozakboy.Line.Liff;

/// <summary>
/// 組出可放進訊息動作的 LIFF 網址(<c>https://liff.line.me/{liffId}/{path}?{query}</c>)。
/// Builds a LIFF URL that can go into a message action (<c>https://liff.line.me/{liffId}/{path}?{query}</c>).
/// </summary>
/// <remarks>
/// <para>
/// 網址刻意<b>不</b>帶 fragment(<c>#</c>):LIFF 會把路徑與查詢字串轉交給端點網址,fragment 則不會,
/// 放了只會讓連結在不同客戶端表現不一。也不支援舊式的 <c>line://app/</c> 網址。
/// The URL never carries a fragment (<c>#</c>): LIFF forwards the path and query string to the endpoint URL but not
/// a fragment, so one would only make the link behave differently across clients. The legacy <c>line://app/</c>
/// form is not supported either.
/// </para>
/// <para>
/// 路徑與查詢字串的每個片段都以 <see cref="Uri.EscapeDataString(string)"/> 編碼,所以呼叫端傳入的是<b>未編碼</b>的原文。
/// Every path segment and query component is encoded with <see cref="Uri.EscapeDataString(string)"/>, so callers
/// pass <b>unencoded</b> text.
/// </para>
/// </remarks>
public static class LineLiffUrl
{
    private const string BaseUrl = "https://liff.line.me/";

    private const int MaxLiffIdLength = 64;

    /// <summary>
    /// 組出 LIFF 網址。
    /// Builds a LIFF URL.
    /// </summary>
    /// <param name="liffId">LIFF ID,格式為 <c>數字-英數字</c>、長度不超過 64。The LIFF ID, in the form <c>digits-alphanumerics</c> and at most 64 characters.</param>
    /// <param name="path">路徑(未編碼);前導的一個 <c>/</c> 會被去掉,<see langword="null"/> 或空白表示不加路徑。The path, unencoded; one leading <c>/</c> is dropped, and <see langword="null"/> or empty adds no path.</param>
    /// <param name="query">查詢參數(未編碼),依傳入順序輸出;值為 <see langword="null"/> 時輸出 <c>key=</c>。The query parameters, unencoded and kept in the order given; a <see langword="null"/> value is written as <c>key=</c>.</param>
    /// <returns>
    /// 成功時為網址;格式不符或結果超過 <see cref="LineMessagingLimits.MaxActionUriLength"/> 時為
    /// <see cref="LineErrorCodes.InvalidLiffUrl"/> 失敗。
    /// The URL on success; a <see cref="LineErrorCodes.InvalidLiffUrl"/> failure for a malformed input or a result
    /// longer than <see cref="LineMessagingLimits.MaxActionUriLength"/>.
    /// </returns>
    public static Result<string> Build(
        string liffId,
        string? path = null,
        IEnumerable<KeyValuePair<string, string?>>? query = null)
    {
        if (!IsValidLiffId(liffId))
        {
            return Fail(string.Create(
                CultureInfo.InvariantCulture,
                $"LIFF ID 必須是「數字-英數字」且不超過 {MaxLiffIdLength} 字,實際是:{(liffId is null ? "(null)" : LineMessageValidation.Quote(liffId))}。The LIFF ID must be digits, a hyphen, then alphanumerics, at most {MaxLiffIdLength} characters."));
        }

        var builder = new StringBuilder(BaseUrl).Append(liffId);

        var pathError = AppendPath(builder, path);
        if (pathError is not null)
        {
            return Fail(pathError);
        }

        var queryError = AppendQuery(builder, query);
        if (queryError is not null)
        {
            return Fail(queryError);
        }

        if (builder.Length > LineMessagingLimits.MaxActionUriLength)
        {
            return Fail(string.Create(
                CultureInfo.InvariantCulture,
                $"組出的網址長度 {builder.Length} 超過動作網址上限 {LineMessagingLimits.MaxActionUriLength}。The built URL is {builder.Length} characters long, over the action URI limit of {LineMessagingLimits.MaxActionUriLength}."));
        }

        return Result.Success(builder.ToString());
    }

    /// <summary>
    /// 檢查 LIFF ID 格式。
    /// Checks the LIFF ID format.
    /// </summary>
    /// <param name="liffId">LIFF ID。The LIFF ID.</param>
    /// <returns>合法為 <see langword="true"/>。<see langword="true"/> when valid.</returns>
    private static bool IsValidLiffId(string? liffId)
    {
        if (string.IsNullOrEmpty(liffId) || liffId.Length > MaxLiffIdLength)
        {
            return false;
        }

        var hyphen = liffId.IndexOf('-', StringComparison.Ordinal);
        if (hyphen <= 0 || hyphen == liffId.Length - 1)
        {
            return false;
        }

        for (var index = 0; index < liffId.Length; index++)
        {
            var character = liffId[index];
            if (index < hyphen)
            {
                if (character is < '0' or > '9')
                {
                    return false;
                }
            }
            else if (index > hyphen && character is not ((>= '0' and <= '9') or (>= 'A' and <= 'Z') or (>= 'a' and <= 'z')))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 把路徑附加到網址;不合規則時回傳說明,合法時回傳 <see langword="null"/>。
    /// Appends the path to the URL, returning an explanation when it is not acceptable and <see langword="null"/>
    /// when it is.
    /// </summary>
    /// <param name="builder">網址組裝器。The URL builder.</param>
    /// <param name="path">路徑。The path.</param>
    /// <returns>問題說明或 <see langword="null"/>。An explanation or <see langword="null"/>.</returns>
    private static string? AppendPath(StringBuilder builder, string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        // 只去掉一個前導斜線:再多的斜線代表空段,要在下面被擋下,而不是被悄悄吃掉。
        // Only one leading slash is dropped: any more mean an empty segment, which must be refused below rather
        // than silently swallowed.
        var trimmed = path[0] == '/' ? path[1..] : path;
        if (trimmed.Length == 0)
        {
            return null;
        }

        if (trimmed.AsSpan().IndexOfAny("#?\\") >= 0)
        {
            return "路徑不可含有 #、? 或反斜線(查詢字串請用 query 參數)。The path must not contain #, ? or a backslash; use the query parameter for a query string.";
        }

        foreach (var segment in trimmed.Split('/'))
        {
            if (segment.Length == 0)
            {
                return "路徑不可含有空段(連續的 / 或結尾的 /)。The path must not contain an empty segment (a doubled or trailing /).";
            }

            if (segment is "." or "..")
            {
                return "路徑不可含有 . 或 .. 段。The path must not contain a . or .. segment.";
            }

            builder.Append('/').Append(Uri.EscapeDataString(segment));
        }

        return null;
    }

    /// <summary>
    /// 把查詢參數附加到網址;不合規則時回傳說明,合法時回傳 <see langword="null"/>。
    /// Appends the query parameters to the URL, returning an explanation when they are not acceptable and
    /// <see langword="null"/> when they are.
    /// </summary>
    /// <param name="builder">網址組裝器。The URL builder.</param>
    /// <param name="query">查詢參數。The query parameters.</param>
    /// <returns>問題說明或 <see langword="null"/>。An explanation or <see langword="null"/>.</returns>
    private static string? AppendQuery(StringBuilder builder, IEnumerable<KeyValuePair<string, string?>>? query)
    {
        if (query is null)
        {
            return null;
        }

        var separator = '?';
        foreach (var pair in query)
        {
            if (string.IsNullOrEmpty(pair.Key))
            {
                return "查詢參數的鍵不可為空。A query key must not be empty.";
            }

            // liff. 開頭的鍵(例如 liff.state)是 LIFF 內部保留,呼叫端放進去會干擾 LIFF 的導向。
            // Keys starting with liff. (liff.state, for one) are reserved by LIFF internally, and a caller's own would
            // interfere with LIFF's routing.
            if (pair.Key.StartsWith("liff.", StringComparison.OrdinalIgnoreCase))
            {
                return "查詢參數的鍵不可以 liff. 開頭(LIFF 內部保留,例如 liff.state)。A query key must not start with liff. (reserved by LIFF, such as liff.state).";
            }

            builder.Append(separator)
                .Append(Uri.EscapeDataString(pair.Key))
                .Append('=')
                .Append(Uri.EscapeDataString(pair.Value ?? string.Empty));
            separator = '&';
        }

        return null;
    }

    /// <summary>
    /// 產生失敗結果。
    /// Builds a failure.
    /// </summary>
    /// <param name="message">說明。The explanation.</param>
    /// <returns>失敗。The failure.</returns>
    private static Result<string> Fail(string message) =>
        Result.Failure<string>(Error.Validation(LineErrorCodes.InvalidLiffUrl, message));
}
