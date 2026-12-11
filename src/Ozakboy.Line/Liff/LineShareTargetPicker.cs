using System.Globalization;
using System.Text;
using System.Text.Json;
using Ozakboy.Core.Abstractions;
using Ozakboy.Line.Messaging.Actions;
using Ozakboy.Line.Messaging.Messages;
using Ozakboy.Line.Messaging.Messages.Flex;
using Ozakboy.Line.Messaging.Messages.Template;

namespace Ozakboy.Line.Liff;

/// <summary>
/// 檢查並序列化要交給 <c>liff.shareTargetPicker</c> 的訊息。
/// Checks and serialises the messages handed to <c>liff.shareTargetPicker</c>.
/// </summary>
/// <remarks>
/// <para>
/// shareTargetPicker 是使用者自己挑對象、由使用者名義送出的分享,限制與一般的推播不同:
/// 只接受文字、圖片、影片、音訊、位置、範本與 Flex 訊息,不能帶快速回覆,文字訊息不能帶 emojis 或
/// quoteToken,而範本與 Flex 裡的動作<b>只能是 URI 動作</b>(分享出去的訊息在對方的聊天室裡沒有 webhook 可以接
/// postback 或訊息動作)。這個類別在送到前端<b>之前</b>就把違規擋下,免得使用者按了分享才看到 LIFF 報錯。
/// The share target picker lets the user pick recipients and sends in the user's name, with limits unlike a push:
/// only text, image, video, audio, location, template and Flex messages are accepted, no quick reply, no emojis
/// or quoteToken on a text message, and the actions inside a template or Flex layout <b>must be URI actions</b>
/// (a shared message has no webhook in the recipient's chat to receive a postback or message action). This class
/// stops a violation <b>before</b> it reaches the front end, so the user does not press Share only to see a LIFF
/// error.
/// </para>
/// <para>
/// 範本與 Flex 內的動作<b>只認 <see cref="UriAction"/></b>;<see cref="RawAction"/>、
/// <see cref="RawFlexContainer"/>、<see cref="RawFlexComponent"/> 與原樣 JSON 的 Flex(<see cref="FlexMessage.Contents"/>)
/// 都無法逐一檢查,一律視為失敗。
/// Actions inside a template or Flex layout are <b>accepted only as <see cref="UriAction"/></b>;
/// <see cref="RawAction"/>, <see cref="RawFlexContainer"/>, <see cref="RawFlexComponent"/> and verbatim-JSON Flex
/// (<see cref="FlexMessage.Contents"/>) cannot be inspected piece by piece, so all of them fail.
/// </para>
/// </remarks>
public static class LineShareTargetPicker
{
    /// <summary>
    /// 檢查訊息清單能不能交給 <c>liff.shareTargetPicker</c>。
    /// Checks whether a message list can go to <c>liff.shareTargetPicker</c>.
    /// </summary>
    /// <param name="messages">訊息清單,1 到 <see cref="LineMessagingLimits.MaxMessagesPerRequest"/> 則。The messages, 1 to <see cref="LineMessagingLimits.MaxMessagesPerRequest"/> of them.</param>
    /// <returns>
    /// 通過為成功;每則訊息自身的 <see cref="LineMessage.Validate"/> 失敗時原樣回傳那個錯誤,
    /// 其餘違規為 <see cref="LineErrorCodes.InvalidShareTargetPicker"/> 失敗,訊息指出第幾則與位置。
    /// Success when it passes; a failure of a message's own <see cref="LineMessage.Validate"/> is returned as is, and
    /// any other violation is a <see cref="LineErrorCodes.InvalidShareTargetPicker"/> failure naming the message and
    /// the position.
    /// </returns>
    public static Result Validate(IReadOnlyList<LineMessage> messages)
    {
        if (messages is null)
        {
            return Fail("訊息清單不可為 null。The message list must not be null.");
        }

        if (messages.Count is < 1 or > LineMessagingLimits.MaxMessagesPerRequest)
        {
            return Fail(string.Create(
                CultureInfo.InvariantCulture,
                $"shareTargetPicker 一次只能分享 1 到 {LineMessagingLimits.MaxMessagesPerRequest} 則訊息,這次是 {messages.Count} 則。The share target picker takes 1 to {LineMessagingLimits.MaxMessagesPerRequest} messages; {messages.Count} were supplied."));
        }

        for (var index = 0; index < messages.Count; index++)
        {
            var problem = ValidateMessage(messages[index], string.Create(CultureInfo.InvariantCulture, $"messages[{index}]"));
            if (problem.IsFailure)
            {
                return problem;
            }
        }

        return Result.Success();
    }

