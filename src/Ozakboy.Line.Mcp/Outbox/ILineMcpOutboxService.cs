using Ozakboy.Core.Abstractions;

namespace Ozakboy.Line.Mcp.Outbox;

/// <summary>
/// 對待發項目做決定:核准並送出、退回、取消。
/// Decides what happens to a queued item: approve and send it, reject it, or cancel it.
/// </summary>
/// <remarks>
/// <b>這個介面不會被包成 MCP 工具</b>,而且不該被包。待審制度的整個價值就在於「提案的一方沒有核准權」——
/// 把核准也做成工具,等於讓 AI 自己核准自己的提案,那時佇列只是多了一道手續。
/// 這個介面是給宿主的後台、管理命令或審核頁呼叫的。
/// <b>This interface is not exposed as an MCP tool</b>, and should not be. The whole value of a review queue is
/// that whoever proposes cannot approve; a tool for approving would let the AI approve its own proposals, and the
/// queue would be one extra step and nothing more. This is for a host's admin pages, management commands, or
/// review screens to call.
/// </remarks>
public interface ILineMcpOutboxService
{
    /// <summary>
    /// 核准一筆待審項目並立刻送出。
    /// Approves a pending item and sends it straight away.
    /// </summary>
    /// <param name="id">項目識別碼。The item identifier.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>
    /// 更新後的項目(<see cref="LineMcpOutboxStatus.Sent"/> 或 <see cref="LineMcpOutboxStatus.Failed"/>);
    /// 項目不存在為 <see cref="LineErrorCodes.McpOutboxNotFound"/>、狀態不對為
    /// <see cref="LineErrorCodes.McpOutboxInvalidStatus"/> 的失敗。
    /// The updated item, either <see cref="LineMcpOutboxStatus.Sent"/> or
    /// <see cref="LineMcpOutboxStatus.Failed"/>. A <see cref="LineErrorCodes.McpOutboxNotFound"/> failure when
    /// there is no such item, and a <see cref="LineErrorCodes.McpOutboxInvalidStatus"/> one when its status does
    /// not allow it.
    /// </returns>
    /// <remarks>
    /// 送出失敗時項目記為 <see cref="LineMcpOutboxStatus.Failed"/> 並留下原因,<b>而不是留在待審</b>:
    /// 留在待審的話,下一個看到它的人不知道它已經被試過一次,而重按核准可能是重複發送。
    /// A failed send marks the item <see cref="LineMcpOutboxStatus.Failed"/> with the reason recorded, <b>rather
    /// than leaving it pending</b>: pending, the next person to see it does not know it has already been tried,
    /// and pressing approve again may send it twice.
    /// <para>
    /// 送出途中擲例外(含取消)時,項目會先記成 <see cref="LineMcpOutboxStatus.Failed"/>(<c>ErrorCode</c> 為
    /// <c>line.mcp.outbox_send_interrupted</c>,結果不明)再重擲原例外;失敗時以
    /// <see cref="LineMcpOutboxFailure.IsDefinitelyNotSent(LineMcpOutboxItem)"/> 判斷是否確定沒送出。
    /// If an exception (cancellation included) is thrown while sending, the item is first recorded as
    /// <see cref="LineMcpOutboxStatus.Failed"/> (<c>ErrorCode</c> is <c>line.mcp.outbox_send_interrupted</c>, the
    /// outcome unknown) and the original exception is then rethrown; on failure, use
    /// <see cref="LineMcpOutboxFailure.IsDefinitelyNotSent(LineMcpOutboxItem)"/> to tell whether nothing was sent.
    /// </para>
    /// </remarks>
    Task<Result<LineMcpOutboxItem>> ApproveAndSendAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>
    /// 退回一筆待審項目。
    /// Rejects a pending item.
    /// </summary>
    /// <param name="id">項目識別碼。The item identifier.</param>
    /// <param name="reason">退回理由;可為 <see langword="null"/>。Why, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>更新後的項目。The updated item.</returns>
    Task<Result<LineMcpOutboxItem>> RejectAsync(string id, string? reason = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// 取消一筆待審項目。
    /// Cancels a pending item.
    /// </summary>
    /// <param name="id">項目識別碼。The item identifier.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>更新後的項目。The updated item.</returns>
    /// <remarks>
    /// 只有 <see cref="LineMcpOutboxStatus.PendingReview"/> 的項目可以取消。已送出的訊息收不回來,
    /// 而讓 API 接受一個做不到的請求、再回一個含糊的成功,比明確拒絕更糟。
    /// Only a <see cref="LineMcpOutboxStatus.PendingReview"/> item can be cancelled. A sent message cannot be
    /// recalled, and an API that accepts a request it cannot honour and answers with a vague success is worse
    /// than one that refuses plainly.
    /// </remarks>
    Task<Result<LineMcpOutboxItem>> CancelAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>
    /// 從整個待發佇列抹除某位收件人(宿主刪除會員時呼叫,0.6.1)。
    /// Erases one recipient from the whole outbox, for a host to call when it deletes a member (0.6.1).
    /// </summary>
    /// <param name="userId">要抹除的 LINE userId。The LINE userId to erase.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>
    /// 統計;<paramref name="userId"/> 為空白、或不是 <c>U</c> 加 32 個小寫十六進位字元的格式時為
    /// <see cref="LineErrorCodes.McpOutboxInvalidRecipient"/>,store 不支援原子操作時為
    /// <see cref="LineErrorCodes.McpOutboxRedactUnsupported"/> 的失敗。
    /// 預期內的失敗不擲例外;取消權杖被觸發時可能擲 <see cref="OperationCanceledException"/>。
    /// The tally; a <see cref="LineErrorCodes.McpOutboxInvalidRecipient"/> failure for a blank
    /// <paramref name="userId"/> or one not shaped as <c>U</c> plus 32 lowercase hexadecimal characters, and
    /// <see cref="LineErrorCodes.McpOutboxRedactUnsupported"/> when the store does not support atomic operations.
    /// Expected failures do not throw; a triggered cancellation token may throw
    /// <see cref="OperationCanceledException"/>.
    /// </returns>
    /// <remarks>
    /// <para>
    /// 對<b>每一筆</b>項目:單人推播收件人是該人、或群發的 <c>userIds</c> 含該人,待審的會被取消(群發移除後仍有他人則維持待審,
    /// 只移除該人);其他狀態只遮蔽、狀態不動。另外所有項目的內容 JSON 字串值、摘要與錯誤訊息裡出現的該 userId 字面值,
    /// 一律換成 <see cref="LineMcpOutboxRedaction.RedactedValue"/>。內容無法解析為 JSON 的項目(含重複的屬性名稱)改以原始字串
    /// 序數替換,筆數見 <see cref="LineMcpOutboxRedactResult.UnparsableCount"/>。冪等:再呼叫一次回全 0。
    /// For <b>every</b> item: a pending push to that person, or a pending multicast whose <c>userIds</c> contains
    /// them, is cancelled (a multicast that still has others stays pending with just that person removed); items in
    /// any other status are only masked and keep their status. In addition, every occurrence of the userId in an
    /// item's payload string values, summary and error message is replaced with
    /// <see cref="LineMcpOutboxRedaction.RedactedValue"/>. An item whose payload cannot be parsed as JSON
    /// (duplicate property names included) gets an ordinal replacement on the raw string instead, counted in
    /// <see cref="LineMcpOutboxRedactResult.UnparsableCount"/>. It is idempotent: a second call answers all zeros.
    /// </para>
    /// <para>
    /// <b>保證範圍</b>:回傳之前已經開始的核准、MCP 工具的提案寫入與直送都已完成並被抹除;回傳之後,不會再以原收件人送出既有的紀錄。
    /// 已刪除會員之後的新提案與新直送要由宿主自己阻擋。
    /// <b>Scope of the guarantee</b>: every approval, MCP-tool proposal write and direct send that had started before
    /// it returns has finished and been erased; after it returns, no existing record is sent to the original
    /// recipient. New proposals and direct sends for a member already deleted must be blocked by the host itself.
    /// </para>
    /// <para>
    /// 預設實作回 <see cref="LineErrorCodes.McpOutboxRedactUnsupported"/>,讓既有的自訂實作與 mock 不必修改。
    /// The default implementation answers <see cref="LineErrorCodes.McpOutboxRedactUnsupported"/>, so existing custom
    /// implementations and mocks need no change.
    /// </para>
    /// </remarks>
    Task<Result<LineMcpOutboxRedactResult>> RedactRecipientAsync(string userId, CancellationToken cancellationToken = default) =>
        Task.FromResult<Result<LineMcpOutboxRedactResult>>(Error.Validation(
            LineErrorCodes.McpOutboxRedactUnsupported,
            "這個待發服務不支援抹除收件人。This outbox service does not support erasing a recipient."));
}
