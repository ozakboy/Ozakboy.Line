using Ozakboy.Line.Liff;

namespace Ozakboy.Line.Tests;

/// <summary>
/// LIFF 網址組裝的測試。
/// Tests for LIFF URL building.
/// </summary>
[TestClass]
public sealed class LineLiffUrlTests
{
    private const string LiffId = "1234567890-AbCdEfGh";

    private static readonly KeyValuePair<string, string?>[] EmptyQuery = [];

    [TestMethod]
    public void Build_IdOnly_GivesTheBareUrl()
    {
        var result = LineLiffUrl.Build(LiffId);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("https://liff.line.me/1234567890-AbCdEfGh", result.GetValueOrThrow());
    }

    [TestMethod]
    [DataRow(null, "https://liff.line.me/1234567890-AbCdEfGh")]
    [DataRow("", "https://liff.line.me/1234567890-AbCdEfGh")]
    [DataRow("/", "https://liff.line.me/1234567890-AbCdEfGh")]
    [DataRow("orders", "https://liff.line.me/1234567890-AbCdEfGh/orders")]
    [DataRow("/orders", "https://liff.line.me/1234567890-AbCdEfGh/orders")]
    [DataRow("orders/42/items", "https://liff.line.me/1234567890-AbCdEfGh/orders/42/items")]
    public void Build_Path_DropsOneLeadingSlash(string? path, string expected)
    {
        var result = LineLiffUrl.Build(LiffId, path);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(expected, result.GetValueOrThrow());
    }

    [TestMethod]
    public void Build_ChinesePathAndQuery_AreEncodedAndPercentTwentyStays()
    {
        var result = LineLiffUrl.Build(
            LiffId,
            "訂單/a b",
            [new("名稱", "小 明&=+"), new("x", null), new("y", string.Empty)]);

        Assert.IsTrue(result.IsSuccess);
        var url = result.GetValueOrThrow();

        // 不能把字串丟進 Uri 再 ToString:那會把 %20 還原成空白。
        // Do not round-trip through Uri.ToString, which turns %20 back into a space.
        Assert.AreEqual(
            "https://liff.line.me/1234567890-AbCdEfGh/%E8%A8%82%E5%96%AE/a%20b?%E5%90%8D%E7%A8%B1=%E5%B0%8F%20%E6%98%8E%26%3D%2B&x=&y=",
            url);
        Assert.IsTrue(url.Contains("%20", StringComparison.Ordinal));
        Assert.IsFalse(url.Contains('#', StringComparison.Ordinal));
        Assert.AreEqual(url, new Uri(url).AbsoluteUri);
    }

    [TestMethod]
    public void Build_Query_KeepsTheGivenOrder()
    {
        var result = LineLiffUrl.Build(LiffId, null, [new("b", "2"), new("a", "1"), new("b", "3")]);

        Assert.AreEqual("https://liff.line.me/1234567890-AbCdEfGh?b=2&a=1&b=3", result.GetValueOrThrow());
    }

    [TestMethod]
    public void Build_EmptyQuery_AddsNoQuestionMark()
    {
        var result = LineLiffUrl.Build(LiffId, "a", EmptyQuery);

        Assert.AreEqual("https://liff.line.me/1234567890-AbCdEfGh/a", result.GetValueOrThrow());
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("abc")]
    [DataRow("123-")]
    [DataRow("-abc")]
    [DataRow("12a-abc")]
    [DataRow("123-ab-c")]
    [DataRow("123-ab c")]
    [DataRow("123-ab/c")]
    [DataRow("123-abç")]
    [DataRow("123456-中文")]
    public void Build_BadLiffId_Fails(string? liffId)
    {
        var result = LineLiffUrl.Build(liffId!);

        AssertInvalid(result);
    }

    [TestMethod]
    public void Build_LiffIdLength_BoundaryIs64()
    {
        var ok = "1-" + new string('a', 62);
        var tooLong = "1-" + new string('a', 63);

        Assert.AreEqual(64, ok.Length);
        Assert.IsTrue(LineLiffUrl.Build(ok).IsSuccess);
        AssertInvalid(LineLiffUrl.Build(tooLong));
    }

