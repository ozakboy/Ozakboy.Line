using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Ozakboy.Line.Tests.TestSupport;

namespace Ozakboy.Line.Mcp.Tests.TestSupport;

/// <summary>
/// 待發服務測試共用的固定值與建構工具。
/// Fixed values and builders shared by the outbox service tests.
/// </summary>
internal static class OutboxTestKit
{
    /// <summary>被抹除的那位收件人(33 字元,與真實 userId 同長)。The recipient being erased (33 characters, like a real userId).</summary>
    internal const string UserId = "U0123456789abcdef0123456789abcdef";

    /// <summary>另一位不該被動到的收件人。Another recipient who must stay untouched.</summary>
    internal const string OtherUserId = "Ufedcba9876543210fedcba9876543210";

    /// <summary>一則文字訊息的 JSON 陣列。A JSON array holding one text message.</summary>
    internal const string Messages = """[{"type":"text","text":"嗨"}]""";

    /// <summary>假時鐘的起點。Where the fake clock starts.</summary>
    internal static readonly DateTimeOffset Start = new(2026, 12, 11, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// 組出預期的抹除統計(<see cref="LineMcpOutboxRedactResult"/> 是具名 init 屬性,逐個寫太長)。
    /// Builds an expected erasure tally; <see cref="LineMcpOutboxRedactResult"/> has named init properties, which are
    /// long to spell out each time.
    /// </summary>
    internal static LineMcpOutboxRedactResult Tally(int canceled, int redacted, int removed, int unparsable = 0) => new()
    {
        CanceledCount = canceled,
        RedactedCount = redacted,
        RemovedFromMulticastCount = removed,
        UnparsableCount = unparsable,
    };

    /// <summary>
    /// 單人推播的內容。
    /// A push payload.
    /// </summary>
    internal static string PushPayload(string to) => $$"""{"to":"{{to}}","messages":{{Messages}}}""";

    /// <summary>
    /// 群發的內容。
    /// A multicast payload.
    /// </summary>
    internal static string MulticastPayload(IEnumerable<string> userIds) =>
        $$"""{"userIds":[{{string.Join(",", userIds.Select(id => $"\"{id}\""))}}],"messages":{{Messages}}}""";

    /// <summary>
    /// 建一筆項目(尚未加進 store)。
    /// Builds an item, not yet added to a store.
    /// </summary>
    internal static LineMcpOutboxItem NewItem(
        LineMcpOutboxKind kind,
        string payloadJson,
        LineMcpOutboxStatus status = LineMcpOutboxStatus.PendingReview,
        string summary = "測試項目",
        string? error = null,
        DateTimeOffset? decidedAt = null) => new()
        {
            Kind = kind,
            PayloadJson = payloadJson,
            Summary = summary,
            Status = status,
            Error = error,
            CreatedAt = Start,
            DecidedAt = decidedAt,
        };

    /// <summary>
    /// 建待發服務(抓圖用的假工廠不會被用到)。
    /// Builds the outbox service; the fake image factory is never used.
    /// </summary>
    internal static LineMcpOutboxService NewService(
        ILineMcpOutboxStore store,
        FakeLineMessagingClient messaging,
        TimeProvider? clock = null,
        ILogger? logger = null) =>
        new(store, messaging, new StubHttpClientFactory([1, 2, 3]), clock ?? new FakeTimeProvider(Start), liff: null, logger);
}
