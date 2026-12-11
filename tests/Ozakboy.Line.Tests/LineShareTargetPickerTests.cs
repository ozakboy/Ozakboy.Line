using System.Text.Json;
using Ozakboy.Line.Liff;
using Ozakboy.Line.Messaging.Actions;
using Ozakboy.Line.Messaging.Messages;
using Ozakboy.Line.Messaging.Messages.Flex;
using Ozakboy.Line.Messaging.Messages.Imagemap;
using Ozakboy.Line.Messaging.Messages.Template;

namespace Ozakboy.Line.Tests;

/// <summary>
/// shareTargetPicker 訊息檢查與序列化的測試。
/// Tests for share target picker message checking and serialisation.
/// </summary>
[TestClass]
public sealed class LineShareTargetPickerTests
{
    private const string ErrorCode = "line.validation.share_target_picker";

    [TestMethod]
    public void Validate_NullList_Fails()
    {
        AssertShare(LineShareTargetPicker.Validate(null!), "null");
    }

    [TestMethod]
    public void Validate_NullElement_Fails_AndNamesTheMessage()
    {
        AssertShare(LineShareTargetPicker.Validate([new TextMessage("a"), null!]), "messages[1]");
    }

    [TestMethod]
    public void Validate_CountBoundaries_ZeroAndSixFail_OneAndFivePass()
    {
        AssertShare(LineShareTargetPicker.Validate([]), "0");
        AssertShare(LineShareTargetPicker.Validate(Texts(6)), "6");

        Assert.IsTrue(LineShareTargetPicker.Validate(Texts(1)).IsSuccess);
        Assert.IsTrue(LineShareTargetPicker.Validate(Texts(5)).IsSuccess);
    }

    [TestMethod]
    public void Validate_EverySupportedType_Passes()
    {
        LineMessage[] first =
        [
            new TextMessage("hi"),
            new ImageMessage("https://example.com/a.jpg", "https://example.com/p.jpg"),
            new VideoMessage("https://example.com/v.mp4", "https://example.com/p.jpg"),
            new AudioMessage("https://example.com/a.m4a", 1000),
            new LocationMessage("標題", "地址", 25.03, 121.56),
        ];
        LineMessage[] second =
        [
            new TemplateMessage("alt", new ConfirmTemplate("?", new UriAction("https://example.com/y") { Label = "是" }, new UriAction("https://example.com/n") { Label = "否" })),
            new FlexMessage("alt", new FlexBubble { Body = Vertical(new FlexText("x")) }),
        ];

        Assert.IsTrue(LineShareTargetPicker.Validate(first).IsSuccess);
        Assert.IsTrue(LineShareTargetPicker.Validate(second).IsSuccess);
    }

    [TestMethod]
    public void Validate_UnsupportedTypes_Fail()
    {
        using var rawDocument = JsonDocument.Parse("""{"type":"text","text":"x"}""");

        LineMessage[] unsupported =
        [
            new StickerMessage("1", "1"),
            new ImagemapMessage("https://example.com/m", "alt", 700)
            {
                Actions = { new ImagemapMessageAction("右邊", new LineImagemapArea(520, 0, 520, 700)) },
            },
            new TextV2Message("hello"),
            new RawMessage(rawDocument.RootElement),
        ];

        foreach (var message in unsupported)
        {
            AssertShare(LineShareTargetPicker.Validate([new TextMessage("ok"), message]), "messages[1]");
        }
    }

    [TestMethod]
    public void Validate_OwnValidationFailure_IsReturnedAsIs()
    {
        var tooLong = new TextMessage(new string('a', LineMessagingLimits.MaxTextLength + 1));

        var result = LineShareTargetPicker.Validate([tooLong]);

        Assert.IsTrue(result.IsFailure);
        Assert.IsNotNull(result.Error);
        Assert.AreEqual("line.validation.invalid_message", result.Error.Code);
    }

    [TestMethod]
    public void Validate_QuickReply_Fails()
    {
        var message = new TextMessage("hi")
        {
            QuickReply = new LineQuickReply { Items = { new LineQuickReplyItem(new MessageAction("好")) } },
        };

        AssertShare(LineShareTargetPicker.Validate([message]), "messages[0]");

        var image = new ImageMessage("https://example.com/a.jpg", "https://example.com/p.jpg")
        {
            QuickReply = new LineQuickReply { Items = { new LineQuickReplyItem(new MessageAction("好")) } },
        };
        AssertShare(LineShareTargetPicker.Validate([new TextMessage("a"), image]), "messages[1]");
    }

