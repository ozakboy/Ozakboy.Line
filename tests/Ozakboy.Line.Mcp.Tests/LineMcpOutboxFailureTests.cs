using System.Reflection;
using Ozakboy.Http;
using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Mcp.Tests;

/// <summary>
/// <see cref="LineMcpOutboxFailure"/> 的判斷表:每個狀態、每種類、每個邊界狀態碼。
/// The decision table of <see cref="LineMcpOutboxFailure"/>: every status, every kind, every boundary status code.
/// </summary>
[TestClass]
public sealed class LineMcpOutboxFailureTests
{
    private static LineMcpOutboxItem Failed(LineMcpOutboxKind kind, string? errorCode, int? httpStatus) =>
        new()
        {
            Id = "x",
            Kind = kind,
            Status = LineMcpOutboxStatus.Failed,
            ErrorCode = errorCode,
            HttpStatus = httpStatus,
        };

    [TestMethod]
    [DataRow(LineMcpOutboxStatus.PendingReview, true)]
    [DataRow(LineMcpOutboxStatus.Rejected, true)]
    [DataRow(LineMcpOutboxStatus.Canceled, true)]
    [DataRow(LineMcpOutboxStatus.Sent, false)]
    [DataRow(LineMcpOutboxStatus.Approved, false)]
    [DataRow((LineMcpOutboxStatus)999, false)]
    public void NonFailedStatuses(LineMcpOutboxStatus status, bool expected) =>
        Assert.AreEqual(expected, LineMcpOutboxFailure.IsDefinitelyNotSent(new LineMcpOutboxItem { Status = status, Kind = LineMcpOutboxKind.Push }));

    [TestMethod]
    public void NullItem_Throws() =>
        Assert.ThrowsExactly<ArgumentNullException>(() => LineMcpOutboxFailure.IsDefinitelyNotSent((LineMcpOutboxItem)null!));

    [TestMethod]
    [DataRow(LineMcpOutboxKind.Push, "line.api.error", 400, true)]
    [DataRow(LineMcpOutboxKind.Push, "line.api.error", 429, false)]
    [DataRow(LineMcpOutboxKind.Push, "line.api.error", 408, false)]
    [DataRow(LineMcpOutboxKind.Push, "line.api.error", 500, false)]
    [DataRow(LineMcpOutboxKind.Multicast, "line.api.error", 403, true)]
    [DataRow(LineMcpOutboxKind.Broadcast, "line.api.error", 503, false)]
    [DataRow(LineMcpOutboxKind.LiffCreate, "line.api.error", 400, true)]
    [DataRow(LineMcpOutboxKind.LiffDelete, "line.api.error", 404, true)]
    [DataRow(LineMcpOutboxKind.LiffDelete, "line.api.error", 500, false)]
    [DataRow(LineMcpOutboxKind.Push, "line.mcp.image_fetch_failed", null, true)]
    [DataRow(LineMcpOutboxKind.Push, "line.validation.invalid_json", null, true)]
    [DataRow(LineMcpOutboxKind.Push, "line.not_configured", null, true)]
    [DataRow(LineMcpOutboxKind.Push, "line.api.invalid_response", null, false)]
    [DataRow(LineMcpOutboxKind.Push, "http.timeout", null, false)]
    [DataRow(LineMcpOutboxKind.Push, "line.mcp.outbox_send_interrupted", null, false)]
    [DataRow(LineMcpOutboxKind.LiffCreate, "line.mcp.outbox_send_interrupted", null, false)]
    public void FailedNonRichMenu_UsesTheCoreRule(LineMcpOutboxKind kind, string code, int? status, bool expected) =>
        Assert.AreEqual(expected, LineMcpOutboxFailure.IsDefinitelyNotSent(Failed(kind, code, status)));

    [TestMethod]
    [DataRow("line.api.error", 400, false)]
    [DataRow("line.api.error", 404, false)]
    [DataRow("line.api.error", 429, false)]
    [DataRow("line.api.error", 500, false)]
    [DataRow("line.mcp.image_fetch_failed", null, true)]
    [DataRow("line.validation.invalid_json", null, true)]
    [DataRow("line.not_configured", null, true)]
    [DataRow("line.api.invalid_response", null, false)]
    [DataRow("http.network", null, false)]
    [DataRow("line.mcp.outbox_send_interrupted", null, false)]
    // 即使代碼是本地失敗,只要 LINE 回過狀態就不算(多步驟可能部分生效)。
    [DataRow("line.mcp.image_fetch_failed", 400, false)]
    public void FailedRichMenu_OnlyLocalFailuresWithoutAStatus(string code, int? status, bool expected) =>
        Assert.AreEqual(expected, LineMcpOutboxFailure.IsDefinitelyNotSent(Failed(LineMcpOutboxKind.RichMenuReplace, code, status)));

