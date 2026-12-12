using Ozakboy.Core.Abstractions;
using Ozakboy.Http;
using Ozakboy.Line.Messaging;
using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Tests;

/// <summary>
/// 送出失敗分類規則(<c>LineSendFailureRules</c>)的逐分支測試,以及守門員確實委派給這份規則。
/// Branch-by-branch tests of the send-failure rule, and proof that the guard delegates to it.
/// </summary>
[TestClass]
public sealed class LineSendFailureRulesTests
{
    [TestMethod]
    [DataRow(400, true)]
    [DataRow(401, true)]
    [DataRow(403, true)]
    [DataRow(404, true)]
    [DataRow(408, false)]
    [DataRow(409, true)]
    [DataRow(413, true)]
    [DataRow(429, false)]
    [DataRow(499, true)]
    [DataRow(500, false)]
    [DataRow(503, false)]
    [DataRow(399, false)]
    public void WithStatus_Only4xxExcept408And429_IsDefinitelyNotSent(int status, bool expected)
    {
        // 有狀態碼時,代碼不影響結果。
        Assert.AreEqual(expected, LineSendFailureRules.IsDefinitelyNotSent("line.api.error", status));
        Assert.AreEqual(expected, LineSendFailureRules.IsDefinitelyNotSent(null, status));
        Assert.AreEqual(expected, LineSendFailureRules.IsDefinitelyNotSent(LineErrorCodes.NotConfigured, status));
    }

    [TestMethod]
    [DataRow("line.validation.invalid_message", true)]
    [DataRow("line.validation.x", true)]
    [DataRow("line.not_configured", true)]
    [DataRow("line.api.invalid_response", false)]
    [DataRow("line.api.error", false)]
    [DataRow("http.network", false)]
    [DataRow("http.timeout", false)]
    [DataRow("line.mcp.outbox_send_interrupted", false)]
    [DataRow("line.mcp.image_fetch_failed", false)]
    [DataRow("line.validationx", false)]
    [DataRow(null, false)]
    public void WithoutStatus_OnlyLocalFailuresAreDefinitelyNotSent(string? code, bool expected) =>
        Assert.AreEqual(expected, LineSendFailureRules.IsDefinitelyNotSent(code, null));

    [TestMethod]
    public void ErrorOverload_ReadsTheStatusCodeFromData()
    {
        var rejected = Error.Internal("line.api.error", "x").WithData(HttpErrorDataKeys.StatusCode, 400L);
        var rateLimited = Error.Internal("line.api.error", "x").WithData(HttpErrorDataKeys.StatusCode, 429L);
        var network = Error.Network("http.network", "x");

        Assert.IsTrue(LineSendFailureRules.IsDefinitelyNotSent(rejected));
        Assert.IsFalse(LineSendFailureRules.IsDefinitelyNotSent(rateLimited));
        Assert.IsFalse(LineSendFailureRules.IsDefinitelyNotSent(network));
        Assert.IsTrue(LineSendFailureRules.IsDefinitelyNotSent(Error.Validation("line.validation.invalid_json", "x")));
    }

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
    public void Guard_IsKnownNotSent_AgreesWithTheSharedRule(string code, long? status)
    {
        var error = Error.Internal(code, "x");
        if (status is { } value)
        {
            error = error.WithData(HttpErrorDataKeys.StatusCode, value);
        }

        Assert.AreEqual(
            LineSendFailureRules.IsDefinitelyNotSent(code, status),
            LinePushQuotaGuardExtensions.IsKnownNotSent(error));
    }
}
