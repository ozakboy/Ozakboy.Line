using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Ozakboy.Line.AspNetCore.Liff;

namespace Ozakboy.Line.AspNetCore.Tests.TestSupport;

/// <summary>
/// 代替 LINE 的登入相關端點:依 LINE 官方文件的真實 JSON 格式回應 id token 驗證、access token 驗證與好友狀態。
/// Stands in for LINE's sign-in endpoints, answering id token verification, access token verification and the
/// friendship status in the real JSON shapes of LINE's documentation.
/// </summary>
/// <remarks>
/// 依據(與 <c>LineLoginClientTests</c> 的樣本一致):
/// <c>POST /oauth2/v2.1/verify</c> 成功回 id token 的 claims(iss / sub / aud / exp / iat / amr / name / picture / email),
/// 失敗回 HTTP 400 與 <c>{"error":"invalid_request","error_description":"…"}</c>;
/// <c>GET /oauth2/v2.1/verify?access_token=</c> 成功回 <c>{scope, client_id, expires_in}</c>;
/// <c>GET /friendship/v1/status</c> 回 <c>{friendFlag}</c>;
/// <c>GET /v2/profile</c>(Bearer access token)回 <c>{userId, displayName, pictureUrl, statusMessage}</c>。
/// Basis, matching the samples in <c>LineLoginClientTests</c>: a successful <c>POST /oauth2/v2.1/verify</c> returns
/// the id token claims, a failure is HTTP 400 with <c>{"error":"invalid_request","error_description":"…"}</c>; a
/// successful <c>GET /oauth2/v2.1/verify?access_token=</c> returns <c>{scope, client_id, expires_in}</c>; and
/// <c>GET /friendship/v1/status</c> returns <c>{friendFlag}</c>.
/// </remarks>
internal sealed class FakeLineLoginApi : HttpMessageHandler
{
    /// <summary>測試用的 channel id。The channel id used in tests.</summary>
    internal const string ChannelId = "test-channel-id";

    /// <summary>測試用的 channel secret。The channel secret used in tests.</summary>
    internal const string ChannelSecret = "test-channel-secret";

    private readonly object _gate = new();
    private readonly List<string> _requests = [];

    /// <summary>
    /// id token 驗證端點的回應;預設是合法的 claims。
    /// The id token verification response; valid claims by default.
    /// </summary>
    internal Func<HttpRequestMessage, HttpResponseMessage> IdTokenResponder { get; set; } = _ => Json(HttpStatusCode.OK, IdTokenClaims());

    /// <summary>
    /// access token 驗證端點的回應;預設屬於本 channel。
    /// The access token verification response; belonging to this channel by default.
    /// </summary>
    internal Func<HttpRequestMessage, HttpResponseMessage> AccessTokenResponder { get; set; } = _ => Json(
        HttpStatusCode.OK,
        $$"""{"scope":"profile openid","client_id":"{{ChannelId}}","expires_in":2591659}""");

    /// <summary>
    /// 個人檔案端點(<c>GET /v2/profile</c>)的回應;預設是與 id token 同一位使用者。
    /// The profile endpoint (<c>GET /v2/profile</c>) response; the same user as the id token by default.
    /// </summary>
    internal Func<HttpRequestMessage, HttpResponseMessage> ProfileResponder { get; set; } = _ => Json(HttpStatusCode.OK, ProfileJson("U1234567890abcdef"));

    /// <summary>
    /// 好友狀態端點的回應;預設是已加好友。
    /// The friendship status response; a friend by default.
    /// </summary>
    internal Func<HttpRequestMessage, HttpResponseMessage> FriendshipResponder { get; set; } = _ => Json(HttpStatusCode.OK, """{"friendFlag":true}""");

