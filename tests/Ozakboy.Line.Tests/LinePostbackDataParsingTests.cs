using Microsoft.Extensions.Time.Testing;
using Ozakboy.Line.Messaging.Actions;
using Ozakboy.Line.Postback;

namespace Ozakboy.Line.Tests;

/// <summary>
/// postback 資料解析與組裝(<see cref="LinePostbackData"/>)的測試。
/// Tests for postback data parsing and building (<see cref="LinePostbackData"/>).
/// </summary>
[TestClass]
public sealed class LinePostbackDataParsingTests
{
    private const string InvalidCode = "line.validation.invalid_postback_data";

    private static readonly DateTimeOffset Start = new(2026, 10, 27, 8, 0, 0, TimeSpan.Zero);

    [TestMethod]
    public void RoundTrip_SpecialCharacters_SurviveBuildThenParse()
    {
        var data = LinePostbackData.Empty
            .With("action", "buy")
            .With("名稱", "小明&阿華=好友 100%+1")
            .With("empty", string.Empty)
            .With("nul", null)
            .With("a&b=c", "x y");

        var text = data.ToDataString();
        var parsed = LinePostbackData.Parse(text);

        Assert.IsTrue(parsed.IsSuccess);
        var back = parsed.GetValueOrThrow();
        Assert.AreEqual(5, back.Count);
        CollectionAssert.AreEqual(data.Keys.ToArray(), back.Keys.ToArray(), "順序要保留。");
        Assert.AreEqual("小明&阿華=好友 100%+1", back["名稱"]);
        Assert.AreEqual(string.Empty, back["empty"]);
        Assert.AreEqual(string.Empty, back["nul"]);
        Assert.AreEqual("x y", back["a&b=c"]);
        Assert.AreEqual(text, back.ToDataString());
    }

    [TestMethod]
    public void ToDataString_EscapesKeyAndValue_AndJoinsWithAmpersand()
    {
        var text = LinePostbackData.Empty.With("a b", "c&d").With("k", "+").ToDataString();

        Assert.AreEqual("a%20b=c%26d&k=%2B", text);
        Assert.AreEqual(string.Empty, LinePostbackData.Empty.ToDataString());
    }

