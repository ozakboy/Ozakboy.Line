using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Ozakboy.Line.Liff;
using Ozakboy.Line.Mcp.Tests.TestSupport;
using Ozakboy.Line.Messaging;
using Ozakboy.Line.Tests.TestSupport;
using static Ozakboy.Line.Mcp.Tests.TestSupport.OutboxTestKit;

namespace Ozakboy.Line.Mcp.Tests;

/// <summary>
/// MCP 工具的提案寫入與直送要持服務的共享鎖:抹除(獨佔)必須等它們做完,之後才抹除它們留下的紀錄。
/// An MCP tool's proposal write and direct send hold the service's shared lock: the erasure (exclusive) must wait
/// for them to finish and only then erase the records they leave.
/// </summary>
[TestClass]
public sealed class LineMcpOutboxSharedLockTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    [TestMethod]
    public async Task SendTools_ReviewProposal_ErasureWaitsForTheWrite_ThenCancelsAndMasksIt()
    {
        var store = new StallingOutboxStore();
        var messaging = new FakeLineMessagingClient();
        var service = NewService(store, messaging);
        var tools = new LineSendTools(messaging, store, Options.Create(new LineMcpOptions { SendMode = LineMcpSendMode.Review }), service);
        store.Arm();

        var propose = tools.SendPushAsync(UserId, "嗨");
        await store.Entered.Task.WaitAsync(Patience);
        var redact = service.RedactRecipientAsync(UserId);
        await Task.WhenAny(redact, Task.Delay(300));

        Assert.IsFalse(redact.IsCompleted, "提案正在寫入待審時,抹除必須等它寫完。");

        store.Release.SetResult();
        Assert.IsTrue(Parse(await propose.WaitAsync(Patience)).GetProperty("ok").GetBoolean());
        Assert.AreEqual(Tally(1, 1, 0), (await redact.WaitAsync(Patience)).GetValueOrThrow());

        var item = (await store.ListAsync()).Single();
        Assert.AreEqual(LineMcpOutboxStatus.Canceled, item.Status, "寫完之後才抹除,所以這筆待審推播被取消。");
        Assert.IsFalse(item.PayloadJson.Contains(UserId, StringComparison.Ordinal));
        Assert.AreEqual(0, messaging.Pushes.Count);
    }

    [TestMethod]
    public async Task SendTools_DirectSend_ErasureWaitsForTheWholeSendAndRecord_ThenMasksTheRecord()
    {
        var store = new InMemoryLineMcpOutboxStore();
        var messaging = new FakeLineMessagingClient();
        var gate = PushGateHandle.Install(messaging);
        var service = NewService(store, messaging);
        var tools = new LineSendTools(messaging, store, Options.Create(new LineMcpOptions { SendMode = LineMcpSendMode.Direct }), service);

        var send = tools.SendPushAsync(UserId, "嗨");
        await gate.Entered.Task.WaitAsync(Patience);
        var redact = service.RedactRecipientAsync(UserId);
        await Task.WhenAny(redact, Task.Delay(300));

        Assert.IsFalse(redact.IsCompleted, "直送卡在送出時,抹除不得回傳。");

        gate.Release.SetResult();
        Assert.IsTrue(Parse(await send.WaitAsync(Patience)).GetProperty("ok").GetBoolean());
        Assert.AreEqual(Tally(0, 1, 0), (await redact.WaitAsync(Patience)).GetValueOrThrow());

        Assert.AreEqual(UserId, messaging.Pushes.Single().To, "送出發生在抹除之前,收件人是原本那個人。");
        var item = (await store.ListAsync()).Single();
        Assert.AreEqual(LineMcpOutboxStatus.Sent, item.Status);
        Assert.IsFalse(item.PayloadJson.Contains(UserId, StringComparison.Ordinal), "直送完成之後,紀錄被抹除。");
    }

    [TestMethod]
    public async Task LiffTools_ReviewProposal_ErasureWaitsForTheWrite()
    {
        var store = new StallingOutboxStore();
        var service = NewService(store, new FakeLineMessagingClient());
        var tools = new LineLiffTools(store, Options.Create(new LineMcpOptions { SendMode = LineMcpSendMode.Review }), new FakeLineLiffClient(), service: service);
        store.Arm();

        var propose = tools.CreateLiffAppAsync("full", "https://example.com/app", $"給 {UserId} 的頁面");
        await store.Entered.Task.WaitAsync(Patience);
        var redact = service.RedactRecipientAsync(UserId);
        await Task.WhenAny(redact, Task.Delay(300));

        Assert.IsFalse(redact.IsCompleted, "LIFF 提案正在寫入時,抹除必須等它寫完。");

        store.Release.SetResult();
        Assert.IsTrue(Parse(await propose.WaitAsync(Patience)).GetProperty("ok").GetBoolean());
        Assert.AreEqual(Tally(0, 1, 0), (await redact.WaitAsync(Patience)).GetValueOrThrow());
        Assert.IsFalse((await store.ListAsync()).Single().PayloadJson.Contains(UserId, StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task LiffTools_DirectExecution_ErasureWaitsForTheRecord()
    {
        var store = new StallingOutboxStore();
        var service = NewService(store, new FakeLineMessagingClient());
        var liff = new FakeLineLiffClient();
        var tools = new LineLiffTools(store, Options.Create(new LineMcpOptions { SendMode = LineMcpSendMode.Direct }), liff, service: service);
        store.Arm();

        var create = tools.CreateLiffAppAsync("full", "https://example.com/app", $"給 {UserId} 的頁面");
        await store.Entered.Task.WaitAsync(Patience);
        var redact = service.RedactRecipientAsync(UserId);
        await Task.WhenAny(redact, Task.Delay(300));

        Assert.IsFalse(redact.IsCompleted, "直接模式執行完、紀錄還沒寫入時,抹除必須等。");
        Assert.AreEqual(1, liff.Added.Count, "執行已經發生。");

        store.Release.SetResult();
        Assert.IsTrue(Parse(await create.WaitAsync(Patience)).GetProperty("ok").GetBoolean());
        Assert.AreEqual(Tally(0, 1, 0), (await redact.WaitAsync(Patience)).GetValueOrThrow());
        Assert.IsFalse((await store.ListAsync()).Single().PayloadJson.Contains(UserId, StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task RichMenuTools_ReviewProposal_ErasureWaitsForTheWrite()
    {
        var store = new StallingOutboxStore();
        var messaging = new FakeLineMessagingClient();
        var service = NewService(store, messaging);
        var tools = new LineRichMenuTools(messaging, store, service, Options.Create(new LineMcpOptions { SendMode = LineMcpSendMode.Review }));
        store.Arm();

        var propose = tools.ReplaceRichMenuAsync(MenuNamed(UserId), "https://example.com/menu.png");
        await store.Entered.Task.WaitAsync(Patience);
        var redact = service.RedactRecipientAsync(UserId);
        await Task.WhenAny(redact, Task.Delay(300));

        Assert.IsFalse(redact.IsCompleted, "圖文選單提案正在寫入時,抹除必須等它寫完。");

        store.Release.SetResult();
        Assert.IsTrue(Parse(await propose.WaitAsync(Patience)).GetProperty("ok").GetBoolean());
        Assert.AreEqual(Tally(0, 1, 0), (await redact.WaitAsync(Patience)).GetValueOrThrow());
        Assert.IsFalse((await store.ListAsync()).Single().PayloadJson.Contains(UserId, StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("send")]
    [DataRow("liff")]
    [DataRow("richmenu")]
    public async Task ThroughTheContainer_ProposalWrite_HoldsTheServiceSharedLock(string tool)
    {
        var store = new StallingOutboxStore();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ILineMessagingClient>(new FakeLineMessagingClient());
        services.AddSingleton<ILineLiffClient>(new FakeLineLiffClient());
        services.AddSingleton<ILineMcpOutboxStore>(store);
        services.AddLineMcp(options => options.SendMode = LineMcpSendMode.Review);
        await using var provider = services.BuildServiceProvider();
        var service = provider.GetRequiredService<ILineMcpOutboxService>();

        var sendTools = ActivatorUtilities.CreateInstance<LineSendTools>(provider);
        var liffTools = ActivatorUtilities.CreateInstance<LineLiffTools>(provider);
        var richMenuTools = ActivatorUtilities.CreateInstance<LineRichMenuTools>(provider);
        store.Arm();

        var propose = tool switch
        {
            "send" => sendTools.SendPushAsync(UserId, "嗨"),
            "liff" => liffTools.CreateLiffAppAsync("full", "https://example.com/app", $"給 {UserId} 的頁面"),
            _ => richMenuTools.ReplaceRichMenuAsync(MenuNamed(UserId), "https://example.com/menu.png"),
        };
        await store.Entered.Task.WaitAsync(Patience);
        var redact = service.RedactRecipientAsync(UserId);
        await Task.WhenAny(redact, Task.Delay(300));

        Assert.IsFalse(redact.IsCompleted, "容器組出來的工具必須拿到服務,並在它的共享鎖內寫入。");

        store.Release.SetResult();
        Assert.IsTrue(Parse(await propose.WaitAsync(Patience)).GetProperty("ok").GetBoolean());
        Assert.AreEqual(1, (await redact.WaitAsync(Patience)).GetValueOrThrow().RedactedCount);
        Assert.IsFalse((await store.ListAsync()).Single().PayloadJson.Contains(UserId, StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task ToolsWithoutAService_StillWork_AndTakeNoLock()
    {
        // 不給服務(0.6.0 的建構方式)時工具照常運作,只是沒有「抹除會等它」的保證。
        // Built without a service (the 0.6.0 way) the tools still work, without the "an erasure waits for it" guarantee.
        var store = new InMemoryLineMcpOutboxStore();
        var tools = new LineSendTools(new FakeLineMessagingClient(), store, Options.Create(new LineMcpOptions { SendMode = LineMcpSendMode.Review }));

        var json = Parse(await tools.SendPushAsync(UserId, "嗨"));

        Assert.IsTrue(json.GetProperty("ok").GetBoolean());
        Assert.AreEqual(1, (await store.ListAsync()).Count);
    }

    private static string MenuNamed(string name) =>
        $$$"""{"size":{"width":2500,"height":1686},"selected":false,"name":"選單 {{{name}}}","chatBarText":"開啟選單","areas":[{"bounds":{"x":0,"y":0,"width":2500,"height":1686},"action":{"type":"message","text":"嗨"}}]}""";

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