    /// <summary>
    /// 收到過的請求(方法與位址)。
    /// The requests received, as method and address.
    /// </summary>
    internal IReadOnlyList<string> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    /// <summary>
    /// 組出 id token 驗證成功時的 claims JSON。
    /// Builds the claims JSON of a successful id token verification.
    /// </summary>
    /// <param name="audience">aud。The aud.</param>
    /// <param name="expiresAt">exp。The exp.</param>
    /// <param name="subject">sub。The sub.</param>
    /// <param name="issuer">iss。The iss.</param>
    /// <returns>JSON 文字。The JSON text.</returns>
    internal static string IdTokenClaims(
        string audience = ChannelId,
        DateTimeOffset? expiresAt = null,
        string subject = "U1234567890abcdef",
        string issuer = "https://access.line.me")
    {
        var exp = (expiresAt ?? LiffLoginTestHost.Start.AddHours(1)).ToUnixTimeSeconds();
        var iat = LiffLoginTestHost.Start.AddMinutes(-1).ToUnixTimeSeconds();

        return string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"iss":"{{issuer}}","sub":"{{subject}}","aud":"{{audience}}","exp":{{exp}},"iat":{{iat}},"amr":["linesso"],"name":"阿明","picture":"https://profile.line-scdn.net/abc","email":"ming@example.com"}""");
    }

    /// <summary>
    /// 組出個人檔案端點的成功回應 JSON(欄位依 LINE 文件:userId / displayName / pictureUrl / statusMessage)。
    /// Builds the success JSON of the profile endpoint (fields per LINE's documentation: userId / displayName /
    /// pictureUrl / statusMessage).
    /// </summary>
    /// <param name="userId">userId。The userId.</param>
    /// <returns>JSON 文字。The JSON text.</returns>
    internal static string ProfileJson(string userId) =>
        $$"""{"userId":"{{userId}}","displayName":"阿明","pictureUrl":"https://profile.line-scdn.net/abc","statusMessage":"hello"}""";

    /// <summary>
    /// LINE 對不合法權杖的回應。
    /// LINE's answer to an invalid token.
    /// </summary>
    /// <param name="description">error_description。The error_description.</param>
    /// <returns>HTTP 400 回應。An HTTP 400 response.</returns>
    internal static HttpResponseMessage InvalidRequest(string description) =>
        Json(HttpStatusCode.BadRequest, $$"""{"error":"invalid_request","error_description":"{{description}}"}""");

    /// <summary>
    /// 建立 JSON 回應。
    /// Builds a JSON response.
    /// </summary>
    /// <param name="status">狀態碼。The status code.</param>
    /// <param name="json">內容。The body.</param>
    /// <returns>回應。The response.</returns>
    internal static HttpResponseMessage Json(HttpStatusCode status, string json) => new(status)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    /// <inheritdoc />
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        lock (_gate)
        {
            _requests.Add($"{request.Method} {uri.AbsolutePath}");
        }

        if (uri.AbsolutePath == "/oauth2/v2.1/verify")
        {
            return Task.FromResult(request.Method == HttpMethod.Post ? IdTokenResponder(request) : AccessTokenResponder(request));
        }

        if (uri.AbsolutePath == "/v2/profile")
        {
            return Task.FromResult(ProfileResponder(request));
        }

        return Task.FromResult(uri.AbsolutePath == "/friendship/v1/status"
            ? FriendshipResponder(request)
            : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}

/// <summary>
/// LIFF 登入端點測試共用的主機:TestServer + cookie 認證方案 + 真正的 <c>AddLineLogin</c>,
/// LINE 那一側換成 <see cref="FakeLineLoginApi"/>,時間用 <see cref="FakeTimeProvider"/>。
/// The host shared by the LIFF sign-in endpoint tests: TestServer, a cookie scheme, the real <c>AddLineLogin</c>
/// with LINE's side replaced by <see cref="FakeLineLoginApi"/>, and time from a <see cref="FakeTimeProvider"/>.
/// </summary>
internal sealed class LiffLoginTestHost : IDisposable
{
    /// <summary>測試用的簽入方案名稱。The sign-in scheme used in tests.</summary>
    internal const string Scheme = "liff-test";

    /// <summary>測試用的假時鐘起點。The start of the fake clock.</summary>
    internal static readonly DateTimeOffset Start = new(2026, 10, 27, 8, 0, 0, TimeSpan.Zero);

    private readonly IHost _host;

    private LiffLoginTestHost(IHost host, FakeLineLoginApi api, FakeTimeProvider clock, RecordingLoggerProvider logs)
    {
        _host = host;
        Api = api;
        Clock = clock;
        Logs = logs;
    }

    /// <summary>假的 LINE。The fake LINE.</summary>
    internal FakeLineLoginApi Api { get; }

    /// <summary>假時鐘。The fake clock.</summary>
    internal FakeTimeProvider Clock { get; }

    /// <summary>收集到的記錄。The collected logs.</summary>
    internal RecordingLoggerProvider Logs { get; }

    /// <summary>宿主委派收到過的脈絡。The contexts the host delegate received.</summary>
    internal List<LineLiffLoginContext> Contexts { get; } = [];

    /// <summary>宿主委派簽出去的使用者。The principals the host delegate produced.</summary>
    internal List<ClaimsPrincipal> Principals { get; } = [];

    /// <summary>
    /// 啟動主機。
    /// Starts the host.
    /// </summary>
    /// <param name="api">假的 LINE;<see langword="null"/> 用預設。The fake LINE, or <see langword="null"/> for the default.</param>
    /// <param name="configure">端點設定。The endpoint settings.</param>
    /// <param name="onValidated">宿主委派;<see langword="null"/> 時簽入一個只有 NameIdentifier 的使用者。The host delegate, or <see langword="null"/> to sign in a user with only a NameIdentifier.</param>
    /// <param name="channelSecret">Login channel 的密鑰;傳空字串模擬「未設定」。The Login channel secret; an empty string simulates "not configured".</param>
    /// <returns>主機。The host.</returns>
    internal static async Task<LiffLoginTestHost> StartAsync(
        FakeLineLoginApi? api = null,
        Action<LineLiffLoginOptions>? configure = null,
        Func<LineLiffLoginContext, LineLiffLoginResult>? onValidated = null,
        string channelSecret = FakeLineLoginApi.ChannelSecret)
    {
        api ??= new FakeLineLoginApi();
        var clock = new FakeTimeProvider(Start);
        var logs = new RecordingLoggerProvider();
        LiffLoginTestHost? self = null;

        var host = new HostBuilder()
            .ConfigureWebHost(builder => builder
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddLogging(logging =>
                    {
                        logging.SetMinimumLevel(LogLevel.Trace);
                        logging.AddProvider(logs);
                    });

                    // 先註冊時鐘:AddLineLogin 用的是 TryAdd,先到先贏。
                    // The clock goes in first: AddLineLogin uses TryAdd, so the first registration wins.
                    services.AddSingleton<TimeProvider>(clock);

                    services.AddAuthentication().AddCookie(Scheme);
                    services.AddLineLogin(
                        options =>
                        {
                            options.ChannelId = FakeLineLoginApi.ChannelId;
                            options.ChannelSecret = channelSecret;
                        },
                        pipeline => pipeline.Retry.Policy = RetryPolicy.NoRetry);

                    // 把 Login 的具名 HttpClient 接到假的 LINE 上,整條 Ozakboy.Http 管線照常運作。
                    // The Login named HttpClient is pointed at the fake LINE while the whole Ozakboy.Http pipeline
                    // runs as usual.
                    services.AddHttpClient(LineHttpClientNames.Login).ConfigurePrimaryHttpMessageHandler(() => api);
                })
                .Configure(app =>
                {
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseEndpoints(endpoints => endpoints.MapLineLiffLogin("/liff/login", options =>
                    {
                        options.SignInScheme = Scheme;
                        options.OnTokenValidated = context =>
                        {
                            self!.Contexts.Add(context);
                            var result = onValidated is null ? DefaultResult(context) : onValidated(context);
                            if (result?.Principal is { } principal)
                            {
                                self.Principals.Add(principal);
                            }

                            return Task.FromResult(result!);
                        };

                        configure?.Invoke(options);
                    }));
                }))
            .Build();

        self = new LiffLoginTestHost(host, api, clock, logs);
        await host.StartAsync();
        return self;
    }

    /// <summary>
    /// 預設的宿主決定:簽入一個已驗證的使用者。
    /// The default host decision: sign in an authenticated user.
    /// </summary>
    /// <param name="context">脈絡。The context.</param>
    /// <returns>結果。The result.</returns>
    internal static LineLiffLoginResult DefaultResult(LineLiffLoginContext context) =>
        LineLiffLoginResult.Success(new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, context.UserId)],
            CookieAuthenticationDefaults.AuthenticationScheme)));

    /// <summary>
    /// 取得測試用戶端。
    /// Gets a test client.
    /// </summary>
    /// <returns>用戶端。The client.</returns>
    internal HttpClient CreateClient() => _host.GetTestClient();

    /// <summary>
    /// 對登入端點送出請求。
    /// Posts a request to the sign-in endpoint.
    /// </summary>
    /// <param name="body">請求內容。The body.</param>
    /// <param name="origin">Origin 標頭;<see langword="null"/> 不帶。The Origin header, or <see langword="null"/> to omit it.</param>
    /// <param name="referer">Referer 標頭;<see langword="null"/> 不帶。The Referer header, or <see langword="null"/> to omit it.</param>
    /// <param name="contentType">Content-Type;<see langword="null"/> 用 application/json。The Content-Type, or <see langword="null"/> for application/json.</param>
    /// <param name="content">自訂內容;給了就不用 <paramref name="body"/>。Custom content, which replaces <paramref name="body"/> when given.</param>
    /// <returns>回應。The response.</returns>
    internal async Task<HttpResponseMessage> PostAsync(
        string body,
        string? origin = "http://localhost",
        string? referer = null,
        string? contentType = null,
        HttpContent? content = null)
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/liff/login", UriKind.Relative))
        {
            Content = content ?? new StringContent(body, Encoding.UTF8),
        };

        // 內容型別整串照給(含 charset 等參數),不經 StringContent 建構子的格式檢查。
        // The content type is applied as one string, parameters such as charset included, bypassing the format check
        // in the StringContent constructor.
        request.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(
            contentType ?? content?.Headers.ContentType?.ToString() ?? "application/json");

        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }

        if (referer is not null)
        {
            request.Headers.TryAddWithoutValidation("Referer", referer);
        }

        return await client.SendAsync(request);
    }

    /// <inheritdoc />
    public void Dispose() => _host.Dispose();
}
