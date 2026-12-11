using System.Text.Json;
using Ozakboy.Line.Mcp.Tests.TestSupport;
using Ozakboy.Line.Tests.TestSupport;
using static Ozakboy.Line.Mcp.Tests.TestSupport.OutboxTestKit;

namespace Ozakboy.Line.Mcp.Tests;

/// <summary>
/// 抹除收件人(<see cref="ILineMcpOutboxService.RedactRecipientAsync"/>)的行為測試。
/// Behaviour tests for erasing a recipient.
/// </summary>
[TestClass]
public sealed class LineMcpOutboxRedactTests
{
    [TestMethod]
    public async Task Push_Pending_IsCancelledAndMasked()
    {
        var (service, store, _) = Create();
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId)));

        var result = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(Tally(1, 1, 0), result.GetValueOrThrow());
        var item = (await store.GetAsync(added.Id))!;
        Assert.AreEqual(LineMcpOutboxStatus.Canceled, item.Status);
        Assert.AreEqual(LineMcpOutboxRedaction.CanceledReason, item.Error);
        Assert.AreEqual(Start, item.DecidedAt);
        Assert.AreEqual(LineMcpOutboxRedaction.RedactedValue, ReadString(item.PayloadJson, "to"));
        Assert.IsFalse(item.PayloadJson.Contains(UserId, StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow(LineMcpOutboxStatus.Sent)]
    [DataRow(LineMcpOutboxStatus.Canceled)]
    [DataRow(LineMcpOutboxStatus.Failed)]
    [DataRow(LineMcpOutboxStatus.Rejected)]
    public async Task Push_NotPending_IsOnlyMasked_StatusUntouched(LineMcpOutboxStatus status)
    {
        var (service, store, _) = Create();
        var decided = Start.AddDays(-3);
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId), status, error: "原本的理由", decidedAt: decided));

        var result = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(Tally(0, 1, 0), result.GetValueOrThrow());
        var item = (await store.GetAsync(added.Id))!;
        Assert.AreEqual(status, item.Status, "非待審的項目只遮蔽,狀態不動。");
        Assert.AreEqual("原本的理由", item.Error, "非待審的項目不寫取消理由。");
        Assert.AreEqual(decided, item.DecidedAt);
        Assert.AreEqual(LineMcpOutboxRedaction.RedactedValue, ReadString(item.PayloadJson, "to"));
    }

    [TestMethod]
    public async Task Multicast_PendingWithOthers_StaysPendingWithoutTheUser()
    {
        var (service, store, _) = Create();
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Multicast, MulticastPayload([UserId, OtherUserId, UserId])));

        var result = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(Tally(0, 1, 1), result.GetValueOrThrow());
        var item = (await store.GetAsync(added.Id))!;
        Assert.AreEqual(LineMcpOutboxStatus.PendingReview, item.Status);
        Assert.IsNull(item.Error);
        CollectionAssert.AreEqual(new[] { OtherUserId }, ReadUserIds(item.PayloadJson), "所有出現都要移除,只剩另一個人。");
    }

    [TestMethod]
    public async Task Multicast_PendingBecomesEmpty_IsCancelled()
    {
        var (service, store, _) = Create();
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Multicast, MulticastPayload([UserId])));

        var result = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(Tally(1, 1, 1), result.GetValueOrThrow());
        var item = (await store.GetAsync(added.Id))!;
        Assert.AreEqual(LineMcpOutboxStatus.Canceled, item.Status);
        Assert.AreEqual(LineMcpOutboxRedaction.CanceledReason, item.Error);
        Assert.AreEqual(0, ReadUserIds(item.PayloadJson).Count);
    }

    [TestMethod]
    public async Task Multicast_Sent_IsOnlyTrimmed()
    {
        var (service, store, _) = Create();
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Multicast, MulticastPayload([UserId]), LineMcpOutboxStatus.Sent));

        var result = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(Tally(0, 1, 1), result.GetValueOrThrow());
        var item = (await store.GetAsync(added.Id))!;
        Assert.AreEqual(LineMcpOutboxStatus.Sent, item.Status, "已送出的群發就算移除後清單空了,也不改狀態。");
        Assert.IsNull(item.Error);
        Assert.AreEqual(0, ReadUserIds(item.PayloadJson).Count);
    }

    [TestMethod]
    public async Task Broadcast_RecipientFieldsAreNotHandled_ButTextIsMasked()
    {
        var (service, store, _) = Create();
        var payload = $$"""{"to":"{{UserId}}","messages":[{"type":"text","text":"Hi {{UserId}} 你好"}]}""";
        var added = await store.AddAsync(NewItem(
            LineMcpOutboxKind.Broadcast,
            payload,
            summary: $"廣播給 {UserId}",
            error: $"LINE 回:{UserId} 不合法"));

        var result = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(Tally(0, 1, 0), result.GetValueOrThrow());
        var item = (await store.GetAsync(added.Id))!;
        Assert.AreEqual(LineMcpOutboxStatus.PendingReview, item.Status, "Broadcast 不處理 to / userIds,所以不會被取消。");
        Assert.AreEqual("廣播給 redacted", item.Summary);
        Assert.AreEqual("LINE 回:redacted 不合法", item.Error);
        StringAssert.Contains(item.PayloadJson, "Hi redacted 你好");
        Assert.IsFalse(item.PayloadJson.Contains(UserId, StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task OtherKinds_SummaryAndErrorAreMasked()
    {
        var (service, store, _) = Create();
        var rich = await store.AddAsync(NewItem(LineMcpOutboxKind.RichMenuReplace, """{"menu":{},"imageUrl":"https://example.com/a.png"}""", summary: $"換選單 {UserId}"));
        var liff = await store.AddAsync(NewItem(LineMcpOutboxKind.LiffDelete, """{"liffId":"1-abc"}""", LineMcpOutboxStatus.Failed, error: $"{UserId}"));

        var result = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(Tally(0, 2, 0), result.GetValueOrThrow());
        Assert.AreEqual("換選單 redacted", (await store.GetAsync(rich.Id))!.Summary);
        Assert.AreEqual("redacted", (await store.GetAsync(liff.Id))!.Error);
        Assert.AreEqual("""{"liffId":"1-abc"}""", (await store.GetAsync(liff.Id))!.PayloadJson, "沒有出現 userId 的內容原樣不動。");
    }

    [TestMethod]
    public async Task Counts_AddUpAcrossMixedItems()
    {
        var (service, store, _) = Create();
        await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId)));
        await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId), LineMcpOutboxStatus.Sent));
        await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));
        await store.AddAsync(NewItem(LineMcpOutboxKind.Multicast, MulticastPayload([UserId])));
        await store.AddAsync(NewItem(LineMcpOutboxKind.Multicast, MulticastPayload([UserId, OtherUserId])));
        await store.AddAsync(NewItem(LineMcpOutboxKind.Multicast, MulticastPayload([OtherUserId])));
        await store.AddAsync(NewItem(LineMcpOutboxKind.Broadcast, $$"""{"messages":{{Messages}}}""", summary: $"含 {UserId}"));

        var result = await service.RedactRecipientAsync(UserId);

        // 取消:待審 push 1 + 清單變空的群發 1;改寫:兩筆 push + 兩筆群發 + 一筆廣播摘要 = 5;移除:兩筆群發。
        Assert.AreEqual(Tally(2, 5, 2), result.GetValueOrThrow());
        var other = await store.ListAsync(limit: 100);
        Assert.AreEqual(4, other.Count(item => item.Status == LineMcpOutboxStatus.PendingReview), "別人的項目、仍有他人的群發與廣播維持待審。");
    }

    [TestMethod]
    public async Task UnknownUser_AllZero_AndNothingChanges()
    {
        var (service, store, _) = Create();
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId), summary: "原樣"));

        var result = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(Tally(0, 0, 0), result.GetValueOrThrow());
        var item = (await store.GetAsync(added.Id))!;
        Assert.AreEqual(PushPayload(OtherUserId), item.PayloadJson);
        Assert.AreEqual(LineMcpOutboxStatus.PendingReview, item.Status);
    }

    [TestMethod]
    public async Task Redact_IsIdempotent()
    {
        var (service, store, _) = Create();
        await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId)));
        await store.AddAsync(NewItem(LineMcpOutboxKind.Multicast, MulticastPayload([UserId, OtherUserId])));

        var first = await service.RedactRecipientAsync(UserId);
        var second = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(Tally(1, 2, 1), first.GetValueOrThrow());
        Assert.AreEqual(Tally(0, 0, 0), second.GetValueOrThrow());
    }

    [TestMethod]
    public async Task Redact_KeepsOtherFieldsAndNonAsciiText()
    {
        var (service, store, _) = Create();
        var payload = $$"""{"to":"{{UserId}}","messages":[{"type":"text","text":"嗨 \"你好\""}],"customAggregationUnit":"promo","n":12.50}""";
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, payload, LineMcpOutboxStatus.Sent));

        await service.RedactRecipientAsync(UserId);

        var item = (await store.GetAsync(added.Id))!;
        Assert.AreEqual(
            """{"to":"redacted","messages":[{"type":"text","text":"嗨 \"你好\""}],"customAggregationUnit":"promo","n":12.50}""",
            item.PayloadJson,
            "只有 to 被換掉;中文、跳脫、數字格式與欄位順序都維持原樣。");
    }

    [TestMethod]
    public async Task UnparsablePayload_FallsBackToOrdinalReplacement_AndSummaryAndErrorAreMaskedToo()
    {
        var (service, store, _) = Create();
        var broken = $"not json {UserId} and again {UserId}";
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, broken, LineMcpOutboxStatus.Failed, summary: $"S {UserId}", error: $"E {UserId}"));

        var result = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(Tally(0, 1, 0, unparsable: 1), result.GetValueOrThrow(), "壞掉的內容走原始字串替換,算進 RedactedCount 也算進 UnparsableCount。");
        var item = (await store.GetAsync(added.Id))!;
        Assert.AreEqual("not json redacted and again redacted", item.PayloadJson, "壞掉的內容所有出現處都換成遮蔽值。");
        Assert.AreEqual("S redacted", item.Summary);
        Assert.AreEqual("E redacted", item.Error);
    }

    [TestMethod]
    public async Task UnparsablePayload_FileStore_LeavesNoUserIdInTheFile()
    {
        using var directory = new TempDirectory();
        var path = Path.Combine(directory.Path, "outbox.json");
        using (var store = new JsonFileLineMcpOutboxStore(path))
        {
            var service = NewService(store, new FakeLineMessagingClient());
            await store.AddAsync(NewItem(LineMcpOutboxKind.Push, $"{{broken {UserId}", LineMcpOutboxStatus.Failed));
            await store.AddAsync(NewItem(LineMcpOutboxKind.Push, $$"""{"to":"{{UserId}}","to":"{{OtherUserId}}","messages":[]}""", LineMcpOutboxStatus.Sent));

            var result = await service.RedactRecipientAsync(UserId);

            Assert.AreEqual(Tally(0, 2, 0, unparsable: 2), result.GetValueOrThrow());
        }

        var raw = await File.ReadAllTextAsync(path);
        Assert.IsFalse(raw.Contains(UserId, StringComparison.Ordinal), "檔案原文不得殘留該 userId,連無法解析的內容也一樣。");
        StringAssert.Contains(raw, OtherUserId);
    }

    [TestMethod]
    public async Task DuplicateProperties_AreTreatedAsUnparsable_AndOneBadItemDoesNotFailTheWholeErasure()
    {
        // 實測(.NET 10):JsonNode.Parse 對重複屬性名稱當場不擲例外,讀取 / 列舉 / 寫入屬性時才擲 ArgumentException。
        // 所以讀取也要包進 try,把 ArgumentException 歸入「無法解析」,而不是讓整個抹除擲例外。
        // Measured on .NET 10: JsonNode.Parse does not throw on duplicate property names; the ArgumentException comes
        // when a property is read, enumerated or written. Reading must therefore sit inside the try as well, with
        // ArgumentException counted as "cannot be parsed" instead of failing the whole erasure.
        var (service, store, _) = Create();
        var duplicate = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, $$"""{"to":"{{UserId}}","to":"{{OtherUserId}}","messages":{{Messages}}}"""));
        var nested = await store.AddAsync(NewItem(LineMcpOutboxKind.Broadcast, $$"""{"messages":[{"type":"text","text":"a","text":"給 {{UserId}}"}]}"""));
        var normal = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId)));

        var result = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(Tally(1, 3, 0, unparsable: 2), result.GetValueOrThrow(), "兩筆重複屬性走字串替換,正常那筆仍被取消。");
        Assert.AreEqual(LineMcpOutboxStatus.Canceled, (await store.GetAsync(normal.Id))!.Status);

        var duplicateItem = (await store.GetAsync(duplicate.Id))!;
        Assert.AreEqual(LineMcpOutboxStatus.PendingReview, duplicateItem.Status, "無法解析就判斷不出寄給誰,所以不取消。");
        Assert.IsFalse(duplicateItem.PayloadJson.Contains(UserId, StringComparison.Ordinal));
        StringAssert.Contains(duplicateItem.PayloadJson, OtherUserId);
        Assert.IsFalse((await store.GetAsync(nested.Id))!.PayloadJson.Contains(UserId, StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task UnparsablePayload_WithoutTheUser_ChangesNothing_AndIsNotCounted()
    {
        var (service, store, _) = Create();
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, "not json at all", LineMcpOutboxStatus.Failed));

        var result = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(Tally(0, 0, 0), result.GetValueOrThrow(), "壞掉的內容沒有該 userId 時全 0,UnparsableCount 也是 0。");
        Assert.AreEqual("not json at all", (await store.GetAsync(added.Id))!.PayloadJson);
    }

    [TestMethod]
    public async Task PayloadThatIsABareJsonString_IsMaskedToo()
    {
        var (service, store, _) = Create();
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Broadcast, $"\"{UserId}\"", LineMcpOutboxStatus.Failed));

        var result = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(Tally(0, 1, 0), result.GetValueOrThrow());
        Assert.AreEqual("\"redacted\"", (await store.GetAsync(added.Id))!.PayloadJson);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    public async Task BlankUserId_IsInvalidRecipient(string? userId)
    {
        var (service, store, _) = Create();
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId)));

        var result = await service.RedactRecipientAsync(userId!);

        Assert.IsTrue(result.IsFailure);
        Assert.AreEqual(LineErrorCodes.McpOutboxInvalidRecipient, result.Error!.Code);
        Assert.AreEqual(ErrorCategory.Validation, result.Error.Category);
        Assert.AreEqual(LineMcpOutboxStatus.PendingReview, (await store.GetAsync(added.Id))!.Status, "空白 userId 不能變成「抹除所有人」。");
    }

    [TestMethod]
    [DataRow("U1", DisplayName = "太短")]
    [DataRow("U0123456789ABCDEF0123456789ABCDEF", DisplayName = "大寫十六進位")]
    [DataRow("U0123456789abcdef0123456789abcde", DisplayName = "長度 32(U 加 31 字)")]
    [DataRow("U0123456789abcdef0123456789abcdef0", DisplayName = "長度 34(U 加 33 字)")]
    [DataRow(" U0123456789abcdef0123456789abcdef", DisplayName = "前面有空白")]
    [DataRow("U0123456789abcdef0123456789abcdef ", DisplayName = "後面有空白")]
    [DataRow("u0123456789abcdef0123456789abcdef", DisplayName = "開頭是小寫 u")]
    [DataRow("U0123456789abcdef0123456789abcdeg", DisplayName = "含非十六進位字元")]
    [DataRow("C0123456789abcdef0123456789abcdef", DisplayName = "群組識別碼不是使用者")]
    public async Task MalformedUserId_IsInvalidRecipient_AndNothingChanges(string userId)
    {
        var (service, store, _) = Create();
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId), summary: "U1 和 U0123 的筆記"));

        var result = await service.RedactRecipientAsync(userId);

        Assert.IsTrue(result.IsFailure);
        Assert.AreEqual(LineErrorCodes.McpOutboxInvalidRecipient, result.Error!.Code);
        Assert.AreEqual(ErrorCategory.Validation, result.Error.Category);
        var item = (await store.GetAsync(added.Id))!;
        Assert.AreEqual(LineMcpOutboxStatus.PendingReview, item.Status);
        Assert.AreEqual("U1 和 U0123 的筆記", item.Summary, "格式不對的 userId 不能拿去做子字串替換。");
    }

    [TestMethod]
    public async Task WellFormedUserId_IsAccepted_EvenWhenNothingMatches()
    {
        var (service, _, _) = Create();

        var result = await service.RedactRecipientAsync("U00000000000000000000000000000000");

        Assert.AreEqual(Tally(0, 0, 0), result.GetValueOrThrow());
    }

    [TestMethod]
    public async Task NonAtomicStore_RedactIsUnsupported_AndNothingChanges()
    {
        var store = new NonAtomicOutboxStore();
        var service = NewService(store, new FakeLineMessagingClient());
        var added = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId)));

        var result = await service.RedactRecipientAsync(UserId);

        Assert.IsTrue(result.IsFailure);
        Assert.AreEqual(LineErrorCodes.McpOutboxRedactUnsupported, result.Error!.Code);
        Assert.AreEqual(PushPayload(UserId), (await store.GetAsync(added.Id))!.PayloadJson);
    }

    [TestMethod]
    public async Task NonAtomicStore_ApproveRejectAndCancelStillWork()
    {
        // 沒有原子介面的自訂 store 退回 0.6.0 的行為,不能壞掉。
        var store = new NonAtomicOutboxStore();
        var messaging = new FakeLineMessagingClient();
        var service = NewService(store, messaging);
        var approve = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId)));
        var reject = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId)));
        var cancel = await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId)));

        Assert.AreEqual(LineMcpOutboxStatus.Sent, (await service.ApproveAndSendAsync(approve.Id)).GetValueOrThrow().Status);
        Assert.AreEqual(LineMcpOutboxStatus.Rejected, (await service.RejectAsync(reject.Id, "不要")).GetValueOrThrow().Status);
        Assert.AreEqual(LineMcpOutboxStatus.Canceled, (await service.CancelAsync(cancel.Id)).GetValueOrThrow().Status);
        Assert.AreEqual(1, messaging.Pushes.Count);
    }

    [TestMethod]
    public async Task ServiceWithoutOverride_DefaultInterfaceImplementationIsUnsupported()
    {
        ILineMcpOutboxService service = new MinimalOutboxService();

        var result = await service.RedactRecipientAsync(UserId);

        Assert.IsTrue(result.IsFailure);
        Assert.AreEqual(LineErrorCodes.McpOutboxRedactUnsupported, result.Error!.Code);
    }

    [TestMethod]
    public async Task Log_CarriesCountsOnly_NeverTheUserId()
    {
        var logger = new RecordingLogger();
        var store = new InMemoryLineMcpOutboxStore();
        var service = NewService(store, new FakeLineMessagingClient(), logger: logger);
        await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId), summary: $"S {UserId}", error: $"E {UserId}"));
        await store.AddAsync(NewItem(LineMcpOutboxKind.Push, $"broken {UserId}", LineMcpOutboxStatus.Failed));

        await service.RedactRecipientAsync(UserId);

        Assert.IsTrue(logger.Entries.Count >= 2, "至少有抹除統計與壞內容兩筆日誌。");
        Assert.IsTrue(logger.Entries.Any(entry => entry.EventId.Id == 5111), "要有筆數日誌。");
        Assert.IsTrue(logger.Entries.Any(entry => entry.EventId.Id == 5112), "壞內容要有警告。");
        foreach (var entry in logger.Entries)
        {
            Assert.IsFalse(entry.Message.Contains(UserId, StringComparison.Ordinal), $"日誌不得含 userId:{entry.Message}");
        }
    }

    [TestMethod]
    public async Task FileStore_RedactSurvivesReload_AndFileHasNoUserId()
    {
        using var directory = new TempDirectory();
        var path = Path.Combine(directory.Path, "outbox.json");
        string pushId;
        string multicastId;
        string broadcastId;
        using (var store = new JsonFileLineMcpOutboxStore(path))
        {
            var service = NewService(store, new FakeLineMessagingClient());
            pushId = (await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(UserId), summary: $"對 {UserId} 推播"))).Id;
            multicastId = (await store.AddAsync(NewItem(LineMcpOutboxKind.Multicast, MulticastPayload([UserId, OtherUserId])))).Id;
            broadcastId = (await store.AddAsync(NewItem(LineMcpOutboxKind.Broadcast, $$"""{"messages":{{Messages}}}""", LineMcpOutboxStatus.Failed, error: $"{UserId} 拒收"))).Id;

            var result = await service.RedactRecipientAsync(UserId);

            Assert.AreEqual(Tally(1, 3, 1), result.GetValueOrThrow());
        }

        var raw = await File.ReadAllTextAsync(path);
        Assert.IsFalse(raw.Contains(UserId, StringComparison.Ordinal), "檔案原文不得再出現該 userId。");
        StringAssert.Contains(raw, OtherUserId);

        using var reloaded = new JsonFileLineMcpOutboxStore(path);
        Assert.AreEqual(LineMcpOutboxStatus.Canceled, (await reloaded.GetAsync(pushId))!.Status);
        Assert.AreEqual(LineMcpOutboxStatus.PendingReview, (await reloaded.GetAsync(multicastId))!.Status);
        CollectionAssert.AreEqual(new[] { OtherUserId }, ReadUserIds((await reloaded.GetAsync(multicastId))!.PayloadJson));
        Assert.AreEqual("redacted 拒收", (await reloaded.GetAsync(broadcastId))!.Error);
    }

    [TestMethod]
    public async Task FileStore_UnknownUser_DoesNotTouchTheFile()
    {
        using var directory = new TempDirectory();
        var path = Path.Combine(directory.Path, "outbox.json");
        using var store = new JsonFileLineMcpOutboxStore(path);
        var service = NewService(store, new FakeLineMessagingClient());
        await store.AddAsync(NewItem(LineMcpOutboxKind.Push, PushPayload(OtherUserId)));

        // 把寫入時間倒回去:之後只要有任何一次寫檔,時間就一定會變。
        // Wind the write time back, so any later write is certain to change it.
        var stamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, stamp);
        var before = await File.ReadAllBytesAsync(path);

        var result = await service.RedactRecipientAsync(UserId);

        Assert.AreEqual(Tally(0, 0, 0), result.GetValueOrThrow());
        Assert.AreEqual(stamp, File.GetLastWriteTimeUtc(path), "查無此人時不得寫檔。");
        CollectionAssert.AreEqual(before, await File.ReadAllBytesAsync(path));
    }

    private static (ILineMcpOutboxService Service, ILineMcpOutboxStore Store, FakeLineMessagingClient Messaging) Create()
    {
        var store = new InMemoryLineMcpOutboxStore();
        var messaging = new FakeLineMessagingClient();
        return (NewService(store, messaging), store, messaging);
    }

    private static string ReadString(string json, string name)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty(name).GetString()!;
    }

    private static List<string> ReadUserIds(string json)
    {
        using var document = JsonDocument.Parse(json);
        return [.. document.RootElement.GetProperty("userIds").EnumerateArray().Select(element => element.GetString()!)];
    }

    /// <summary>
    /// 只實作三個舊方法的待發服務,沒有覆寫 <c>RedactRecipientAsync</c>。
    /// An outbox service implementing only the three old methods, with no <c>RedactRecipientAsync</c> override.
    /// </summary>
    private sealed class MinimalOutboxService : ILineMcpOutboxService
    {
        public Task<Result<LineMcpOutboxItem>> ApproveAndSendAsync(string id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Result<LineMcpOutboxItem>> RejectAsync(string id, string? reason = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Result<LineMcpOutboxItem>> CancelAsync(string id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
