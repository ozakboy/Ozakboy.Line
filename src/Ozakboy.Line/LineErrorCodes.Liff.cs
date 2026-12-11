namespace Ozakboy.Line;

/// <summary>
/// 本套件回傳的錯誤代碼(LIFF 相關)。
/// The error codes this package returns — LIFF related.
/// </summary>
public static partial class LineErrorCodes
{
    /// <summary>
    /// LIFF 應用程式的設定不合規則:網址不是 <c>https://</c>、說明超過 100 字,或新增時缺少必要欄位。
    /// The LIFF app's settings are not acceptable: the URL is not <c>https://</c>, the description exceeds 100
    /// characters, or a field required for creation is missing.
    /// </summary>
    public const string InvalidLiffApp = "line.validation.invalid_liff_app";

    /// <summary>
    /// 組不出合法的 LIFF 網址:LIFF ID 格式不符、路徑含有不允許的內容(<c>#</c>、<c>?</c>、反斜線、
    /// <c>.</c> / <c>..</c> 段、空段)、查詢參數的鍵為空,或結果長度超過 <see cref="LineMessagingLimits.MaxActionUriLength"/>。
    /// A valid LIFF URL cannot be built: the LIFF ID is malformed, the path holds something not allowed (<c>#</c>,
    /// <c>?</c>, a backslash, a <c>.</c> or <c>..</c> segment, an empty segment), a query key is empty, or the result
    /// is longer than <see cref="LineMessagingLimits.MaxActionUriLength"/>.
    /// </summary>
    public const string InvalidLiffUrl = "line.validation.invalid_liff_url";

    /// <summary>
    /// 訊息清單不能交給 <c>liff.shareTargetPicker</c>:則數不在 1~5、含有不支援的訊息型別、帶了快速回覆、
    /// 文字訊息帶了 emojis / quoteToken,或範本 / Flex 內有 URI 以外的動作(含原樣 JSON 而無法逐一檢查的內容)。
    /// The message list cannot go to <c>liff.shareTargetPicker</c>: the count is outside 1 to 5, a message type is
    /// unsupported, a quick reply is attached, a text message carries emojis or a quoteToken, or a template / Flex
    /// layout holds an action other than a URI action (including verbatim JSON that cannot be inspected piece by piece).
    /// </summary>
    public const string InvalidShareTargetPicker = "line.validation.share_target_picker";
}
