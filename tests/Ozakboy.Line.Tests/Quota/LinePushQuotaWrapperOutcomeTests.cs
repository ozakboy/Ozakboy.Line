using System.Net;
using Microsoft.Extensions.Options;
using Ozakboy.Core.Abstractions;
using Ozakboy.Http;
using Ozakboy.Line.Messaging.Messages;
using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 便利包裝遇到各種送出結果時,預留該記成已送還是釋放:確定沒送出才釋放,結果不明一律記成已送(寧可多算)。全部離線。
/// How the convenience wrappers settle the reservation for each kind of send outcome: only a known non-send
/// releases, an unknown outcome always counts as sent (better to over-count). Entirely offline.
/// </summary>
[TestClass]
public sealed class LinePushQuotaWrapperOutcomeTests
{
    // ---------- 確定沒送出:釋放 ----------

    [TestMethod]
    [DataRow(HttpStatusCode.BadRequest)]
    [DataRow(HttpStatusCode.Unauthorized)]
    [DataRow(HttpStatusCode.Forbidden)]
    [DataRow(HttpStatusCode.NotFound)]
    [DataRow(HttpStatusCode.UnprocessableEntity)]
    public async Task Push_LineRejectsWith4xx_Releases(HttpStatusCode status)
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        fixture.PushFails = true;
        fixture.PushFailureStatus = status;

        var result = await fixture.Guard.PushWithQuotaAsync(fixture.Messaging, "U1", [new TextMessage("hi")], "test", 1);