    [TestMethod]
    public void Validate_TextEmojis_Fails()
    {
        var message = new TextMessage("$ hi");
        message.Emojis.Add(new LineTextEmoji(0, "5ac1bfd5040ab15980c9b435", "001"));

        AssertShare(LineShareTargetPicker.Validate([message]), "emojis");
    }

    [TestMethod]
    public void Validate_TextQuoteToken_Fails()
    {
        AssertShare(LineShareTargetPicker.Validate([new TextMessage("hi") { QuoteToken = "q-1" }]), "quoteToken");
    }

    [TestMethod]
    public void Validate_ButtonsTemplate_NonUriActions_FailAtTheRightPosition()
    {
        var uri = new UriAction("https://example.com") { Label = "開啟" };

        var postback = new ButtonsTemplate("t") { Actions = { uri, new PostbackAction("a=1") { Label = "p" } } };
        AssertShare(LineShareTargetPicker.Validate([Template(postback)]), "messages[0].template.actions[1]");

        var message = new ButtonsTemplate("t") { Actions = { new MessageAction("hi") { Label = "m" } } };
        AssertShare(LineShareTargetPicker.Validate([new TextMessage("x"), Template(message)]), "messages[1].template.actions[0]");

        var defaultAction = new ButtonsTemplate("t") { DefaultAction = new PostbackAction("a=1"), Actions = { uri } };
        AssertShare(LineShareTargetPicker.Validate([Template(defaultAction)]), "template.defaultAction");

        var allUri = new ButtonsTemplate("t") { DefaultAction = uri, Actions = { uri } };
        Assert.IsTrue(LineShareTargetPicker.Validate([Template(allUri)]).IsSuccess);
    }

    [TestMethod]
    public void Validate_ConfirmTemplate_NonUriAction_Fails()
    {
        var confirm = new ConfirmTemplate("?", new UriAction("https://example.com") { Label = "是" }, new MessageAction("否"));

        AssertShare(LineShareTargetPicker.Validate([Template(confirm)]), "messages[0].template.actions[1]");
    }

    [TestMethod]
    public void Validate_CarouselTemplate_ChecksEveryColumn()
    {
        var uri = new UriAction("https://example.com") { Label = "開啟" };
        var carousel = new CarouselTemplate();
        carousel.Columns.Add(new CarouselColumn("a") { Actions = { uri, uri, uri } });
        carousel.Columns.Add(new CarouselColumn("b") { Actions = { uri, uri, new PostbackAction("a=1") { Label = "p" } } });

        AssertShare(LineShareTargetPicker.Validate([Template(carousel)]), "messages[0].template.columns[1].actions[2]");

        var defaultAction = new CarouselTemplate();
        defaultAction.Columns.Add(new CarouselColumn("a") { DefaultAction = new MessageAction("x"), Actions = { uri } });
        AssertShare(LineShareTargetPicker.Validate([Template(defaultAction)]), "columns[0].defaultAction");

        var allUri = new CarouselTemplate();
        allUri.Columns.Add(new CarouselColumn("a") { DefaultAction = uri, Actions = { uri } });
        allUri.Columns.Add(new CarouselColumn("b") { Actions = { uri } });
        Assert.IsTrue(LineShareTargetPicker.Validate([Template(allUri)]).IsSuccess);
    }

    [TestMethod]
    public void Validate_ImageCarouselTemplate_ChecksEveryColumn()
    {
        var uri = new UriAction("https://example.com") { Label = "開啟" };
        var carousel = new ImageCarouselTemplate();
        carousel.Columns.Add(new ImageCarouselColumn("https://example.com/a.jpg", uri));
        carousel.Columns.Add(new ImageCarouselColumn("https://example.com/b.jpg", new PostbackAction("a=1") { Label = "p" }));

        AssertShare(LineShareTargetPicker.Validate([Template(carousel)]), "messages[0].template.columns[1].action");

        carousel.Columns.RemoveAt(1);
        Assert.IsTrue(LineShareTargetPicker.Validate([Template(carousel)]).IsSuccess);
    }

    [TestMethod]
    public void Validate_Flex_DeeplyNestedBox_PostbackAction_Fails()
    {
        var nested = Vertical(
            new FlexText("a"),
            Vertical(
                new FlexText("b"),
                Vertical(new FlexText("c"), new FlexText("d") { Action = new PostbackAction("a=1") { Label = "p" } })));

        var result = LineShareTargetPicker.Validate([new TextMessage("x"), new FlexMessage("alt", new FlexBubble { Body = nested })]);

        AssertShare(result, "messages[1].flex.body.contents[1].contents[1].contents[1].action");
    }