    /// <summary>
    /// 檢查訊息清單,通過後序列化成 JSON 陣列字串,前端可以 <c>JSON.parse</c> 後直接交給 <c>liff.shareTargetPicker</c>。
    /// Checks the message list and, on success, serialises it as a JSON array string that the front end can
    /// <c>JSON.parse</c> and hand straight to <c>liff.shareTargetPicker</c>.
    /// </summary>
    /// <param name="messages">訊息清單。The messages.</param>
    /// <returns>
    /// 成功時為 JSON 陣列(與推播 API 的 <c>messages</c> 陣列同格式);違規時為 <see cref="Validate"/> 的失敗。
    /// The JSON array on success, in the same format as the push API's <c>messages</c> array; the failure of
    /// <see cref="Validate"/> otherwise.
    /// </returns>
    /// <remarks>
    /// 輸出使用預設的 JSON 跳脫(<c>&lt;</c>、<c>&gt;</c>、<c>&amp;</c> 與非 ASCII 字元都寫成 <c>\uXXXX</c>),
    /// 因此直接嵌進 HTML 的 script 區塊也不會被訊息文字截斷。
    /// The output uses the default JSON escaping (<c>&lt;</c>, <c>&gt;</c>, <c>&amp;</c> and non-ASCII characters are
    /// written as <c>\uXXXX</c>), so embedding it in an HTML script block cannot be cut short by message text.
    /// </remarks>
    public static Result<string> Serialize(IReadOnlyList<LineMessage> messages)
    {
        var validation = Validate(messages);
        if (validation.IsFailure || messages is null)
        {
            return validation.ToFailure<string>();
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            LineMessageSerializer.WriteMessages(writer, messages);
        }

        return Result.Success(Encoding.UTF8.GetString(buffer.ToArray()));
    }

    /// <summary>
    /// 檢查單一訊息。
    /// Checks one message.
    /// </summary>
    /// <param name="message">訊息。The message.</param>
    /// <param name="path">訊息的位置,例如 <c>messages[1]</c>。The message's position, such as <c>messages[1]</c>.</param>
    /// <returns>結果。The result.</returns>
    private static Result ValidateMessage(LineMessage? message, string path)
    {
        if (message is null)
        {
            return Fail($"{path} 不可為 null。{path} must not be null.");
        }

        var own = message.Validate();
        if (own.IsFailure)
        {
            return own;
        }

        if (message is not (TextMessage or ImageMessage or VideoMessage or AudioMessage or LocationMessage or TemplateMessage or FlexMessage))
        {
            return Fail($"{path} 的型別 {message.Type} 不能交給 shareTargetPicker(只接受 text、image、video、audio、location、template、flex)。{path} has type {message.Type}, which the share target picker does not accept (only text, image, video, audio, location, template and flex).");
        }

        if (message.QuickReply is not null)
        {
            return Fail($"{path} 帶了快速回覆,shareTargetPicker 不支援。{path} carries a quick reply, which the share target picker does not support.");
        }

        return message switch
        {
            TextMessage text => ValidateText(text, path),
            TemplateMessage template => ValidateTemplate(template.Template, path + ".template"),
            FlexMessage flex => ValidateFlex(flex, path + ".flex"),
            _ => Result.Success(),
        };
    }

