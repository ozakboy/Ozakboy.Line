using System.Net;
using Microsoft.Extensions.Time.Testing;
using Ozakboy.Http;
using Ozakboy.Line.Messaging.Quota;
using Ozakboy.Line.Tests.TestSupport;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 推播額度守門員的測試底座:真實的 Messaging 用戶端 + 假 HTTP 處理器 + 假時鐘。
/// The test rig for the push quota guard: a real Messaging client, a fake HTTP handler and a fake clock.
/// </summary>
/// <remarks>
/// 假 LINE 的回應比照真實格式:limited 回 <c>{"type":"limited","value":200}</c>,none 回
/// <c>{"type":"none"}</c>(沒有 value 欄位),consumption 回 <c>{"totalUsage":123}</c>。
/// The fake LINE answers in the real formats: limited as <c>{"type":"limited","value":200}</c>, none as
/// <c>{"type":"none"}</c> (no value field), consumption as <c>{"totalUsage":123}</c>.
/// </remarks>
internal sealed class QuotaTestFixture : IDisposable
{
    internal const string MonthKey = "2026-03";

    private string _quotaJson;
    private string _consumptionJson;

    internal QuotaTestFixture(
        long? total = 200,
        long consumption = 0,
        Action<LinePushQuotaOptions>? configure = null,
        ILinePushRecipientPolicy? policy = null,
        ILinePushLedgerStore? store = null,
        bool withMessaging = true,
        DateTimeOffset? start = null,
        Microsoft.Extensions.Logging.ILogger<LinePushQuotaGuard>? logger = null)
    {
        _quotaJson = total is null ? """{"type":"none"}""" : $$"""{"type":"limited","value":{{total}}}""";
        _consumptionJson = $$"""{"totalUsage":{{consumption}}}""";

        // 2026-03-10 00:00 UTC = 日本時間 09:00,月份鍵 2026-03。
        // 2026-03-10 00:00 UTC is 09:00 Japan time, month key 2026-03.
        Clock = new FakeTimeProvider(start ?? new DateTimeOffset(2026, 3, 10, 0, 0, 0, TimeSpan.Zero));
        Handler = new FakeHttpMessageHandler(Respond);
        Delay = new QuotaDelayingHandler(Handler);
        Messaging = new LineMessagingClient(
            new HttpPipelineClient(new HttpClient(Delay)),
            Microsoft.Extensions.Options.Options.Create(new LineMessagingOptions { ChannelAccessToken = "test-channel-access-token" }));
        Store = store ?? new InMemoryLinePushLedgerStore();
        GuardOptions = new LinePushQuotaOptions();
        configure?.Invoke(GuardOptions);
        Guard = new LinePushQuotaGuard(Store, withMessaging ? Messaging : null, GuardOptions, policy, Clock, logger);
    }

    internal FakeTimeProvider Clock { get; }

    internal FakeHttpMessageHandler Handler { get; }

    /// <summary>額度端點的延遲閘門。The delay gate of the quota endpoint.</summary>
    internal QuotaDelayingHandler Delay { get; }

    internal LineMessagingClient Messaging { get; }

    internal ILinePushLedgerStore Store { get; }

    internal LinePushQuotaOptions GuardOptions { get; }

    internal LinePushQuotaGuard Guard { get; }

    /// <summary>讓額度與用量端點都回失敗。Makes the quota and consumption endpoints fail.</summary>
    internal bool LineFails { get; set; }

    /// <summary>只讓用量端點(consumption)回失敗,額度端點照常。Makes only the consumption endpoint fail; the quota endpoint answers normally.</summary>
    internal bool ConsumptionFails { get; set; }

    /// <summary>讓推播端點回失敗。Makes the push endpoints fail.</summary>
    internal bool PushFails { get; set; }

    /// <summary><see cref="PushFails"/> 時回的狀態碼;預設 500。The status code <see cref="PushFails"/> answers with; 500 by default.</summary>
    internal HttpStatusCode PushFailureStatus { get; set; } = HttpStatusCode.InternalServerError;

    /// <summary>設定後,推播端點在處理器層擲出這個例外(模擬沒收到回應的網路錯誤)。When set, the push endpoints throw it at the handler level (a network error without a response).</summary>
    internal Exception? PushException { get; set; }

    /// <summary>額度端點(不含 consumption)被呼叫的次數。How many times the quota endpoint (not consumption) was called.</summary>
    internal int QuotaRequests => Handler.Requests.Count(request => request.Uri.AbsolutePath.EndsWith("/quota", StringComparison.Ordinal));