    [TestMethod]
    [DataRow("a#b")]
    [DataRow("#")]
    [DataRow("a?b=1")]
    [DataRow("a\\b")]
    [DataRow("..")]
    [DataRow("a/..")]
    [DataRow("a/../b")]
    [DataRow(".")]
    [DataRow("a/./b")]
    [DataRow("a//b")]
    [DataRow("//a")]
    [DataRow("a/")]
    public void Build_BadPath_Fails(string path)
    {
        AssertInvalid(LineLiffUrl.Build(LiffId, path));
    }

    [TestMethod]
    public void Build_EncodedDotsInPath_AreNotTreatedAsTraversal_ButStayEncoded()
    {
        // %2e%2e 是字面的「%2e%2e」文字,會被再編碼成 %252e%252e,不會變成 ..。
        // %2e%2e is literal text and is encoded again as %252e%252e; it never turns into ...
        var result = LineLiffUrl.Build(LiffId, "%2e%2e");

        Assert.AreEqual("https://liff.line.me/1234567890-AbCdEfGh/%252e%252e", result.GetValueOrThrow());
    }

    [TestMethod]
    [DataRow("liff.state")]
    [DataRow("LIFF.State")]
    [DataRow("liff.x")]
    [DataRow("liff.")]
    public void Build_ReservedLiffQueryKey_Fails(string key)
    {
        AssertInvalid(LineLiffUrl.Build(LiffId, null, [new(key, "1")]));
        AssertInvalid(LineLiffUrl.Build(LiffId, null, [new("a", "1"), new(key, "2")]));
    }

    [TestMethod]
    [DataRow("liff")]
    [DataRow("liffstate")]
    [DataRow("xliff.state")]
    public void Build_QueryKeyThatOnlyResemblesTheReservedPrefix_IsAccepted(string key)
    {
        Assert.IsTrue(LineLiffUrl.Build(LiffId, null, [new(key, "1")]).IsSuccess);
    }

    [TestMethod]
    public void Build_EmptyQueryKey_Fails()
    {
        AssertInvalid(LineLiffUrl.Build(LiffId, null, [new(string.Empty, "1")]));
        AssertInvalid(LineLiffUrl.Build(LiffId, null, [new("a", "1"), new(string.Empty, "2")]));
    }

    [TestMethod]
    public void Build_UrlLengthBoundary_Is1000()
    {
        var prefix = "https://liff.line.me/" + LiffId + "/";
        var atLimit = new string('a', LineMessagingLimits.MaxActionUriLength - prefix.Length);

        var ok = LineLiffUrl.Build(LiffId, atLimit);
        Assert.IsTrue(ok.IsSuccess);
        Assert.AreEqual(LineMessagingLimits.MaxActionUriLength, ok.GetValueOrThrow().Length);

        AssertInvalid(LineLiffUrl.Build(LiffId, atLimit + "a"));
    }

    [TestMethod]
    public void Build_EncodingCountsTowardsTheLimit()
    {
        // 一個中文字編碼後是 9 個字元,超長要看編碼後的長度。
        // One Chinese character becomes nine characters once encoded; the limit applies to the encoded length.
        AssertInvalid(LineLiffUrl.Build(LiffId, new string('字', 120)));
    }

    /// <summary>
    /// 斷言結果是 <see cref="LineErrorCodes.InvalidLiffUrl"/> 失敗。
    /// Asserts the result is an <see cref="LineErrorCodes.InvalidLiffUrl"/> failure.
    /// </summary>
    /// <param name="result">結果。The result.</param>
    private static void AssertInvalid(Result<string> result)
    {
        Assert.IsTrue(result.IsFailure);
        Assert.IsNotNull(result.Error);
        Assert.AreEqual("line.validation.invalid_liff_url", result.Error.Code);
    }
}