    /// <summary>
    /// 檢查文字訊息:不能帶 emojis 或 quoteToken。
    /// Checks a text message: no emojis and no quoteToken.
    /// </summary>
    /// <param name="text">文字訊息。The text message.</param>
    /// <param name="path">位置。The position.</param>
    /// <returns>結果。The result.</returns>
    private static Result ValidateText(TextMessage text, string path)
    {
        if (text.Emojis.Count > 0)
        {
            return Fail($"{path}.emojis 有內容,shareTargetPicker 的文字訊息不支援 emojis。{path}.emojis is not empty; text messages for the share target picker do not support emojis.");
        }

        return string.IsNullOrEmpty(text.QuoteToken)
            ? Result.Success()
            : Fail($"{path}.quoteToken 有值,shareTargetPicker 的文字訊息不支援引用。{path}.quoteToken is set; text messages for the share target picker do not support quoting.");
    }

    /// <summary>
    /// 檢查範本內所有動作。
    /// Checks every action inside a template.
    /// </summary>
    /// <param name="template">範本。The template.</param>
    /// <param name="path">位置。The position.</param>
    /// <returns>結果。The result.</returns>
    private static Result ValidateTemplate(LineTemplate template, string path)
    {
        switch (template)
        {
            case ButtonsTemplate buttons:
                {
                    var result = CheckAction(buttons.DefaultAction, path + ".defaultAction");
                    return result.IsFailure ? result : CheckActions(buttons.Actions, path + ".actions");
                }

            case ConfirmTemplate confirm:
                return CheckActions(confirm.Actions, path + ".actions");

            case CarouselTemplate carousel:
                for (var index = 0; index < carousel.Columns.Count; index++)
                {
                    var column = carousel.Columns[index];
                    var columnPath = string.Create(CultureInfo.InvariantCulture, $"{path}.columns[{index}]");

                    var result = CheckAction(column.DefaultAction, columnPath + ".defaultAction");
                    if (result.IsFailure)
                    {
                        return result;
                    }

                    result = CheckActions(column.Actions, columnPath + ".actions");
                    if (result.IsFailure)
                    {
                        return result;
                    }
                }

                return Result.Success();

            case ImageCarouselTemplate imageCarousel:
                for (var index = 0; index < imageCarousel.Columns.Count; index++)
                {
                    var result = CheckAction(
                        imageCarousel.Columns[index].Action,
                        string.Create(CultureInfo.InvariantCulture, $"{path}.columns[{index}].action"));
                    if (result.IsFailure)
                    {
                        return result;
                    }
                }

                return Result.Success();

            default:
                return Fail($"{path} 的範本型別 {template.Type} 無法檢查動作。The template type {template.Type} at {path} cannot be inspected for actions.");
        }
    }

    /// <summary>
    /// 檢查 Flex 訊息:必須是強型別版面,且所有動作都是 URI 動作。
    /// Checks a Flex message: the layout must be strongly typed and every action must be a URI action.
    /// </summary>
    /// <param name="flex">Flex 訊息。The Flex message.</param>
    /// <param name="path">位置。The position.</param>
    /// <returns>結果。The result.</returns>
    private static Result ValidateFlex(FlexMessage flex, string path)
    {
        if (flex.Container is not { } container)
        {
            return Fail($"{path} 是原樣 JSON 的版面,無法逐一檢查動作;請改用強型別的 Flex 容器。{path} is verbatim JSON whose actions cannot be inspected; use a strongly typed Flex container instead.");
        }

        switch (container)
        {
            case FlexBubble bubble:
                return ValidateBubble(bubble, path);

            case FlexCarousel carousel:
                for (var index = 0; index < carousel.Contents.Count; index++)
                {
                    var result = ValidateBubble(
                        carousel.Contents[index],
                        string.Create(CultureInfo.InvariantCulture, $"{path}.contents[{index}]"));
                    if (result.IsFailure)
                    {
                        return result;
                    }
                }

                return Result.Success();

            default:
                return Fail($"{path} 的容器型別 {container.Type} 無法檢查動作(原樣容器或未知型別)。The container at {path} has type {container.Type}, whose actions cannot be inspected (a raw container or an unknown type).");
        }
    }