    [TestMethod]
    public void Validate_Flex_EveryComponentKind_ChecksItsAction()
    {
        var bad = new MessageAction("hi") { Label = "m" };

        AssertShare(Flex(new FlexBubble { Action = bad, Body = Vertical(new FlexText("x")) }), "messages[0].flex.action");
        AssertShare(Flex(new FlexBubble { Body = Vertical(new FlexButton(bad)) }), ".body.contents[0].action");
        AssertShare(Flex(new FlexBubble { Body = Vertical(new FlexImage("https://example.com/a.png") { Action = bad }) }), ".body.contents[0].action");
        AssertShare(Flex(new FlexBubble { Body = Vertical(new FlexText("t") { Action = bad }) }), ".body.contents[0].action");
        AssertShare(Flex(new FlexBubble { Body = new FlexBox { Layout = FlexLayout.Vertical, Action = bad, Contents = [new FlexText("t")] } }), "messages[0].flex.body.action");
        AssertShare(Flex(new FlexBubble { Header = Vertical(new FlexButton(bad)) }), ".header.contents[0].action");
        AssertShare(Flex(new FlexBubble { Footer = Vertical(new FlexButton(bad)) }), ".footer.contents[0].action");
        AssertShare(Flex(new FlexBubble { Hero = new FlexImage("https://example.com/a.png") { Action = bad } }), ".hero.action");

        var video = new FlexVideo("https://example.com/v.mp4", "https://example.com/p.png", new FlexImage("https://example.com/a.png") { Action = bad })
        {
            Action = new UriAction("https://example.com"),
        };
        AssertShare(Flex(new FlexBubble { Hero = video }), ".hero.altContent.action");

        var badVideoAction = new FlexVideo("https://example.com/v.mp4", "https://example.com/p.png", new FlexImage("https://example.com/a.png"))
        {
            Action = new UriAction("https://example.com"),
        };
        Assert.IsTrue(Flex(new FlexBubble { Hero = badVideoAction }).IsSuccess);
    }

    [TestMethod]
    public void Validate_Flex_Carousel_ChecksEveryBubble()
    {
        var carousel = new FlexCarousel
        {
            Contents =
            [
                new FlexBubble { Body = Vertical(new FlexText("a")) },
                new FlexBubble { Body = Vertical(new FlexButton(new PostbackAction("a=1") { Label = "p" })) },
            ],
        };

        AssertShare(LineShareTargetPicker.Validate([new FlexMessage("alt", carousel)]), "messages[0].flex.contents[1].body.contents[0].action");
    }

    [TestMethod]
    public void Validate_Flex_AllUriActions_Passes()
    {
        var uri = new UriAction("https://example.com") { Label = "開啟" };
        var bubble = new FlexBubble
        {
            Action = uri,
            Hero = new FlexImage("https://example.com/a.png") { Action = uri },
            Body = Vertical(
                new FlexText("a") { Action = uri },
                Vertical(new FlexButton(uri), new FlexIcon("https://example.com/i.png"), new FlexSeparator(), new FlexFiller())),
            Footer = new FlexBox { Layout = FlexLayout.Horizontal, Action = uri, Contents = [new FlexButton(uri)] },
        };

        Assert.IsTrue(Flex(bubble).IsSuccess);
    }

    [TestMethod]
    public void Validate_Flex_RawContent_Fails()
    {
        using var document = JsonDocument.Parse("""{"type":"bubble","body":{"type":"box","layout":"vertical","contents":[{"type":"text","text":"x"}]}}""");

        // 原樣 JSON 的版面。
        // A verbatim JSON layout.
        AssertShare(LineShareTargetPicker.Validate([new FlexMessage("alt", document.RootElement)]), "messages[0].flex");

        // 強型別版面裡夾一個原樣元件。
        // A raw component inside a typed layout.
        using var component = JsonDocument.Parse("""{"type":"text","text":"x"}""");
        AssertShare(Flex(new FlexBubble { Body = Vertical(new RawFlexComponent(component.RootElement)) }), ".body.contents[0]");

        // 原樣容器。
        // A raw container.
        using var container = JsonDocument.Parse("""{"type":"bubble","body":{"type":"box","layout":"vertical","contents":[{"type":"text","text":"x"}]}}""");
        AssertShare(LineShareTargetPicker.Validate([new FlexMessage("alt", new RawFlexContainer(container.RootElement))]), "messages[0].flex");
    }

