using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Ozakboy.Core.Abstractions;
using Ozakboy.Line.Messaging.Actions;

namespace Ozakboy.Line.Postback;

/// <summary>
/// 一組以 <c>key=value&amp;key=value</c> 表示的 postback 資料:不可變、保留插入順序,可解析也可組裝。
/// A set of postback data written as <c>key=value&amp;key=value</c>: immutable, insertion-ordered, parseable and
/// buildable.
/// </summary>
/// <remarks>
/// <para>
/// <b>postback 資料沒有簽章。</b>它會原樣走一趟 LINE 再回來,使用者(或任何能對 webhook 送請求的人)可以改成
/// 任意內容 —— 不得把它當作權限判斷的依據。要知道「這是誰、能不能做這件事」,請用 webhook 事件的
/// <c>Source.UserId</c> 回頭查自己的資料。
/// <b>Postback data is not signed.</b> It makes a round trip through LINE verbatim, and the user — or anyone able
/// to post to the webhook — can change it to anything. It must never be the basis of an authorisation decision:
/// take <c>Source.UserId</c> from the webhook event and look the answer up in your own data.
/// </para>
/// <para>
/// 格式:鍵與值各自以 <see cref="Uri.EscapeDataString(string)"/> 編碼,<c>=</c> 連接、<c>&amp;</c> 串接。
/// 解析時 <c>+</c> 是字面的加號,不會變成空白。
/// Format: key and value are each encoded with <see cref="Uri.EscapeDataString(string)"/>, joined by <c>=</c> and
/// chained by <c>&amp;</c>. When parsing, <c>+</c> is a literal plus sign, not a space.
/// </para>
/// </remarks>
public sealed class LinePostbackData
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly List<string> _keys;
    private readonly Dictionary<string, string> _values;

    private LinePostbackData(List<string> keys, Dictionary<string, string> values)
    {
        _keys = keys;
        _values = values;
    }

    /// <summary>
    /// 空的資料(沒有任何鍵)。
    /// Empty data, with no keys.
    /// </summary>
    public static LinePostbackData Empty { get; } = new([], new Dictionary<string, string>(StringComparer.Ordinal));

    /// <summary>
    /// 鍵的數量。
    /// The number of keys.
    /// </summary>
    public int Count => _keys.Count;

    /// <summary>
    /// 所有的鍵,依插入(或解析)的順序。
    /// Every key, in insertion (or parse) order.
    /// </summary>
    public IReadOnlyList<string> Keys => _keys;

    /// <summary>
    /// 取得某個鍵的值。
    /// Gets the value of a key.
    /// </summary>
    /// <param name="key">鍵(區分大小寫)。The key, case-sensitive.</param>
    /// <returns>值。The value.</returns>
    /// <exception cref="KeyNotFoundException">
    /// 鍵不存在時擲出,與字典的慣例一致;不確定時用 <see cref="TryGetValue"/>。
    /// Thrown when the key is absent, as dictionaries do; use <see cref="TryGetValue"/> when unsure.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> 為 <see langword="null"/>。<paramref name="key"/> is <see langword="null"/>.</exception>
    public string this[string key]
    {
        get
        {
            ArgumentNullException.ThrowIfNull(key);
            return _values.TryGetValue(key, out var value)
                ? value
                : throw new KeyNotFoundException($"postback 資料沒有這個鍵:{key}。The postback data has no such key: {key}.");
        }
    }

    /// <summary>
    /// 嘗試取得某個鍵的值。
    /// Tries to get the value of a key.
    /// </summary>
    /// <param name="key">鍵。The key.</param>
    /// <param name="value">找到時的值。The value when found.</param>
    /// <returns>找到為 <see langword="true"/>。<see langword="true"/> when found.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> 為 <see langword="null"/>。<paramref name="key"/> is <see langword="null"/>.</exception>
    public bool TryGetValue(string key, [MaybeNullWhen(false)] out string value)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _values.TryGetValue(key, out value);
    }

    /// <summary>
    /// 取得某個鍵的值,不存在時回傳 <see langword="null"/>。
    /// Gets the value of a key, or <see langword="null"/> when absent.
    /// </summary>
    /// <param name="key">鍵。The key.</param>
    /// <returns>值或 <see langword="null"/>。The value, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> 為 <see langword="null"/>。<paramref name="key"/> is <see langword="null"/>.</exception>
    public string? GetValueOrDefault(string key) => TryGetValue(key, out var value) ? value : null;

    /// <summary>
    /// 是否含有某個鍵。
    /// Whether a key is present.
    /// </summary>
    /// <param name="key">鍵。The key.</param>
    /// <returns>含有為 <see langword="true"/>。<see langword="true"/> when present.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> 為 <see langword="null"/>。<paramref name="key"/> is <see langword="null"/>.</exception>
    public bool ContainsKey(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _values.ContainsKey(key);
    }

    /// <summary>
    /// 回傳多一組鍵值的新實例,原實例不變。
    /// Returns a new instance with one more pair, leaving this one unchanged.
    /// </summary>
    /// <param name="key">鍵,不可為空白。The key; it must not be blank.</param>
    /// <param name="value">值;<see langword="null"/> 視為空字串。The value; <see langword="null"/> is taken as an empty string.</param>
    /// <returns>新實例,新的一組排在最後。The new instance, with the new pair last.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="key"/> 為 <see langword="null"/> 或空白,或這個鍵已經存在時擲出(這是程式錯誤,不是執行期輸入)。
    /// Thrown when <paramref name="key"/> is <see langword="null"/> or blank, or already present; both are
    /// programming errors rather than run-time input.
    /// </exception>
    public LinePostbackData With(string key, string? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        if (_values.ContainsKey(key))
        {
            throw new ArgumentException($"鍵 {key} 已經存在。The key {key} is already present.", nameof(key));
        }

        var keys = new List<string>(_keys) { key };
        var values = new Dictionary<string, string>(_values, StringComparer.Ordinal) { [key] = value ?? string.Empty };
        return new LinePostbackData(keys, values);
    }

    /// <summary>
    /// 輸出成 postback <c>data</c> 字串。
    /// Writes the data as a postback <c>data</c> string.
    /// </summary>
    /// <returns>
    /// <c>key=value&amp;key=value</c>,鍵與值各自以 <see cref="Uri.EscapeDataString(string)"/> 編碼;沒有任何鍵時為空字串。
    /// <c>key=value&amp;key=value</c> with each key and value encoded by <see cref="Uri.EscapeDataString(string)"/>; an
    /// empty string when there are no keys.
    /// </returns>
    public string ToDataString()
    {
        var builder = new StringBuilder();
        foreach (var key in _keys)
        {
            if (builder.Length > 0)
            {
                builder.Append('&');
            }

            builder.Append(Uri.EscapeDataString(key)).Append('=').Append(Uri.EscapeDataString(_values[key]));
        }

        return builder.ToString();
    }

    /// <summary>
    /// 解析 postback <c>data</c> 字串;格式不對時回傳失敗,<b>不擲例外</b>。
    /// Parses a postback <c>data</c> string; a malformed one is returned as a failure and <b>never throws</b>.
    /// </summary>
    /// <param name="data">收到的 <c>data</c>;<see langword="null"/> 或空字串表示沒有任何鍵。The received <c>data</c>; <see langword="null"/> or empty means no keys.</param>
    /// <returns>
    /// 成功時為資料。<see cref="LineErrorCodes.InvalidPostbackData"/> 失敗的情形:鍵解碼後為空白、鍵重複、
    /// <c>%</c> 後面不是兩位十六進位、解碼後不是合法的 UTF-8,或資料是暫存代碼(請改用 <see cref="ParseAsync"/>)。
    /// The data on success. A <see cref="LineErrorCodes.InvalidPostbackData"/> failure for: a key that decodes to
    /// blank, a repeated key, a <c>%</c> not followed by two hex digits, bytes that do not decode as UTF-8, or data
    /// that is a staging token (use <see cref="ParseAsync"/> for those).
    /// </returns>
    /// <remarks>
    /// 容錯規則:空段(<c>a=1&amp;&amp;b=2</c>、結尾的 <c>&amp;</c>)略過;以第一個 <c>=</c> 切開鍵與值,
    /// 沒有 <c>=</c> 時值為空字串,<c>a=</c> 的值也是空字串。
    /// Leniency: empty segments (<c>a=1&amp;&amp;b=2</c>, a trailing <c>&amp;</c>) are skipped; a segment splits at its
    /// first <c>=</c>, and a segment without <c>=</c> or one like <c>a=</c> has an empty value.
    /// </remarks>
    public static Result<LinePostbackData> Parse(string? data)
    {
        if (string.IsNullOrEmpty(data))
        {
            return Result.Success(Empty);
        }

        if (LinePostbackDataToken.IsToken(data))
        {
            return Fail("這是暫存代碼而不是 postback 資料,請改用 ParseAsync 並提供儲存體。The input is a staging token, not postback data; use ParseAsync with a store.");
        }

        var keys = new List<string>();
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var segmentNumber = 0;

        foreach (var segment in data.Split('&'))
        {
            segmentNumber++;
            if (segment.Length == 0)
            {
                continue;
            }

            var equals = segment.IndexOf('=', StringComparison.Ordinal);
            var rawKey = equals < 0 ? segment : segment[..equals];
            var rawValue = equals < 0 ? string.Empty : segment[(equals + 1)..];

            if (!TryDecode(rawKey, out var key) || !TryDecode(rawValue, out var value))
            {
                return Fail(string.Create(
                    CultureInfo.InvariantCulture,
                    $"第 {segmentNumber} 段含有不完整的 % 跳脫序列或不是合法的 UTF-8。Segment {segmentNumber} has an incomplete % escape sequence or is not valid UTF-8."));
            }

            if (string.IsNullOrWhiteSpace(key))
            {
                return Fail(string.Create(
                    CultureInfo.InvariantCulture,
                    $"第 {segmentNumber} 段的鍵是空的。The key of segment {segmentNumber} is empty."));
            }

            if (!values.TryAdd(key, value))
            {
                return Fail(string.Create(
                    CultureInfo.InvariantCulture,
                    $"第 {segmentNumber} 段的鍵重複了。The key of segment {segmentNumber} is a repeat."));
            }

            keys.Add(key);
        }

        return Result.Success(new LinePostbackData(keys, values));
    }

    /// <summary>
    /// 解析 postback <c>data</c>,遇到暫存代碼(<c>ozl:</c>)時先向儲存體取回原文。
    /// Parses postback <c>data</c>, first fetching the original text from the store when it is a staging token
    /// (<c>ozl:</c>).
    /// </summary>
    /// <param name="data">收到的 <c>data</c>。The received <c>data</c>.</param>
    /// <param name="store">暫存儲存體。The staging store.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>
    /// 成功時為資料;取回失敗(例如 <see cref="LineErrorCodes.PostbackExpired"/>)時原樣回傳那個失敗;
    /// 格式問題同 <see cref="Parse"/>。
    /// The data on success; a failure to fetch (such as <see cref="LineErrorCodes.PostbackExpired"/>) is returned as is;
    /// format problems are those of <see cref="Parse"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="store"/> 為 <see langword="null"/>。<paramref name="store"/> is <see langword="null"/>.</exception>
    public static async Task<Result<LinePostbackData>> ParseAsync(
        string? data,
        ILinePostbackDataStore store,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (!LinePostbackDataToken.IsToken(data))
        {
            return Parse(data);
        }

        var original = await store.GetAsync(data!, cancellationToken).ConfigureAwait(false);
        return original.IsFailure
            ? original.ToFailure<LinePostbackData>()
            : Parse(original.GetValueOrThrow());
    }

    /// <summary>
    /// 轉成 postback 動作;資料超過 <see cref="LineMessagingLimits.MaxPostbackDataLength"/> 時失敗。
    /// Turns the data into a postback action; it fails when the data exceeds
    /// <see cref="LineMessagingLimits.MaxPostbackDataLength"/>.
    /// </summary>
    /// <param name="label">動作標籤。The action label.</param>
    /// <param name="displayText">要不要在聊天室顯示一段文字。Text to show in the chat, or <see langword="null"/>.</param>
    /// <returns>
    /// 成功時為動作;資料太長為 <see cref="LineErrorCodes.PostbackDataTooLong"/> 失敗(要超長請用 <see cref="ToActionAsync"/>);
    /// 沒有任何鍵為 <see cref="LineErrorCodes.InvalidPostbackData"/> 失敗。
    /// The action on success; a <see cref="LineErrorCodes.PostbackDataTooLong"/> failure for over-long data (use
    /// <see cref="ToActionAsync"/> for that); a <see cref="LineErrorCodes.InvalidPostbackData"/> failure when there
    /// are no keys.
    /// </returns>
    public Result<PostbackAction> ToAction(string label, string? displayText = null)
    {
        var data = ToDataString();
        if (data.Length == 0)
        {
            return EmptyForAction();
        }

        if (data.Length > LineMessagingLimits.MaxPostbackDataLength)
        {
            return TooLong(data.Length);
        }

        return Result.Success(new PostbackAction(data, displayText) { Label = label });
    }

    /// <summary>
    /// 轉成 postback 動作;資料超過 <see cref="LineMessagingLimits.MaxPostbackDataLength"/> 時改存進儲存體、動作只帶代碼。
    /// Turns the data into a postback action; data over <see cref="LineMessagingLimits.MaxPostbackDataLength"/> is
    /// staged in the store and the action carries only the token.
    /// </summary>
    /// <param name="store">暫存儲存體。The staging store.</param>
    /// <param name="label">動作標籤。The action label.</param>
    /// <param name="displayText">要不要在聊天室顯示一段文字。Text to show in the chat, or <see langword="null"/>.</param>
    /// <param name="timeToLive">暫存的存活時間;<see langword="null"/> 用儲存體預設值。The staging time to live, or <see langword="null"/> for the store's default.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>
    /// 成功時為動作(短資料直接帶資料,長資料帶代碼);沒有任何鍵為 <see cref="LineErrorCodes.InvalidPostbackData"/> 失敗;
    /// 儲存失敗時原樣回傳那個失敗。
    /// The action on success (short data inline, long data as a token); a <see cref="LineErrorCodes.InvalidPostbackData"/>
    /// failure when there are no keys; a storage failure is returned as is.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="store"/> 為 <see langword="null"/>。<paramref name="store"/> is <see langword="null"/>.</exception>
    public Task<Result<PostbackAction>> ToActionAsync(
        ILinePostbackDataStore store,
        string label,
        string? displayText = null,
        TimeSpan? timeToLive = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);

        var data = ToDataString();
        if (data.Length == 0)
        {
            return Task.FromResult(EmptyForAction());
        }

        return data.Length <= LineMessagingLimits.MaxPostbackDataLength
            ? Task.FromResult(Result.Success(new PostbackAction(data, displayText) { Label = label }))
            : PostbackAction.CreateStoredAsync(store, label, data, displayText, timeToLive, cancellationToken);
    }

    /// <summary>
    /// 把 <c>%XX</c> 跳脫的文字解碼;格式不對或不是合法 UTF-8 時回傳 <see langword="false"/>。
    /// Decodes <c>%XX</c>-escaped text, returning <see langword="false"/> for a bad escape or invalid UTF-8.
    /// </summary>
    /// <param name="text">編碼過的文字。The encoded text.</param>
    /// <param name="decoded">解碼後的文字。The decoded text.</param>
    /// <returns>成功為 <see langword="true"/>。<see langword="true"/> on success.</returns>
    /// <remarks>
    /// <see cref="Uri.UnescapeDataString(string)"/> 遇到壞序列會原樣留下而不報錯,所以這裡自己逐位元組驗證。
    /// <see cref="Uri.UnescapeDataString(string)"/> leaves a bad sequence as it is without complaint, so the bytes are
    /// checked here by hand.
    /// </remarks>
    private static bool TryDecode(string text, out string decoded)
    {
        // 沒有 % 就不需要解碼;+ 是字面字元。
        // Nothing to decode without a %; + is a literal character.
        if (text.IndexOf('%', StringComparison.Ordinal) < 0)
        {
            decoded = text;
            return true;
        }

        var bytes = new byte[text.Length * 3];
        var length = 0;

        for (var index = 0; index < text.Length;)
        {
            var character = text[index];
            if (character == '%')
            {
                if (index + 2 >= text.Length
                    || !Uri.IsHexDigit(text[index + 1])
                    || !Uri.IsHexDigit(text[index + 2]))
                {
                    decoded = string.Empty;
                    return false;
                }

                bytes[length++] = (byte)((Uri.FromHex(text[index + 1]) << 4) | Uri.FromHex(text[index + 2]));
                index += 3;
                continue;
            }

            if (!Rune.TryGetRuneAt(text, index, out var rune))
            {
                decoded = string.Empty;
                return false;
            }

            length += rune.EncodeToUtf8(bytes.AsSpan(length));
            index += rune.Utf16SequenceLength;
        }

        try
        {
            decoded = StrictUtf8.GetString(bytes, 0, length);
            return true;
        }
        catch (DecoderFallbackException)
        {
            decoded = string.Empty;
            return false;
        }
    }

    /// <summary>
    /// 產生解析失敗的結果。
    /// Builds a parse failure.
    /// </summary>
    /// <param name="message">說明。The explanation.</param>
    /// <returns>失敗。The failure.</returns>
    private static Result<LinePostbackData> Fail(string message) =>
        Result.Failure<LinePostbackData>(Error.Validation(LineErrorCodes.InvalidPostbackData, message));

    /// <summary>
    /// 資料超長的失敗。
    /// The failure for over-long data.
    /// </summary>
    /// <param name="length">實際長度。The actual length.</param>
    /// <returns>失敗。The failure.</returns>
    private static Result<PostbackAction> TooLong(int length) =>
        Result.Failure<PostbackAction>(Error.Validation(
            LineErrorCodes.PostbackDataTooLong,
            string.Create(
                CultureInfo.InvariantCulture,
                $"postback 資料長度 {length} 超過上限 {LineMessagingLimits.MaxPostbackDataLength};請改用 ToActionAsync 暫存。The postback data is {length} characters, over the limit of {LineMessagingLimits.MaxPostbackDataLength}; use ToActionAsync to stage it.")));

    /// <summary>
    /// 沒有任何鍵就不能成為動作的失敗。
    /// The failure for data with no keys, which cannot become an action.
    /// </summary>
    /// <returns>失敗。The failure.</returns>
    private static Result<PostbackAction> EmptyForAction() =>
        Result.Failure<PostbackAction>(Error.Validation(
            LineErrorCodes.InvalidPostbackData,
            "沒有任何鍵的資料不能轉成 postback 動作。Data with no keys cannot become a postback action."));
}