    [TestMethod]
    public void With_ReturnsANewInstance_AndLeavesTheOriginalUntouched()
    {
        var original = LinePostbackData.Empty.With("a", "1");
        var extended = original.With("b", "2");

        Assert.AreEqual(1, original.Count);
        Assert.IsFalse(original.ContainsKey("b"));
        Assert.AreEqual(2, extended.Count);
        Assert.AreEqual(0, LinePostbackData.Empty.Count);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("  ")]
    public void With_BlankKey_ThrowsArgumentException(string? key)
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => LinePostbackData.Empty.With(null!, "v"));
        if (key is not null)
        {
            Assert.IsNotNull(Assert.Throws<ArgumentException>(() => LinePostbackData.Empty.With(key, "v")));
        }
    }

    [TestMethod]
    public void With_DuplicateKey_ThrowsArgumentException()
    {
        var data = LinePostbackData.Empty.With("a", "1");

        Assert.ThrowsExactly<ArgumentException>(() => data.With("a", "2"));
    }

    [TestMethod]
    public void Reading_IndexerTryGetValueAndFriends_FollowDictionaryConventions()
    {
        var data = LinePostbackData.Empty.With("a", "1");

        Assert.AreEqual("1", data["a"]);
        Assert.IsTrue(data.TryGetValue("a", out var value));
        Assert.AreEqual("1", value);
        Assert.IsFalse(data.TryGetValue("A", out _), "鍵區分大小寫。");
        Assert.IsNull(data.GetValueOrDefault("zzz"));
        Assert.AreEqual("1", data.GetValueOrDefault("a"));
        Assert.IsTrue(data.ContainsKey("a"));
        Assert.IsFalse(data.ContainsKey("b"));
        Assert.ThrowsExactly<KeyNotFoundException>(() => data["b"]);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    public void Parse_NullOrEmpty_GivesEmptyData(string? text)
    {
        var result = LinePostbackData.Parse(text);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(0, result.GetValueOrThrow().Count);
    }

    [TestMethod]
    [DataRow("a=1&&b=2")]
    [DataRow("&a=1&b=2")]
    [DataRow("a=1&b=2&")]
    [DataRow("&&a=1&&&b=2&&")]
    public void Parse_EmptySegments_AreIgnored(string text)
    {
        var data = LinePostbackData.Parse(text).GetValueOrThrow();

        Assert.AreEqual(2, data.Count);
        Assert.AreEqual("1", data["a"]);
        Assert.AreEqual("2", data["b"]);
    }

    [TestMethod]
    public void Parse_OnlyAmpersands_GivesEmptyData()
    {
        Assert.AreEqual(0, LinePostbackData.Parse("&&&").GetValueOrThrow().Count);
    }

    [TestMethod]
    public void Parse_SegmentWithoutEquals_HasEmptyValue_AndEmptyValueIsLegal()
    {
        var data = LinePostbackData.Parse("flag&a=&b=2").GetValueOrThrow();

        Assert.AreEqual(string.Empty, data["flag"]);
        Assert.AreEqual(string.Empty, data["a"]);
        Assert.AreEqual("2", data["b"]);
    }

    [TestMethod]
    public void Parse_SplitsAtTheFirstEquals()
    {
        var data = LinePostbackData.Parse("expr=a=b=c").GetValueOrThrow();

        Assert.AreEqual("a=b=c", data["expr"]);
    }

    [TestMethod]
    public void Parse_PlusIsLiteral_NotASpace()
    {
        var data = LinePostbackData.Parse("q=a+b&c+d=1&e=%2B").GetValueOrThrow();

        Assert.AreEqual("a+b", data["q"]);
        Assert.AreEqual("1", data["c+d"]);
        Assert.AreEqual("+", data["e"]);
    }

    [TestMethod]
    public void Parse_PercentEscapes_AreDecodedAsUtf8_AndLowerCaseHexIsAccepted()
    {
        var data = LinePostbackData.Parse("name=%E5%B0%8F%e6%98%8E&emoji=%F0%9F%98%80").GetValueOrThrow();

        Assert.AreEqual("小明", data["name"]);
        Assert.AreEqual("😀", data["emoji"]);
    }

    [TestMethod]
    public void Parse_RawNonAsciiText_IsKept()
    {
        var data = LinePostbackData.Parse("名稱=小明").GetValueOrThrow();

        Assert.AreEqual("小明", data["名稱"]);
    }

    [TestMethod]
    [DataRow("=1")]
    [DataRow("a=1&=2")]
    [DataRow("%20=1")]
    [DataRow("%=1")]
    public void Parse_EmptyKey_Fails(string text)
    {
        AssertInvalid(LinePostbackData.Parse(text));
    }

    [TestMethod]
    [DataRow("a=1&a=2")]
    [DataRow("a=1&b=2&a=1")]
    [DataRow("a&a")]
    [DataRow("a=1&%61=2")]
    public void Parse_DuplicateKey_Fails(string text)
    {
        AssertInvalid(LinePostbackData.Parse(text));
    }

    [TestMethod]
    [DataRow("a=%zz")]
    [DataRow("a=%")]
    [DataRow("a=%4")]
    [DataRow("a=%4g")]
    [DataRow("a=100%")]
    [DataRow("%zz=1")]
    [DataRow("a=%E4%B8")]
    [DataRow("a=%E4")]
    [DataRow("a=%FF")]
    [DataRow("a=%C0%AF")]
    [DataRow("a=%ED%A0%80")]
    [DataRow("a=%80")]
    public void Parse_BadEscapeOrInvalidUtf8_Fails(string text)
    {
        AssertInvalid(LinePostbackData.Parse(text));
    }

    [TestMethod]
    public void Parse_LoneSurrogateInInput_Fails()
    {
        AssertInvalid(LinePostbackData.Parse("a=%41\uD800"));
    }

    [TestMethod]
    public void Parse_ErrorMessage_DoesNotEchoTheInput()
    {
        var result = LinePostbackData.Parse("secret-value=%zz");

        Assert.IsNotNull(result.Error);
        Assert.IsFalse(result.Error.Message.Contains("secret-value", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Parse_StagingToken_FailsAndPointsToParseAsync()
    {
        var token = LinePostbackDataToken.Create();

        var result = LinePostbackData.Parse(token);

        AssertInvalid(result);
        StringAssert.Contains(result.Error!.Message, "ParseAsync");
    }

    [TestMethod]
    public async Task ParseAsync_Token_IsFetchedFromTheStoreThenParsed()
    {
        var store = new InMemoryLinePostbackDataStore(clock: new FakeTimeProvider(Start));
        var original = LinePostbackData.Empty.With("action", "buy").With("note", new string('長', 400));
        var token = (await store.StoreAsync(original.ToDataString())).GetValueOrThrow();

        var result = await LinePostbackData.ParseAsync(token, store);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("buy", result.GetValueOrThrow()["action"]);
        Assert.AreEqual(new string('長', 400), result.GetValueOrThrow()["note"]);
    }

    [TestMethod]
    public async Task ParseAsync_NonToken_ParsesDirectlyWithoutTouchingTheStore()
    {
        var store = new InMemoryLinePostbackDataStore(clock: new FakeTimeProvider(Start));

        var result = await LinePostbackData.ParseAsync("a=1", store);
        var empty = await LinePostbackData.ParseAsync(null, store);

        Assert.AreEqual("1", result.GetValueOrThrow()["a"]);
        Assert.AreEqual(0, empty.GetValueOrThrow().Count);
    }

    [TestMethod]
    public async Task ParseAsync_UnknownOrExpiredToken_ReturnsTheStoreFailureAsIs()
    {
        var clock = new FakeTimeProvider(Start);
        var store = new InMemoryLinePostbackDataStore(clock: clock);

        var unknown = await LinePostbackData.ParseAsync(LinePostbackDataToken.Create(), store);
        Assert.IsTrue(unknown.IsFailure);
        Assert.IsNotNull(unknown.Error);
        Assert.AreEqual("line.postback.expired", unknown.Error.Code);

        var token = (await store.StoreAsync("a=1", TimeSpan.FromMinutes(1))).GetValueOrThrow();
        clock.Advance(TimeSpan.FromMinutes(2));
        var expired = await LinePostbackData.ParseAsync(token, store);
        Assert.IsNotNull(expired.Error);
        Assert.AreEqual("line.postback.expired", expired.Error.Code);
    }

    [TestMethod]
    public async Task ParseAsync_NullStore_Throws()
    {
        await Assert.ThrowsExactlyAsync<ArgumentNullException>(() => LinePostbackData.ParseAsync("a=1", null!));
    }

    [TestMethod]
    public void ToAction_LengthBoundary_299And300PassAnd301Fails()
    {
        foreach (var length in new[] { 299, 300 })
        {
            var data = LinePostbackData.Empty.With("k", new string('x', length - 2));
            Assert.AreEqual(length, data.ToDataString().Length);

            var result = data.ToAction("按鈕", "顯示文字");

            Assert.IsTrue(result.IsSuccess);
            var action = result.GetValueOrThrow();
            Assert.AreEqual(data.ToDataString(), action.Data);
            Assert.AreEqual("按鈕", action.Label);
            Assert.AreEqual("顯示文字", action.DisplayText);
        }

        var tooLong = LinePostbackData.Empty.With("k", new string('x', 299));
        Assert.AreEqual(301, tooLong.ToDataString().Length);

        var failure = tooLong.ToAction("按鈕");
        Assert.IsTrue(failure.IsFailure);
        Assert.IsNotNull(failure.Error);
        Assert.AreEqual("line.validation.postback_data_too_long", failure.Error.Code);
    }

    [TestMethod]
    public void ToAction_NoKeys_FailsInsteadOfThrowing()
    {
        var result = LinePostbackData.Empty.ToAction("按鈕");

        AssertInvalidAction(result);
    }

    [TestMethod]
    public async Task ToActionAsync_ShortData_IsInline()
    {
        var store = new InMemoryLinePostbackDataStore(clock: new FakeTimeProvider(Start));
        var data = LinePostbackData.Empty.With("a", "1");

        var result = await data.ToActionAsync(store, "按鈕");

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("a=1", result.GetValueOrThrow().Data);
        Assert.IsFalse(LinePostbackDataToken.IsToken(result.GetValueOrThrow().Data));
    }

    [TestMethod]
    public async Task ToActionAsync_Boundary_300IsInline_301IsStagedAndRoundTrips()
    {
        var clock = new FakeTimeProvider(Start);
        var store = new InMemoryLinePostbackDataStore(clock: clock);

        var atLimit = LinePostbackData.Empty.With("k", new string('x', 298));
        var inline = await atLimit.ToActionAsync(store, "按鈕");
        Assert.AreEqual(300, inline.GetValueOrThrow().Data.Length);
        Assert.IsFalse(LinePostbackDataToken.IsToken(inline.GetValueOrThrow().Data));

        var over = LinePostbackData.Empty.With("k", new string('x', 299)).With("名稱", "小明");
        var staged = await over.ToActionAsync(store, "按鈕", "顯示", TimeSpan.FromMinutes(5));

        Assert.IsTrue(staged.IsSuccess);
        var action = staged.GetValueOrThrow();
        Assert.IsTrue(LinePostbackDataToken.IsToken(action.Data));
        Assert.AreEqual("顯示", action.DisplayText);
        Assert.AreEqual("按鈕", action.Label);

        var restored = await LinePostbackData.ParseAsync(action.Data, store);
        Assert.AreEqual("小明", restored.GetValueOrThrow()["名稱"]);

        clock.Advance(TimeSpan.FromMinutes(6));
        var expired = await LinePostbackData.ParseAsync(action.Data, store);
        Assert.IsTrue(expired.IsFailure);
    }

    [TestMethod]
    public async Task ToActionAsync_StoreLimit_IsReturnedAsTheStoreFailure()
    {
        var store = new InMemoryLinePostbackDataStore(new LinePostbackDataOptions { MaxDataLength = 400 }, new FakeTimeProvider(Start));
        var data = LinePostbackData.Empty.With("k", new string('x', 500));

        var result = await data.ToActionAsync(store, "按鈕");

        Assert.IsTrue(result.IsFailure);
        Assert.IsNotNull(result.Error);
        Assert.AreEqual("line.validation.postback_data_too_long", result.Error.Code);
    }

    [TestMethod]
    public async Task ToActionAsync_NoKeys_Fails_AndNullStoreThrows()
    {
        var store = new InMemoryLinePostbackDataStore(clock: new FakeTimeProvider(Start));

        AssertInvalidAction(await LinePostbackData.Empty.ToActionAsync(store, "按鈕"));
        await Assert.ThrowsExactlyAsync<ArgumentNullException>(() => LinePostbackData.Empty.With("a", "1").ToActionAsync(null!, "按鈕"));
    }

    /// <summary>
    /// 斷言解析結果是 <see cref="LineErrorCodes.InvalidPostbackData"/> 失敗。
    /// Asserts the parse result is an <see cref="LineErrorCodes.InvalidPostbackData"/> failure.
    /// </summary>
    /// <param name="result">結果。The result.</param>
    private static void AssertInvalid(Result<LinePostbackData> result)
    {
        Assert.IsTrue(result.IsFailure);
        Assert.IsNotNull(result.Error);
        Assert.AreEqual(InvalidCode, result.Error.Code);
    }

    /// <summary>
    /// 斷言轉動作的結果是 <see cref="LineErrorCodes.InvalidPostbackData"/> 失敗。
    /// Asserts the to-action result is an <see cref="LineErrorCodes.InvalidPostbackData"/> failure.
    /// </summary>
    /// <param name="result">結果。The result.</param>
    private static void AssertInvalidAction(Result<PostbackAction> result)
    {
        Assert.IsTrue(result.IsFailure);
        Assert.IsNotNull(result.Error);
        Assert.AreEqual(InvalidCode, result.Error.Code);
    }
}