    /// <summary>推播與多人推播端點被呼叫的次數。How many times the push and multicast endpoints were called.</summary>
    internal int SendRequests => Handler.Requests.Count(request =>
        request.Uri.AbsolutePath.EndsWith("/push", StringComparison.Ordinal)
        || request.Uri.AbsolutePath.EndsWith("/multicast", StringComparison.Ordinal));

    internal void SetLimited(long total, long consumption)
    {
        _quotaJson = $$"""{"type":"limited","value":{{total}}}""";
        _consumptionJson = $$"""{"totalUsage":{{consumption}}}""";
    }

    internal void SetNone(long consumption = 0)
    {
        _quotaJson = """{"type":"none"}""";
        _consumptionJson = $$"""{"totalUsage":{{consumption}}}""";
    }

    /// <summary>直接指定額度端點的回應內容(用來造出格式不對的回應)。Sets the quota endpoint's body directly (to build malformed answers).</summary>
    internal void SetRawQuota(string json) => _quotaJson = json;

    /// <summary>
    /// 在帳本裡直接放一筆紀錄(建立與更新時間都是現在)。
    /// Puts a record straight into the ledger (created and updated now).
    /// </summary>
    internal async Task SeedAsync(string? recipientKey, string status, long cost = 1, string monthKey = MonthKey, int tier = 1)
    {
        var now = Clock.GetUtcNow();
        var added = await Store.AddAsync(
        [
            new LinePushLedgerEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                RecipientKey = recipientKey,
                Category = "seed",
                Tier = tier,
                Cost = cost,
                MonthKey = monthKey,
                Status = status,
                CreatedAt = now,
                UpdatedAt = now,
            },
        ]);
        Assert.IsTrue(added.IsSuccess);
    }

    internal async Task<LinePushQuotaDecision> ReserveAsync(int tier, string key = "U1", string category = "test")
    {
        var result = await Guard.TryReserveAsync(LinePushReservationRequest.ForPush(key, category, tier));
        Assert.IsTrue(result.IsSuccess, result.Error?.Message);
        return result.GetValueOrThrow();
    }

    /// <summary>以呼叫端給的成本預留一筆 broadcast(沒有收件人鍵)。Reserves a broadcast (no recipient keys) at the caller's cost.</summary>
    internal async Task<LinePushQuotaDecision> ReserveBroadcastAsync(int tier, long cost)
    {
        var result = await Guard.TryReserveAsync(LinePushReservationRequest.ForBroadcast(cost, "test", tier));
        Assert.IsTrue(result.IsSuccess, result.Error?.Message);
        return result.GetValueOrThrow();
    }

    internal async Task<LinePushQuotaStatus> StatusAsync()
    {
        var result = await Guard.GetStatusAsync();
        Assert.IsTrue(result.IsSuccess, result.Error?.Message);
        return result.GetValueOrThrow();
    }

    internal async Task<IReadOnlyList<LinePushLedgerEntry>> LedgerAsync(string monthKey = MonthKey)
    {
        var listed = await Store.ListMonthAsync(monthKey);
        Assert.IsTrue(listed.IsSuccess);
        return listed.GetValueOrThrow();
    }

    public void Dispose()
    {
        Guard.Dispose();
        (Store as IDisposable)?.Dispose();
    }

    private HttpResponseMessage Respond(HttpRequestMessage request, string? body)
    {
        var path = request.RequestUri!.AbsolutePath;
        var isQuota = path.Contains("/quota", StringComparison.Ordinal);

        if (isQuota && (LineFails || (ConsumptionFails && path.EndsWith("/quota/consumption", StringComparison.Ordinal))))
        {
            return Json("""{"message":"fake failure"}""", HttpStatusCode.InternalServerError);
        }

        if (!isQuota && PushException is not null)
        {
            throw PushException;
        }

        if (!isQuota && PushFails)
        {
            return Json("""{"message":"fake failure"}""", PushFailureStatus);
        }

        if (path.EndsWith("/quota/consumption", StringComparison.Ordinal))
        {
            return Json(_consumptionJson);
        }

        if (path.EndsWith("/quota", StringComparison.Ordinal))
        {
            return Json(_quotaJson);
        }

        return Json(path.EndsWith("/push", StringComparison.Ordinal) ? """{"sentMessages":[{"id":"1"}]}""" : "{}");
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
}
