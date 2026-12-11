using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ozakboy.Line.Mcp.Outbox;

/// <summary>
/// 抹除收件人的純運算:在呼叫端給的(可變)清單上就地改寫,不碰 store、不記日誌。
/// The pure computation behind erasing a recipient: rewrites the caller's mutable list in place, touching no
/// store and writing no log.
/// </summary>
/// <remarks>
/// <para>
/// 規則見 <see cref="ILineMcpOutboxService.RedactRecipientAsync"/>。內容 JSON 以 <see cref="JsonNode"/> 重新序列化,
/// 其他欄位保持原樣;只替換 JSON <b>字串值</b>(屬性名稱不處理),比對為序數(區分大小寫)的子字串。
/// LINE userId 長度固定(呼叫端已驗過格式),所以不會誤傷別人的 ID。無法解析為 JSON 的內容(壞掉的 JSON、重複的屬性名稱)
/// 退回對原始字串做序數替換,確保檔案不殘留。
/// The rules are on <see cref="ILineMcpOutboxService.RedactRecipientAsync"/>. The payload is re-serialised
/// through <see cref="JsonNode"/> with every other field as it was; only JSON <b>string values</b> are replaced
/// (property names are not), as an ordinal, case-sensitive substring match. LINE userIds are fixed-length (the
/// caller has checked the shape), so someone else's ID is not caught by accident. A payload that cannot be parsed
/// as JSON (broken JSON, duplicate property names) falls back to an ordinal replacement on the raw string, so
/// nothing is left in the file.
/// </para>
/// </remarks>
internal static class LineMcpOutboxRedactor
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        // 不轉 \uXXXX:內容裡的中文維持原樣,抹除只動該動的地方。
        // Leaves non-ASCII characters alone, so an erasure changes only what it has to.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// 抹除的結果。
    /// The outcome of an erasure.
    /// </summary>
    /// <param name="Result">統計數字。The counts.</param>
    /// <param name="Changed">清單是否真的被改了(要不要寫檔)。Whether the list actually changed, that is, whether to write.</param>
    internal readonly record struct Outcome(LineMcpOutboxRedactResult Result, bool Changed);

    /// <summary>
    /// 對內容做結構化抹除的結果(尚未套用到項目上)。
    /// The result of structurally erasing a payload, not yet applied to the item.
    /// </summary>
    /// <param name="Cancel">待審項目是否該取消。Whether a pending item should be cancelled.</param>
    /// <param name="Removed">是否從群發的收件人清單移除了該人。Whether the person was removed from a multicast's recipients.</param>
    /// <param name="NewPayload">改寫後的內容;沒有改動時為 <see langword="null"/>。The rewritten payload, or <see langword="null"/> when unchanged.</param>
    private readonly record struct PayloadOutcome(bool Cancel, bool Removed, string? NewPayload);

    /// <summary>
    /// 對清單裡的每一筆抹除指定的收件人。
    /// Erases the given recipient from every item in the list.
    /// </summary>
    /// <param name="items">可變的完整清單。The complete mutable list.</param>
    /// <param name="userId">要抹除的 userId。The userId to erase.</param>
    /// <param name="now">取消時寫進 <see cref="LineMcpOutboxItem.DecidedAt"/> 的時間。The time written to <see cref="LineMcpOutboxItem.DecidedAt"/> on a cancellation.</param>
    /// <returns>統計與是否有改動。The counts and whether anything changed.</returns>
    internal static Outcome Redact(IList<LineMcpOutboxItem> items, string userId, DateTimeOffset now)
    {
        var canceledCount = 0;
        var redactedCount = 0;
        var removedCount = 0;
        var unparsable = 0;

        foreach (var item in items)
        {
            var itemChanged = false;
            var pending = item.Status == LineMcpOutboxStatus.PendingReview;

            if (TryRedactPayload(item.PayloadJson, item.Kind, pending, userId, out var payload))
            {
                if (payload.Removed)
                {
                    removedCount++;
                }

                if (payload.Cancel)
                {
                    item.Status = LineMcpOutboxStatus.Canceled;
                    item.DecidedAt = now;
                    item.Error = LineMcpOutboxRedaction.CanceledReason;
                    canceledCount++;
                    itemChanged = true;
                }

                if (payload.NewPayload is not null)
                {
                    item.PayloadJson = payload.NewPayload;
                    itemChanged = true;
                }
            }
            else if (ReplaceInString(item.PayloadJson, userId) is { } rawReplaced)
            {
                // 內容無法解析(壞掉的 JSON、重複的屬性名稱…):沒辦法判斷它寄給誰,所以不取消也不移除收件人,
                // 但 userId 不能留在檔案裡,退回對原始字串做序數替換。
                // The payload cannot be parsed (broken JSON, duplicate property names, …): there is no telling who it
                // goes to, so it is neither cancelled nor trimmed, but the userId must not stay in the file, so the
                // raw string gets an ordinal replacement instead.
                item.PayloadJson = rawReplaced;
                itemChanged = true;
                unparsable++;
            }

            if (ReplaceInString(item.Summary, userId) is { } summary)
            {
                item.Summary = summary;
                itemChanged = true;
            }

            if (ReplaceInString(item.Error, userId) is { } error)
            {
                item.Error = error;
                itemChanged = true;
            }

            if (itemChanged)
            {
                redactedCount++;
            }
        }

        var result = new LineMcpOutboxRedactResult
        {
            CanceledCount = canceledCount,
            RedactedCount = redactedCount,
            RemovedFromMulticastCount = removedCount,
            UnparsableCount = unparsable,
        };
        return new Outcome(result, redactedCount > 0);
    }

    /// <summary>
    /// 對內容做結構化抹除;整段在區域變數上算完才回傳,所以失敗時不留下半套改動。
    /// Erases the recipient from a payload structurally; everything is worked out on locals before returning, so a
    /// failure leaves no half-applied change.
    /// </summary>
    /// <returns>
    /// 內容可以解析(或本來就是空白)為 <see langword="true"/>;無法解析為 <see langword="false"/>。
    /// <see langword="true"/> when the payload could be parsed (or is blank to begin with), <see langword="false"/>
    /// when it could not.
    /// </returns>
    /// <remarks>
    /// <see cref="JsonNode.Parse(string, JsonNodeOptions?, JsonDocumentOptions)"/> 對重複的屬性名稱<b>不會</b>當場擲例外,
    /// 要到讀取、列舉或寫入屬性時才擲 <see cref="ArgumentException"/>,所以整段都在 <see langword="try"/> 裡,
    /// 並把 <see cref="ArgumentException"/> 與 <see cref="InvalidOperationException"/> 一併當成「無法解析」。
    /// <see cref="JsonNode.Parse(string, JsonNodeOptions?, JsonDocumentOptions)"/> does <b>not</b> throw on duplicate
    /// property names up front: it throws <see cref="ArgumentException"/> only when a property is read, enumerated or
    /// written. So the whole walk sits inside the <see langword="try"/>, and <see cref="ArgumentException"/> and
    /// <see cref="InvalidOperationException"/> count as "cannot be parsed" alongside <see cref="JsonException"/>.
    /// </remarks>
    private static bool TryRedactPayload(string? payloadJson, LineMcpOutboxKind kind, bool pending, string userId, out PayloadOutcome outcome)
    {
        outcome = default;
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return true;
        }

        try
        {
            var root = JsonNode.Parse(payloadJson);
            var cancel = false;
            var removed = false;
            var dirty = false;

            if (root is JsonObject obj)
            {
                if (kind == LineMcpOutboxKind.Push && IsString(obj["to"], userId))
                {
                    cancel = pending;
                }
                else if (kind == LineMcpOutboxKind.Multicast && obj["userIds"] is JsonArray recipients && RemoveExact(recipients, userId))
                {
                    removed = true;
                    dirty = true;
                    cancel = pending && recipients.Count == 0;
                }
            }

            if (root is JsonValue rootValue)
            {
                // 根本身就是字串值(不合格式但合法的 JSON):一樣要遮蔽。
                // A root that is itself a string value (odd but valid JSON) is masked all the same.
                if (TryMask(rootValue, userId, out var masked))
                {
                    root = masked;
                    dirty = true;
                }
            }
            else if (root is not null && ReplaceStrings(root, userId))
            {
                dirty = true;
            }

            outcome = new PayloadOutcome(cancel, removed, dirty && root is not null ? root.ToJsonString(WriteOptions) : null);
            return true;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            outcome = default;
            return false;
        }
    }

    private static bool IsString(JsonNode? node, string expected) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) && string.Equals(text, expected, StringComparison.Ordinal);

    /// <summary>
    /// 移除陣列裡所有等於 <paramref name="userId"/> 的字串元素。
    /// Removes every string element equal to <paramref name="userId"/> from the array.
    /// </summary>
    private static bool RemoveExact(JsonArray array, string userId)
    {
        var removed = false;
        for (var index = array.Count - 1; index >= 0; index--)
        {
            if (IsString(array[index], userId))
            {
                array.RemoveAt(index);
                removed = true;
            }
        }

        return removed;
    }

    /// <summary>
    /// 把節點樹裡所有含 userId 的字串值換成遮蔽值。
    /// Replaces the userId with the masked value in every string value of the node tree.
    /// </summary>
    /// <returns>有沒有改到東西。Whether anything was changed.</returns>
    private static bool ReplaceStrings(JsonNode node, string userId)
    {
        var changed = false;
        switch (node)
        {
            case JsonObject obj:
                // 先取出鍵再改:列舉過程中不能替換值。
                // Keys are taken first: values cannot be replaced while enumerating.
                foreach (var key in obj.Select(pair => pair.Key).ToList())
                {
                    var child = obj[key];
                    if (child is JsonValue value)
                    {
                        if (TryMask(value, userId, out var masked))
                        {
                            obj[key] = masked;
                            changed = true;
                        }
                    }
                    else if (child is not null && ReplaceStrings(child, userId))
                    {
                        changed = true;
                    }
                }

                break;

            case JsonArray array:
                for (var index = 0; index < array.Count; index++)
                {
                    var child = array[index];
                    if (child is JsonValue value)
                    {
                        if (TryMask(value, userId, out var masked))
                        {
                            array[index] = masked;
                            changed = true;
                        }
                    }
                    else if (child is not null && ReplaceStrings(child, userId))
                    {
                        changed = true;
                    }
                }

                break;
        }

        return changed;
    }

    private static bool TryMask(JsonValue value, string userId, out JsonNode? masked)
    {
        masked = null;
        if (value.TryGetValue<string>(out var text) && ReplaceInString(text, userId) is { } replaced)
        {
            masked = JsonValue.Create(replaced);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 字串含 userId 時回傳替換後的新字串;沒有含(或為 null)回 <see langword="null"/>。
    /// Returns the string with the userId replaced when it contains one, or <see langword="null"/> when it does
    /// not (or is itself null).
    /// </summary>
    private static string? ReplaceInString(string? text, string userId) =>
        text is not null && text.Contains(userId, StringComparison.Ordinal)
            ? text.Replace(userId, LineMcpOutboxRedaction.RedactedValue, StringComparison.Ordinal)
            : null;
}