    [TestMethod]
    public void Validate_Flex_RawAction_Fails()
    {
        using var document = JsonDocument.Parse("""{"type":"postback","data":"a=1"}""");

        AssertShare(
            Flex(new FlexBubble { Body = Vertical(new FlexButton(new RawAction(document.RootElement))) }),
            ".body.contents[0].action");
    }

    [TestMethod]
    public void Validate_ErrorMessage_DoesNotRepeatUserContent()
    {
        var secret = "SECRET-PAYLOAD-123";
        var result = LineShareTargetPicker.Validate([Template(new ButtonsTemplate(secret) { Actions = { new PostbackAction(secret) { Label = "p" } } })]);

        Assert.IsTrue(result.IsFailure);
        Assert.IsNotNull(result.Error);
        Assert.IsFalse(result.Error.Message.Contains(secret, StringComparison.Ordinal));
    }

    [TestMethod]
    public void Serialize_ValidList_IsAJsonArrayOfTheRightLength()
    {
        var result = LineShareTargetPicker.Serialize(
        [
            new TextMessage("你好 <b> & 'x'"),
            new ImageMessage("https://example.com/a.jpg", "https://example.com/p.jpg"),
            Template(new ButtonsTemplate("t") { Actions = { new UriAction("https://example.com") { Label = "開啟" } } }),
        ]);

        Assert.IsTrue(result.IsSuccess);
        using var document = JsonDocument.Parse(result.GetValueOrThrow());
        Assert.AreEqual(JsonValueKind.Array, document.RootElement.ValueKind);
        Assert.AreEqual(3, document.RootElement.GetArrayLength());
        Assert.AreEqual("text", document.RootElement[0].GetProperty("type").GetString());
        Assert.AreEqual("你好 <b> & 'x'", document.RootElement[0].GetProperty("text").GetString());
        Assert.AreEqual("template", document.RootElement[2].GetProperty("type").GetString());
        Assert.IsFalse(result.GetValueOrThrow().Contains('<', StringComparison.Ordinal), "預設跳脫會把 < 寫成 \\u003C,方便嵌進 HTML。");
    }

    [TestMethod]
    public void Serialize_Invalid_FailsWithoutOutput()
    {
        var result = LineShareTargetPicker.Serialize([new StickerMessage("1", "1")]);

        Assert.IsTrue(result.IsFailure);
        Assert.IsNotNull(result.Error);
        Assert.AreEqual(ErrorCode, result.Error.Code);

        var nullResult = LineShareTargetPicker.Serialize(null!);
        Assert.IsTrue(nullResult.IsFailure);
    }

    /// <summary>
    /// 斷言結果是 shareTargetPicker 的失敗,且說明裡含有指定文字。
    /// Asserts the result is a share target picker failure whose message contains the given text.
    /// </summary>
    /// <param name="result">結果。The result.</param>
    /// <param name="expectedInMessage">說明裡應含有的文字。Text the message must contain.</param>
    private static void AssertShare(Result result, string expectedInMessage)
    {
        Assert.IsTrue(result.IsFailure);
        Assert.IsNotNull(result.Error);
        Assert.AreEqual(ErrorCode, result.Error.Code);
        StringAssert.Contains(result.Error.Message, expectedInMessage);
    }

    /// <summary>
    /// 檢查單一氣泡組成的 Flex 訊息。
    /// Checks a Flex message made of one bubble.
    /// </summary>
    /// <param name="bubble">氣泡。The bubble.</param>
    /// <returns>結果。The result.</returns>
    private static Result Flex(FlexBubble bubble) => LineShareTargetPicker.Validate([new FlexMessage("alt", bubble)]);

    /// <summary>
    /// 包成範本訊息。
    /// Wraps a template into a template message.
    /// </summary>
    /// <param name="template">範本。The template.</param>
    /// <returns>範本訊息。The template message.</returns>
    private static TemplateMessage Template(LineTemplate template) => new("alt", template);

    /// <summary>
    /// 垂直方塊。
    /// A vertical box.
    /// </summary>
    /// <param name="contents">內容。The contents.</param>
    /// <returns>方塊。The box.</returns>
    private static FlexBox Vertical(params FlexComponent[] contents) =>
        new() { Layout = FlexLayout.Vertical, Contents = contents };

    /// <summary>
    /// 產生指定則數的文字訊息。
    /// Makes the given number of text messages.
    /// </summary>
    /// <param name="count">則數。The count.</param>
    /// <returns>訊息清單。The messages.</returns>
    private static List<LineMessage> Texts(int count) =>
        [.. Enumerable.Range(0, count).Select(index => (LineMessage)new TextMessage("m" + index))];
}