        Assert.IsTrue(result.IsFailure);
        Assert.AreEqual(1, fixture.SendRequests);
        var ledger = await fixture.LedgerAsync();
        Assert.AreEqual(1, ledger.Count);
        Assert.AreEqual(LinePushLedgerStatuses.Released, ledger.Single().Status);
    }

    [TestMethod]
    public async Task Push_NotConfigured_NothingIsSent_Releases()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        using var unconfigured = new HttpClient(fixture.Handler);
        var client = new LineMessagingClient(new HttpPipelineClient(unconfigured), Options.Create(new LineMessagingOptions()));

        var result = await fixture.Guard.PushWithQuotaAsync(client, "U1", [new TextMessage("hi")], "test", 1);

        Assert.IsTrue(result.IsFailure);
        Assert.AreEqual(LineErrorCodes.NotConfigured, result.Error!.Code);
        Assert.AreEqual(0, fixture.SendRequests, "憑證不齊一個請求都不送。");
        Assert.AreEqual(LinePushLedgerStatuses.Released, (await fixture.LedgerAsync()).Single().Status);
    }

    [TestMethod]
    public async Task Push_LocalValidationFailure_NothingIsSent_Releases()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);

        var result = await fixture.Guard.PushWithQuotaAsync(fixture.Messaging, "U1", [new TextMessage(new string('a', 5001))], "test", 1);

        Assert.IsTrue(result.IsFailure);
        Assert.IsTrue(result.Error!.Code.StartsWith("line.validation.", StringComparison.Ordinal), result.Error.Code);
        Assert.AreEqual(0, fixture.SendRequests);
        Assert.AreEqual(LinePushLedgerStatuses.Released, (await fixture.LedgerAsync()).Single().Status);
    }

    // ---------- 結果不明:記成已送 ----------

    [TestMethod]
    [DataRow(HttpStatusCode.RequestTimeout)]
    [DataRow(HttpStatusCode.TooManyRequests)]
    [DataRow(HttpStatusCode.InternalServerError)]
    [DataRow(HttpStatusCode.BadGateway)]
    [DataRow(HttpStatusCode.ServiceUnavailable)]
    public async Task Push_Timeout429Or5xx_CountsAsSent(HttpStatusCode status)
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        fixture.PushFails = true;
        fixture.PushFailureStatus = status;

        var result = await fixture.Guard.PushWithQuotaAsync(fixture.Messaging, "U1", [new TextMessage("hi")], "test", 1);

        Assert.IsTrue(result.IsFailure, "呼叫端仍拿到原本的失敗。");
        var ledger = await fixture.LedgerAsync();
        Assert.AreEqual(1, ledger.Count);
        Assert.AreEqual(LinePushLedgerStatuses.Sent, ledger.Single().Status, $"{(int)status} 結果不明,寧可多算。");
    }

    [TestMethod]
    public async Task Push_NetworkErrorWithoutStatusCode_CountsAsSent()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        fixture.PushException = new HttpRequestException("connection reset (test)");

        var result = await fixture.Guard.PushWithQuotaAsync(fixture.Messaging, "U1", [new TextMessage("hi")], "test", 1);

        Assert.IsTrue(result.IsFailure);
        Assert.AreEqual(1, fixture.SendRequests);
        Assert.AreEqual(LinePushLedgerStatuses.Sent, (await fixture.LedgerAsync()).Single().Status);
    }

    [TestMethod]
    public async Task Multicast_5xx_CountsEveryoneAsSent()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        fixture.PushFails = true;
        fixture.PushFailureStatus = HttpStatusCode.ServiceUnavailable;

        var result = await fixture.Guard.MulticastWithQuotaAsync(fixture.Messaging, ["A", "B", "C"], [new TextMessage("hi")], "test", 1);

        Assert.IsTrue(result.IsFailure);
        var ledger = await fixture.LedgerAsync();
        Assert.AreEqual(3, ledger.Count);
        Assert.IsTrue(ledger.All(entry => entry.Status == LinePushLedgerStatuses.Sent));
    }

    // ---------- 分類函式本身 ----------

    [TestMethod]
    [DataRow("400", true)]
    [DataRow("404", true)]
    [DataRow("499", true)]
    [DataRow("408", false)]
    [DataRow("429", false)]
    [DataRow("500", false)]
    [DataRow("503", false)]
    public void IsKnownNotSent_WithStatusCode_OnlyPlain4xxIs(string status, bool expected)
    {
        var error = new Error(LineErrorCodes.ApiError, "x", ErrorCategory.Validation)
        {
            Data = new Dictionary<string, string> { [HttpErrorDataKeys.StatusCode] = status },
        };

        Assert.AreEqual(expected, LinePushQuotaGuardExtensions.IsKnownNotSent(error));
    }

    [TestMethod]
    public void IsKnownNotSent_WithoutStatusCode_OnlyLocalFailuresAre()
    {
        Assert.IsTrue(LinePushQuotaGuardExtensions.IsKnownNotSent(Error.Validation(LineErrorCodes.NotConfigured, "x")));
        Assert.IsTrue(LinePushQuotaGuardExtensions.IsKnownNotSent(Error.Validation(LineErrorCodes.InvalidTemplate, "x")));
        Assert.IsTrue(LinePushQuotaGuardExtensions.IsKnownNotSent(Error.Validation(LineErrorCodes.TooManyMessages, "x")));
        Assert.IsFalse(LinePushQuotaGuardExtensions.IsKnownNotSent(Error.Internal(LineErrorCodes.ApiInvalidResponse, "x")));
        Assert.IsFalse(LinePushQuotaGuardExtensions.IsKnownNotSent(Error.Internal(LineErrorCodes.ApiError, "x")));
        Assert.IsFalse(LinePushQuotaGuardExtensions.IsKnownNotSent(Error.Internal("http.timeout", "x")));
    }

    // ---------- 擲例外 ----------

    [TestMethod]
    public async Task SendThrows_CountsAsSent_ThenRethrowsTheOriginal()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        var guard = new RecordingCommitGuard(fixture.Guard);

        await Assert.ThrowsExactlyAsync<TimeoutException>(() => LinePushQuotaGuardExtensions.SendGuardedAsync(
            guard,
            LinePushReservationRequest.ForPush("U1", "t", 1),
            _ => throw new TimeoutException("send blew up (test)"),
            CancellationToken.None));

        Assert.AreEqual(1, guard.Commits.Count);
        Assert.IsTrue(guard.Commits[0]);
        Assert.AreEqual(LinePushLedgerStatuses.Sent, (await fixture.LedgerAsync()).Single().Status);
    }

    [TestMethod]
    public async Task SendCancelled_CountsAsSent_EvenThoughTheTokenIsCancelled_ThenRethrows()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        using var cts = new CancellationTokenSource();

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => LinePushQuotaGuardExtensions.SendGuardedAsync(
            fixture.Guard,
            LinePushReservationRequest.ForPush("U1", "t", 1),
            _ =>
            {
                cts.Cancel();
                throw new OperationCanceledException(cts.Token);
            },
            cts.Token));

        Assert.AreEqual(LinePushLedgerStatuses.Sent, (await fixture.LedgerAsync()).Single().Status, "提交不受取消影響。");
    }

    [TestMethod]
    public async Task SendThrows_AndCommitThrowsToo_TheOriginalExceptionSurvives()
    {
        using var fixture = new QuotaTestFixture(total: 200, consumption: 0);
        var guard = new RecordingCommitGuard(fixture.Guard) { CommitThrows = true };

        // 若提交的 InvalidOperationException 蓋掉原例外,這裡會是 InvalidOperationException 而不是 TimeoutException。
        // Were the commit's InvalidOperationException to replace the original, this would see that rather than TimeoutException.
        await Assert.ThrowsExactlyAsync<TimeoutException>(() => LinePushQuotaGuardExtensions.SendGuardedAsync(
            guard,
            LinePushReservationRequest.ForPush("U1", "t", 1),
            _ => throw new TimeoutException("send blew up (test)"),
            CancellationToken.None));

        Assert.AreEqual(1, guard.Commits.Count, "提交確實嘗試過了。");
        Assert.IsTrue(guard.Commits[0]);
    }
}