    /// <summary>
    /// 檢查氣泡:氣泡層級的動作與四個區塊。
    /// Checks a bubble: its own action and its four blocks.
    /// </summary>
    /// <param name="bubble">氣泡。The bubble.</param>
    /// <param name="path">位置。The position.</param>
    /// <returns>結果。The result.</returns>
    private static Result ValidateBubble(FlexBubble bubble, string path)
    {
        var result = CheckAction(bubble.Action, path + ".action");
        if (result.IsFailure)
        {
            return result;
        }

        result = ValidateComponent(bubble.Header, path + ".header");
        if (result.IsFailure)
        {
            return result;
        }

        result = ValidateComponent(bubble.Hero, path + ".hero");
        if (result.IsFailure)
        {
            return result;
        }

        result = ValidateComponent(bubble.Body, path + ".body");
        return result.IsFailure ? result : ValidateComponent(bubble.Footer, path + ".footer");
    }

    /// <summary>
    /// 檢查元件與其底下的所有子元件。
    /// Checks a component and everything beneath it.
    /// </summary>
    /// <param name="component">元件;<see langword="null"/> 表示沒有。The component, or <see langword="null"/> for none.</param>
    /// <param name="path">位置。The position.</param>
    /// <returns>結果。The result.</returns>
    private static Result ValidateComponent(FlexComponent? component, string path)
    {
        switch (component)
        {
            case null:
            case FlexIcon:
            case FlexSeparator:
            case FlexFiller:
                return Result.Success();

            case FlexBox box:
                {
                    var result = CheckAction(box.Action, path + ".action");
                    if (result.IsFailure)
                    {
                        return result;
                    }

                    for (var index = 0; index < box.Contents.Count; index++)
                    {
                        result = ValidateComponent(
                            box.Contents[index],
                            string.Create(CultureInfo.InvariantCulture, $"{path}.contents[{index}]"));
                        if (result.IsFailure)
                        {
                            return result;
                        }
                    }

                    return Result.Success();
                }

            case FlexText text:
                return CheckAction(text.Action, path + ".action");

            case FlexImage image:
                return CheckAction(image.Action, path + ".action");

            case FlexButton button:
                return CheckAction(button.Action, path + ".action");

            case FlexVideo video:
                {
                    var result = CheckAction(video.Action, path + ".action");
                    return result.IsFailure ? result : ValidateComponent(video.AltContent, path + ".altContent");
                }

            default:
                return Fail($"{path} 是原樣元件或未知型別({component.Type}),無法檢查動作。{path} is a raw component or an unknown type ({component.Type}) whose actions cannot be inspected.");
        }
    }

    /// <summary>
    /// 檢查一組動作。
    /// Checks a list of actions.
    /// </summary>
    /// <param name="actions">動作。The actions.</param>
    /// <param name="path">位置。The position.</param>
    /// <returns>結果。The result.</returns>
    private static Result CheckActions(IList<LineAction> actions, string path)
    {
        for (var index = 0; index < actions.Count; index++)
        {
            var result = CheckAction(actions[index], string.Create(CultureInfo.InvariantCulture, $"{path}[{index}]"));
            if (result.IsFailure)
            {
                return result;
            }
        }

        return Result.Success();
    }

    /// <summary>
    /// 檢查單一動作:沒有動作(選填的位置)放行,有的話必須是 URI 動作。
    /// Checks one action: none (an optional slot) passes, and otherwise it must be a URI action.
    /// </summary>
    /// <param name="action">動作。The action.</param>
    /// <param name="path">位置。The position.</param>
    /// <returns>結果。The result.</returns>
    private static Result CheckAction(LineAction? action, string path) =>
        action is null or UriAction
            ? Result.Success()
            : Fail($"{path} 的動作型別 {action.Type} 不能用在 shareTargetPicker,只能是 uri。The action type {action.Type} at {path} cannot be used with the share target picker; only uri is allowed.");

    /// <summary>
    /// 產生失敗結果。
    /// Builds a failure.
    /// </summary>
    /// <param name="message">說明。The explanation.</param>
    /// <returns>失敗。The failure.</returns>
    private static Result Fail(string message) =>
        Result.Failure(Error.Validation(LineErrorCodes.InvalidShareTargetPicker, message));
}
