using Ozakboy.Core.Abstractions;
using Ozakboy.Http;
using Ozakboy.Line.Messaging;

namespace Ozakboy.Line.Mcp.Outbox;

/// <summary>
/// 待發項目送出結果的分類:判斷一則項目是不是「確定沒送出去」(0.6.2)。
/// Classification of an outbox item's send outcome: whether an item is "definitely not sent" (0.6.2).
/// </summary>
/// <remarks>
/// 給宿主在核准後決定推播額度要不要記帳用:確定沒送出才釋放預留,其餘(含結果不明)一律保守記成已送。
/// 與推播額度守門員共用同一份核心規則。
/// For a host deciding after approval whether to count push quota: release the reservation only when definitely
/// not sent, and count everything else (unknown outcomes included) conservatively as sent. It shares one core rule
/// with the push quota guard.
/// </remarks>
public static class LineMcpOutboxFailure
{
    /// <summary>
    /// 判斷一筆項目是不是確定沒有送出去。
    /// Tells whether an item was definitely never sent.
    /// </summary>
    /// <param name="item">待發項目。The outbox item.</param>
    /// <returns>
    /// <see cref="LineMcpOutboxStatus.PendingReview"/> / <see cref="LineMcpOutboxStatus.Rejected"/> /
    /// <see cref="LineMcpOutboxStatus.Canceled"/> 為 <see langword="true"/>(從未嘗試送出);
    /// <see cref="LineMcpOutboxStatus.Sent"/> / <see cref="LineMcpOutboxStatus.Approved"/> 為 <see langword="false"/>;
    /// <see cref="LineMcpOutboxStatus.Failed"/> 依 <see cref="LineMcpOutboxItem.ErrorCode"/> 與
    /// <see cref="LineMcpOutboxItem.HttpStatus"/> 判斷(<c>ErrorCode</c> 為 <see langword="null"/> 的舊資料為 <see langword="false"/>;
    /// 圖文選單替換是多步驟,LINE 回過任何狀態都不算確定沒送)。
    /// <see langword="true"/> for pending, rejected and cancelled items (a send was never attempted);
    /// <see langword="false"/> for sent and approved ones; failed items are judged by
    /// <see cref="LineMcpOutboxItem.ErrorCode"/> and <see cref="LineMcpOutboxItem.HttpStatus"/> (old data whose
    /// <c>ErrorCode</c> is <see langword="null"/> is <see langword="false"/>; a rich menu replacement has several
    /// steps, so any status LINE answered with does not count as definitely not sent).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> 為 <see langword="null"/>。<paramref name="item"/> is <see langword="null"/>.</exception>
    public static bool IsDefinitelyNotSent(LineMcpOutboxItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        switch (item.Status)
        {
            case LineMcpOutboxStatus.PendingReview:
            case LineMcpOutboxStatus.Rejected:
            case LineMcpOutboxStatus.Canceled:
                return true;
            case LineMcpOutboxStatus.Failed:
                break;
            default:
                return false;
        }

        // 舊版寫下的失敗沒有代碼:無從判斷,保守當成已送。
        // A failure written by an older version has no code: it cannot be judged, so it counts as sent.
        if (item.ErrorCode is not { } code)
        {
            return false;
        }

        var isImageFetch = string.Equals(code, LineErrorCodes.McpImageFetchFailed, StringComparison.Ordinal);

        if (item.Kind == LineMcpOutboxKind.RichMenuReplace)
        {
            // 多步驟(建立、上傳圖片、設預設、刪舊):LINE 回過任何狀態都可能已部分生效。
            // Several steps (create, upload image, set default, delete old): any status LINE answered with may mean
            // a partial effect.
            return item.HttpStatus is null
                && (isImageFetch || LineSendFailureRules.IsDefinitelyNotSent(code, null));
        }

        return isImageFetch || LineSendFailureRules.IsDefinitelyNotSent(code, item.HttpStatus);
    }

    /// <summary>
    /// 判斷 <c>ApproveAndSendAsync</c> 的結果是不是確定沒有送出去。
    /// Tells whether the result of <c>ApproveAndSendAsync</c> means the message was definitely never sent.
    /// </summary>
    /// <param name="result">核准的結果。The approval's result.</param>
    /// <returns>
    /// 成功時依回傳的項目判斷(見另一個多載);失敗時:帶 <see cref="LineMcpOutboxErrorDataKeys.SentButNotRecorded"/>
    /// 旗標為 <see langword="false"/>;找不到項目、狀態不允許與 <c>line.validation.*</c>(核准前就失敗)為 <see langword="true"/>;
    /// 其餘為 <see langword="false"/>。
    /// On success, judged by the returned item (see the other overload). On failure: <see langword="false"/> when
    /// the <see cref="LineMcpOutboxErrorDataKeys.SentButNotRecorded"/> flag is present; <see langword="true"/> for
    /// not-found, invalid-status and <c>line.validation.*</c> (it failed before approval); <see langword="false"/>
    /// otherwise.
    /// </returns>
    public static bool IsDefinitelyNotSent(Result<LineMcpOutboxItem> result)
    {
        if (result.IsSuccess)
        {
            return IsDefinitelyNotSent(result.GetValueOrThrow());
        }

        var error = result.Error;
        if (error is null)
        {
            return false;
        }

        if (error.TryGetBoolean(LineMcpOutboxErrorDataKeys.SentButNotRecorded, out var sentButNotRecorded) && sentButNotRecorded)
        {
            return false;
        }

        return string.Equals(error.Code, LineErrorCodes.McpOutboxNotFound, StringComparison.Ordinal)
            || string.Equals(error.Code, LineErrorCodes.McpOutboxInvalidStatus, StringComparison.Ordinal)
            || error.Code.StartsWith("line.validation.", StringComparison.Ordinal);
    }

    /// <summary>
    /// 把一次送出失敗寫進項目(<c>Error</c> / <c>ErrorCode</c> / <c>HttpStatus</c>)。
    /// Writes a send failure into an item (<c>Error</c> / <c>ErrorCode</c> / <c>HttpStatus</c>).
    /// </summary>
    internal static void ApplyFailure(LineMcpOutboxItem item, Error error)
    {
        item.Error = error.Message;
        item.ErrorCode = error.Code;
        item.HttpStatus = error.TryGetInt64(HttpErrorDataKeys.StatusCode, out var status) && status is >= int.MinValue and <= int.MaxValue
            ? (int)status
            : null;
    }

    /// <summary>
    /// 把「送出途中中斷、結果不明」寫進項目。
    /// Writes "interrupted mid-send, outcome unknown" into an item.
    /// </summary>
    internal static void ApplyInterrupted(LineMcpOutboxItem item)
    {
        item.Error = LineMcpOutboxErrors.Interrupted;
        item.ErrorCode = LineErrorCodes.McpOutboxSendInterrupted;
        item.HttpStatus = null;
    }

    /// <summary>
    /// 清掉失敗欄位(成功時用)。
    /// Clears the failure fields (used on success).
    /// </summary>
    internal static void ClearFailure(LineMcpOutboxItem item)
    {
        item.Error = null;
        item.ErrorCode = null;
        item.HttpStatus = null;
    }
}