    [TestMethod]
    [DataRow(LineMcpOutboxKind.Push)]
    [DataRow(LineMcpOutboxKind.Multicast)]
    [DataRow(LineMcpOutboxKind.Broadcast)]
    [DataRow(LineMcpOutboxKind.RichMenuReplace)]
    [DataRow(LineMcpOutboxKind.LiffCreate)]
    [DataRow(LineMcpOutboxKind.LiffDelete)]
    public void FailedWithoutErrorCode_OldData_IsConservativelyNotDefinite(LineMcpOutboxKind kind) =>
        Assert.IsFalse(LineMcpOutboxFailure.IsDefinitelyNotSent(Failed(kind, null, null)));

    // ---------- Result 多載 ----------

    [TestMethod]
    public void Result_Success_DelegatesToTheItem()
    {
        Assert.IsTrue(LineMcpOutboxFailure.IsDefinitelyNotSent(Result.Success(Failed(LineMcpOutboxKind.Push, "line.api.error", 400))));
        Assert.IsFalse(LineMcpOutboxFailure.IsDefinitelyNotSent(Result.Success(Failed(LineMcpOutboxKind.Push, "line.api.error", 500))));
        Assert.IsFalse(LineMcpOutboxFailure.IsDefinitelyNotSent(Result.Success(new LineMcpOutboxItem { Status = LineMcpOutboxStatus.Sent })));
    }

    [TestMethod]
    public void Result_NotFoundAfterSend_IsNotDefinite_ButPlainNotFoundIs()
    {
        var plain = Error.NotFound(LineErrorCodes.McpOutboxNotFound, "x");
        var afterSend = plain.WithData(LineMcpOutboxErrorDataKeys.SentButNotRecorded, true);

        Assert.IsTrue(LineMcpOutboxFailure.IsDefinitelyNotSent(Result.Failure<LineMcpOutboxItem>(plain)));
        Assert.IsFalse(LineMcpOutboxFailure.IsDefinitelyNotSent(Result.Failure<LineMcpOutboxItem>(afterSend)));
    }

    [TestMethod]
    public void Result_InvalidStatusAndValidation_AreDefinite_OtherCodesAreNot()
    {
        Assert.IsTrue(LineMcpOutboxFailure.IsDefinitelyNotSent(Result.Failure<LineMcpOutboxItem>(Error.Conflict(LineErrorCodes.McpOutboxInvalidStatus, "x"))));
        Assert.IsTrue(LineMcpOutboxFailure.IsDefinitelyNotSent(Result.Failure<LineMcpOutboxItem>(Error.Validation("line.validation.invalid_json", "x"))));
        Assert.IsFalse(LineMcpOutboxFailure.IsDefinitelyNotSent(Result.Failure<LineMcpOutboxItem>(Error.Internal("line.something.unknown", "x"))));
        Assert.IsFalse(LineMcpOutboxFailure.IsDefinitelyNotSent(Result.Failure<LineMcpOutboxItem>(Error.Network("http.network", "x"))));
    }

    // ---------- 與守門員共用同一份規則 ----------

    [TestMethod]
    [DataRow("line.api.error", 400L)]
    [DataRow("line.api.error", 408L)]
    [DataRow("line.api.error", 429L)]
    [DataRow("line.api.error", 499L)]
    [DataRow("line.api.error", 500L)]
    [DataRow("line.api.invalid_response", null)]
    [DataRow("line.validation.invalid_message", null)]
    [DataRow("line.not_configured", null)]
    [DataRow("http.timeout", null)]
    [DataRow("line.mcp.outbox_send_interrupted", null)]
    public void GuardAndMcp_AgreeOnTheSameInput(string code, long? status)
    {
        var error = Error.Internal(code, "x");
        if (status is { } value)
        {
            error = error.WithData(HttpErrorDataKeys.StatusCode, value);
        }

        // 守門員的判斷是 internal:用反射呼叫,確認兩邊對同一個失敗給出同樣的答案。
        var method = typeof(LinePushQuotaGuardExtensions).GetMethod("IsKnownNotSent", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(method);
        var guard = (bool)method.Invoke(null, [error])!;

        var item = Failed(LineMcpOutboxKind.Push, code, (int?)status);
        Assert.AreEqual(guard, LineMcpOutboxFailure.IsDefinitelyNotSent(item));
    }
}
