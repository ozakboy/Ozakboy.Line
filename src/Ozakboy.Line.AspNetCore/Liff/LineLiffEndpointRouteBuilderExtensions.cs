using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Ozakboy.Core.Abstractions;
using Ozakboy.Http;
using Ozakboy.Line.Login;

namespace Ozakboy.Line.AspNetCore.Liff;

/// <summary>
/// 掛上 LIFF 登入端點:前端把 LIFF 取得的 id token(與選填的 access token)POST 上來,伺服器驗證後簽入宿主的認證方案。
/// Maps the LIFF sign-in endpoint: the front end POSTs the id token (and optionally the access token) it got from
/// LIFF, and the server verifies them and signs in to the host's authentication scheme.
/// </summary>
/// <remarks>
/// <para>
/// 請求:<c>POST</c>、<c>Content-Type: application/json</c>、內容 <c>{ "idToken": "…", "accessToken": "…"(選填) }</c>。
/// 所有回應(含錯誤)都帶 <c>Cache-Control: no-store</c> 與 <c>Pragma: no-cache</c>;錯誤內容只有
/// <c>{ "error": "&lt;代碼&gt;" }</c>,不轉述 LINE 的回應或驗證細節。
/// Request: <c>POST</c>, <c>Content-Type: application/json</c>, body <c>{ "idToken": "…", "accessToken": "…" (optional) }</c>.
/// Every response, errors included, carries <c>Cache-Control: no-store</c> and <c>Pragma: no-cache</c>; an error
/// body is only <c>{ "error": "&lt;code&gt;" }</c> and never relays LINE's answer or any verification detail.
/// </para>
/// <para>
/// 狀態碼:403 <c>origin_not_allowed</c>;400 <c>invalid_request</c>;401 <c>invalid_token</c>(LINE 認為權杖不合法,
/// 或 aud / client_id / 到期不符)與 <c>login_rejected</c>(宿主拒絕);503 <c>line_unavailable</c>(網路、逾時、5xx、429
/// 或 LINE Login 未設定,與權杖本身無關);200 成功。
/// Status codes: 403 <c>origin_not_allowed</c>; 400 <c>invalid_request</c>; 401 <c>invalid_token</c> (LINE judged
/// the token invalid, or the aud / client_id / expiry did not match) and <c>login_rejected</c> (the host refused);
/// 503 <c>line_unavailable</c> (network, timeout, 5xx, 429 or LINE Login not configured, nothing to do with the
/// token itself); 200 on success.
/// </para>
/// <para>
/// 端點<b>不做限流</b>也不附前端 JavaScript:限流請在宿主用回傳值的 <c>RequireRateLimiting</c> 加上。
/// The endpoint does <b>no rate limiting</b> and ships no front-end JavaScript: add rate limiting in the host with
/// <c>RequireRateLimiting</c> on the returned builder.
/// </para>
/// <para>
/// 安全注意事項:(1) Origin / Referer 檢查是 <b>CSRF 防護,不是存取控制</b>(非瀏覽器的用戶端可以任意偽造標頭),
/// 真正的把關是 id token 驗證,宿主應加 <c>RequireRateLimiting</c>;(2) 端點成功時會<b>覆蓋目前已登入同方案的身分</b>;
/// (3) <b>帳號連結</b>(把 LINE 綁到既有帳號)不要在 <see cref="LineLiffLoginOptions.OnTokenValidated"/> 做,
/// 這個端點不要求既有登入,應另開一個要求既有登入的端點;(4) id token 是 <b>bearer 憑證</b>,拿到的人就能登入,
/// 不可寫入日誌、網址或第三方請求。有帶 access token 時,端點會以 LINE 的個人檔案端點確認它與 id token 是同一位使用者
/// (userId 與 <c>sub</c> 相同),不同一人回 401 <c>invalid_token</c>;id token 的 <c>sub</c> 空白或 <c>iss</c> 不是
/// <c>https://access.line.me</c> 也回 401。
/// Security notes: (1) the Origin / Referer check is <b>CSRF protection, not access control</b> (a non-browser client
/// can forge the headers); the real gate is the id token verification, and the host should add
/// <c>RequireRateLimiting</c>; (2) on success the endpoint <b>overwrites any identity already signed in to the same
/// scheme</b>; (3) <b>account linking</b> (attaching a LINE identity to an existing account) must not be done in
/// <see cref="LineLiffLoginOptions.OnTokenValidated"/>, because this endpoint does not require an existing sign-in;
/// use a separate endpoint that does; (4) the id token is a <b>bearer credential</b>: whoever holds it can sign in, so
/// it must never reach logs, URLs or third-party requests. When an access token is supplied, the endpoint confirms
/// through LINE's profile endpoint that it belongs to the same user as the id token (userId equals <c>sub</c>) and
/// answers 401 <c>invalid_token</c> otherwise; a blank <c>sub</c> or an <c>iss</c> other than
/// <c>https://access.line.me</c> is also a 401.
/// </para>
/// </remarks>
public static partial class LineLiffEndpointRouteBuilderExtensions
{
    private const string ErrorOriginNotAllowed = "origin_not_allowed";
    private const string ErrorInvalidRequest = "invalid_request";
    private const string ErrorInvalidToken = "invalid_token";
    private const string ErrorLineUnavailable = "line_unavailable";
    private const string ErrorLoginRejected = "login_rejected";

    /// <summary>
    /// 掛上 LIFF 登入端點(只收 POST)。
    /// Maps the LIFF sign-in endpoint, accepting POST only.
    /// </summary>
    /// <param name="endpoints">端點路由建構器。The endpoint route builder.</param>
    /// <param name="pattern">路由樣式。The route pattern.</param>
    /// <param name="configure">設定委派。The settings delegate.</param>
    /// <returns>端點慣例建構器,宿主可再加 <c>RequireRateLimiting</c> 等。The endpoint convention builder, to which the host can add <c>RequireRateLimiting</c> and the like.</returns>
    /// <remarks>
    /// 設定在<b>掛端點當下</b>快照,之後再改 <paramref name="configure"/> 裡的物件不生效。
    /// Origin 檢查只是 CSRF 防護、不是存取控制,宿主應加 <c>RequireRateLimiting</c>;端點會覆蓋目前已登入同方案的身分;
    /// 帳號連結不要在 <see cref="LineLiffLoginOptions.OnTokenValidated"/> 做,應走另一個要求既有登入的端點;id token 是 bearer 憑證。
    /// The settings are snapshotted <b>while mapping</b>; changing the object afterwards has no effect.
    /// The Origin check is CSRF protection and not access control, so the host should add <c>RequireRateLimiting</c>;
    /// the endpoint overwrites any identity already signed in to the same scheme; account linking does not belong in
    /// <see cref="LineLiffLoginOptions.OnTokenValidated"/> but in a separate endpoint that requires an existing
    /// sign-in; the id token is a bearer credential.
    /// </remarks>
    /// <exception cref="ArgumentNullException">任一參數為 <see langword="null"/>。Any argument is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// 在<b>掛端點當下</b>擲出:沒有註冊 <see cref="ILineLoginClient"/>(請呼叫 <c>services.AddLineLogin(...)</c>)、
    /// <see cref="LineLiffLoginOptions.SignInScheme"/> 空白、<see cref="LineLiffLoginOptions.OnTokenValidated"/> 為 <see langword="null"/>、
    /// 請求內容上限不是正數,或 <see cref="LineLiffLoginOptions.AllowedOrigins"/> 有不是 origin 的項目。
    /// Thrown <b>while mapping</b>: no <see cref="ILineLoginClient"/> is registered (call <c>services.AddLineLogin(...)</c>),
    /// <see cref="LineLiffLoginOptions.SignInScheme"/> is blank, <see cref="LineLiffLoginOptions.OnTokenValidated"/> is
    /// <see langword="null"/>, the body limit is not positive, or an entry of <see cref="LineLiffLoginOptions.AllowedOrigins"/>
    /// is not an origin.
    /// </exception>
    public static IEndpointConventionBuilder MapLineLiffLogin(
        this IEndpointRouteBuilder endpoints,
        string pattern,
        Action<LineLiffLoginOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new LineLiffLoginOptions();
        configure(options);

        RequireService(endpoints, typeof(ILineLoginClient), "ILineLoginClient(請呼叫 services.AddLineLogin(...))");
        RequireService(endpoints, typeof(IOptions<LineLoginOptions>), "IOptions<LineLoginOptions>(請呼叫 services.AddLineLogin(...))");

        if (string.IsNullOrWhiteSpace(options.SignInScheme))
        {
            throw new InvalidOperationException(
                "LIFF 登入端點必須設定 SignInScheme。The LIFF sign-in endpoint needs SignInScheme to be set.");
        }

        if (options.OnTokenValidated is null)
        {
            throw new InvalidOperationException(
                "LIFF 登入端點必須設定 OnTokenValidated。The LIFF sign-in endpoint needs OnTokenValidated to be set.");
        }

        if (options.MaxRequestBodyBytes <= 0)
        {
            throw new InvalidOperationException(
                "MaxRequestBodyBytes 必須大於 0。MaxRequestBodyBytes must be greater than 0.");
        }

        var settings = new Settings(
            options.SignInScheme,
            NormalizeAllowedOrigins(options.AllowedOrigins),
            options.QueryFriendship,
            options.MaxRequestBodyBytes,
            options.OnTokenValidated);

        return endpoints.MapPost(pattern, (HttpContext context) => HandleAsync(context, settings));
    }

    /// <summary>
    /// 處理一次登入請求。
    /// Handles one sign-in request.
    /// </summary>
    /// <param name="context">請求內容。The HTTP context.</param>
    /// <param name="settings">掛端點時快照的設定。The settings snapshotted while mapping.</param>
    private static async Task HandleAsync(HttpContext context, Settings settings)
    {
        var cancellationToken = context.RequestAborted;
        var logger = CreateLogger(context);

        ApplyNoStore(context.Response);

        // 第一關:origin。擋在讀內容之前,不符的請求連 body 都不碰。
        // Gate one: origin. It comes before any body is read, so a request from the wrong origin never has its body
        // touched.
        if (!IsOriginAllowed(context.Request, settings.AllowedOrigins))
        {
            Log.OriginRejected(logger);
            await WriteErrorAsync(context, StatusCodes.Status403Forbidden, ErrorOriginNotAllowed).ConfigureAwait(false);
            return;
        }

        var request = await ReadRequestAsync(context.Request, settings.MaxRequestBodyBytes, cancellationToken).ConfigureAwait(false);
        if (request is null)
        {
            Log.InvalidRequest(logger);
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, ErrorInvalidRequest).ConfigureAwait(false);
            return;
        }

        var login = context.RequestServices.GetRequiredService<ILineLoginClient>();
        var channelId = context.RequestServices.GetRequiredService<IOptions<LineLoginOptions>>().Value.ChannelId;
        var now = (context.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow();

        // id token:先讓 LINE 驗,再自己對 aud 與 exp(LINE 的回應是對方說了算的資料,不照單全收)。
        // The id token: LINE verifies it first, then aud and exp are checked locally (LINE's answer is data from
        // another party and is not taken at face value).
        var idToken = await login.VerifyIdTokenAsync(request.IdToken, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (idToken.IsFailure)
        {
            await RejectVerificationAsync(context, logger, idToken.Error).ConfigureAwait(false);
            return;
        }

        var payload = idToken.GetValueOrThrow();

        // sub 與 iss 也不照單全收:沒有 sub 就沒有可綁定的身分,iss 不是 LINE 代表權杖不是 LINE 簽發的。
        // sub and iss are not taken at face value either: without a sub there is no identity to bind to, and an
        // iss other than LINE's means the token was not issued by LINE.
        if (string.IsNullOrWhiteSpace(payload.Subject))
        {
            Log.SubjectMissing(logger);
            await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, ErrorInvalidToken).ConfigureAwait(false);
            return;
        }

        if (!string.Equals(payload.Issuer, LineLoginAuthenticationDefaults.Issuer, StringComparison.Ordinal))
        {
            Log.IssuerMismatch(logger);
            await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, ErrorInvalidToken).ConfigureAwait(false);
            return;
        }

        if (!string.Equals(payload.Audience, channelId, StringComparison.Ordinal))
        {
            Log.AudienceMismatch(logger);
            await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, ErrorInvalidToken).ConfigureAwait(false);
            return;
        }

        if (payload.ExpiresAt <= now)
        {
            Log.IdTokenExpired(logger);
            await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, ErrorInvalidToken).ConfigureAwait(false);
            return;
        }

        bool? isFriend = null;
        if (request.AccessToken is { } accessToken)
        {
            var tokenInfo = await login.VerifyAccessTokenAsync(accessToken, cancellationToken).ConfigureAwait(false);
            if (tokenInfo.IsFailure)
            {
                await RejectVerificationAsync(context, logger, tokenInfo.Error).ConfigureAwait(false);
                return;
            }

            if (!string.Equals(tokenInfo.GetValueOrThrow().ClientId, channelId, StringComparison.Ordinal))
            {
                Log.AccessTokenClientMismatch(logger);
                await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, ErrorInvalidToken).ConfigureAwait(false);
                return;
            }

            // 綁定身分:access token 屬於本 channel 還不夠,它必須和 id token 是同一個人,
            // 否則攻擊者可拿自己的 id token 搭配別人的 access token,讓 isFriend 之類的資訊張冠李戴。
            // Identity binding: an access token that belongs to this channel is not enough, it must belong to the
            // same person as the id token, or a caller could pair their own id token with someone else's access
            // token and have isFriend and the like attributed to the wrong person.
            var profile = await login.GetProfileAsync(accessToken, cancellationToken).ConfigureAwait(false);
            if (profile.IsFailure)
            {
                await RejectVerificationAsync(context, logger, profile.Error).ConfigureAwait(false);
                return;
            }

            if (!string.Equals(profile.GetValueOrThrow().UserId, payload.Subject, StringComparison.Ordinal))
            {
                Log.AccessTokenSubjectMismatch(logger);
                await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, ErrorInvalidToken).ConfigureAwait(false);
                return;
            }

            if (settings.QueryFriendship)
            {
                // 好友狀態只是附加資訊:查不到不擋登入,IsFriend 維持 null。
                // The friendship status is extra information: failing to read it does not block the sign-in and
                // IsFriend stays null.
                var friendship = await login.GetFriendshipStatusAsync(accessToken, cancellationToken).ConfigureAwait(false);
                if (friendship.IsSuccess)
                {
                    isFriend = friendship.GetValueOrThrow();
                }
                else
                {
                    Log.FriendshipUnavailable(logger, friendship.Error.Code);                }
            }
        }

        var decision = await settings.OnTokenValidated(new LineLiffLoginContext
        {
            HttpContext = context,
            UserId = payload.Subject,
            Name = payload.Name,
            Picture = payload.Picture,
            Email = payload.Email,
            IsFriend = isFriend,
            IdToken = payload,
            RequestAborted = cancellationToken,
        }).ConfigureAwait(false);

        if (decision is not { Succeeded: true, Principal: { } principal }
            || !principal.Identities.Any(identity => identity.IsAuthenticated))
        {
            Log.LoginRejected(logger);
            await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, ErrorLoginRejected).ConfigureAwait(false);
            return;
        }


        if (isFriend is { } friend)
        {
            AddIsFriendClaim(principal, friend);
        }

        await context.SignInAsync(settings.SignInScheme, principal, decision.Properties).ConfigureAwait(false);

        // 簽入(例如 cookie 方案)會寫自己的快取標頭,這裡在寫內容前再確認一次。
        // Signing in (a cookie scheme, say) writes cache headers of its own; they are set again here before the
        // body is written.
        ApplyNoStore(context.Response);
        await WriteSuccessAsync(context, payload.Subject, payload.Name, isFriend, decision.ReturnUrl).ConfigureAwait(false);
    }

    /// <summary>
    /// 依 LINE 驗證失敗的性質回 401 或 503。
    /// Answers 401 or 503 according to the nature of a LINE verification failure.
    /// </summary>
    /// <param name="context">請求內容。The HTTP context.</param>
    /// <param name="logger">記錄器。The logger.</param>
    /// <param name="error">失敗內容。The failure.</param>
    private static async Task RejectVerificationAsync(HttpContext context, ILogger logger, Error error)
    {
        if (string.Equals(error.Code, LineErrorCodes.NotConfigured, StringComparison.Ordinal))
        {
            Log.LoginNotConfigured(logger);
            await WriteErrorAsync(context, StatusCodes.Status503ServiceUnavailable, ErrorLineUnavailable).ConfigureAwait(false);
            return;
        }

        // 只記失敗代碼,不記錯誤訊息:訊息可能帶有 LINE 回應的片段。
        // Only the failure code is logged, never the message, which can carry a fragment of LINE's answer.
        if (IsTokenRejection(error))
        {
            Log.TokenRejected(logger, error.Code);
            await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, ErrorInvalidToken).ConfigureAwait(false);
            return;
        }

        Log.LineUnavailable(logger, error.Code);
        await WriteErrorAsync(context, StatusCodes.Status503ServiceUnavailable, ErrorLineUnavailable).ConfigureAwait(false);
    }

    /// <summary>
    /// 判斷失敗是不是「LINE 認為這個權杖不合法」:HTTP 4xx(408 與 429 除外)。
    /// Tells whether a failure means "LINE judged this token invalid": an HTTP 4xx other than 408 and 429.
    /// </summary>
    /// <param name="error">失敗內容。The failure.</param>
    /// <returns>是權杖被拒為 <see langword="true"/>;網路、逾時、5xx、429 與其他非預期失敗為 <see langword="false"/>。<see langword="true"/> for a rejected token; <see langword="false"/> for network, timeout, 5xx, 429 and other unexpected failures.</returns>
    private static bool IsTokenRejection(Error error)
    {
        // 狀態碼是最可靠的依據;沒有狀態碼(沒收到回應)時才看分類。
        // The status code is the most reliable evidence; the category is consulted only without one (no response
        // was received).
        if (error.TryGetInt64(HttpErrorDataKeys.StatusCode, out var status))
        {
            return status is >= 400 and < 500 and not 408 and not 429;
        }

        return error.Category is ErrorCategory.Validation
            or ErrorCategory.Unauthorized
            or ErrorCategory.Forbidden
            or ErrorCategory.NotFound
            or ErrorCategory.Conflict;
    }

    /// <summary>
    /// 在主 identity 沒有好友宣告時補上。
    /// Adds the friendship claim to the primary identity when it has none.
    /// </summary>
    /// <param name="principal">要簽入的使用者。The user to sign in.</param>
    /// <param name="isFriend">好友狀態。The friendship status.</param>
    private static void AddIsFriendClaim(ClaimsPrincipal principal, bool isFriend)
    {
        var identity = principal.Identity as ClaimsIdentity
            ?? principal.Identities.First(candidate => candidate.IsAuthenticated);

        if (identity.HasClaim(claim => string.Equals(claim.Type, LineClaimTypes.IsFriend, StringComparison.Ordinal)))
        {
            return;
        }

        // 字串格式與 LineLoginAuthenticationHandler 一致:"true" / "false",型別 Boolean。
        // The string form matches LineLoginAuthenticationHandler: "true" / "false" with the Boolean value type.
        identity.AddClaim(new Claim(
            LineClaimTypes.IsFriend,
            isFriend ? "true" : "false",
            ClaimValueTypes.Boolean,
            LineLoginAuthenticationDefaults.Issuer));
    }

    /// <summary>
    /// 讀取並解析請求內容;任何不合格的情形回傳 <see langword="null"/>。
    /// Reads and parses the request body, returning <see langword="null"/> for any irregularity.
    /// </summary>
    /// <param name="request">請求。The request.</param>
    /// <param name="maxBytes">內容位元組上限。The body limit in bytes.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>解析結果或 <see langword="null"/>。The parsed request, or <see langword="null"/>.</returns>
    private static async Task<LoginRequest?> ReadRequestAsync(HttpRequest request, long maxBytes, CancellationToken cancellationToken)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType)
            || !string.Equals(contentType.MediaType.Value, "application/json", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (request.ContentLength is { } declared && declared > maxBytes)
        {
            return null;
        }

        // 不信任 Content-Length(分塊傳輸沒有它):實際讀到超過上限就停。
        // Content-Length is not trusted (chunked transfer has none): reading stops as soon as the limit is passed.
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        try
        {
            using var document = JsonDocument.Parse(buffer.ToArray());
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("idToken", out var idToken)
                || idToken.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(idToken.GetString()))
            {
                return null;
            }

            string? accessToken = null;
            if (root.TryGetProperty("accessToken", out var accessElement) && accessElement.ValueKind != JsonValueKind.Null)
            {
                if (accessElement.ValueKind != JsonValueKind.String)
                {
                    return null;
                }

                accessToken = accessElement.GetString();
            }

            return new LoginRequest(idToken.GetString()!, string.IsNullOrWhiteSpace(accessToken) ? null : accessToken);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// 檢查請求來源是否在允許清單內。
    /// Checks whether the request's origin is in the allow-list.
    /// </summary>
    /// <param name="request">請求。The request.</param>
    /// <param name="allowed">正規化後的允許清單;空表示只允許自己。The normalised allow-list; empty means the site itself only.</param>
    /// <returns>允許為 <see langword="true"/>。<see langword="true"/> when allowed.</returns>
    private static bool IsOriginAllowed(HttpRequest request, HashSet<string> allowed)
    {
        string? origin;
        var originHeader = request.Headers.Origin;
        if (originHeader.Count > 0)
        {
            // Origin 標頭存在就只看它;重複的標頭視為不合格。
            // When an Origin header exists only it counts; a repeated header is an irregularity.
            origin = originHeader.Count == 1 ? NormalizeOrigin(originHeader[0]) : null;
        }
        else
        {
            var referer = request.Headers.Referer;
            origin = referer.Count == 1 ? NormalizeOrigin(referer[0]) : null;
        }

        if (origin is null)
        {
            return false;
        }

        return allowed.Count == 0
            ? string.Equals(origin, SelfOrigin(request), StringComparison.Ordinal)
            : allowed.Contains(origin);
    }

    /// <summary>
    /// 請求本身的 origin(正規化後)。
    /// The request's own origin, normalised.
    /// </summary>
    /// <param name="request">請求。The request.</param>
    /// <returns>origin 字串。The origin string.</returns>
    private static string SelfOrigin(HttpRequest request) =>
        ComposeOrigin(request.Scheme, request.Host.Host, request.Host.Port);

    /// <summary>
    /// 把網址或 origin 字串正規化成 <c>scheme://host[:port]</c>(小寫、省略預設埠、不含路徑);不是 http(s) 位址時回傳 <see langword="null"/>。
    /// Normalises a URL or origin string to <c>scheme://host[:port]</c> (lower case, default port omitted, no path),
    /// returning <see langword="null"/> when it is not an http(s) address.
    /// </summary>
    /// <param name="value">原始字串。The raw string.</param>
    /// <returns>正規化後的 origin 或 <see langword="null"/>。The normalised origin, or <see langword="null"/>.</returns>
    private static string? NormalizeOrigin(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrEmpty(uri.Host))
        {
            return null;
        }

        // 用 IdnHost:Unicode 網域與瀏覽器送的 punycode Origin 才會落在同一個字串(設定端與請求端都走這裡)。
        // IdnHost is used so a Unicode domain and the punycode Origin a browser sends land on the same string (both
        // the settings side and the request side go through here).
        return ComposeOrigin(uri.Scheme, uri.IdnHost, uri.IsDefaultPort ? null : uri.Port);
    }

    /// <summary>
    /// 組出正規化的 origin。
    /// Composes a normalised origin.
    /// </summary>
    /// <param name="scheme">協定。The scheme.</param>
    /// <param name="host">主機。The host.</param>
    /// <param name="port">埠;<see langword="null"/> 表示沒有指定。The port, or <see langword="null"/> when unspecified.</param>
    /// <returns>origin 字串。The origin string.</returns>
    private static string ComposeOrigin(string scheme, string host, int? port)
    {
        var lowerScheme = scheme.ToLowerInvariant();
        var defaultPort = lowerScheme == Uri.UriSchemeHttps ? 443 : 80;
        var origin = $"{lowerScheme}://{host.ToLowerInvariant()}";

        return port is { } explicitPort && explicitPort != defaultPort
            ? origin + ":" + explicitPort.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : origin;
    }

    /// <summary>
    /// 把設定裡的允許清單正規化;不是 origin 的項目在掛端點當下就擲出。
    /// Normalises the allow-list from the settings; an entry that is not an origin throws while mapping.
    /// </summary>
    /// <param name="origins">設定的清單。The configured list.</param>
    /// <returns>正規化後的集合。The normalised set.</returns>
    private static HashSet<string> NormalizeAllowedOrigins(IList<string> origins)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in origins)
        {
            var normalized = NormalizeOrigin(entry);
            if (normalized is null || !Uri.TryCreate(entry, UriKind.Absolute, out var uri) || uri.PathAndQuery != "/" || uri.Fragment.Length > 0)
            {
                throw new InvalidOperationException(
                    $"AllowedOrigins 的項目必須是 scheme://host[:port](不含路徑):{entry}。An AllowedOrigins entry must be scheme://host[:port] without a path: {entry}.");
            }

            result.Add(normalized);
        }

        return result;
    }

    /// <summary>
    /// 設定回應不可被快取。
    /// Marks the response as uncacheable.
    /// </summary>
    /// <param name="response">回應。The response.</param>
    private static void ApplyNoStore(HttpResponse response)
    {
        response.Headers.CacheControl = "no-store";
        response.Headers.Pragma = "no-cache";
    }

    /// <summary>
    /// 寫出只有錯誤代碼的 JSON。
    /// Writes a JSON body holding only an error code.
    /// </summary>
    /// <param name="context">請求內容。The HTTP context.</param>
    /// <param name="statusCode">狀態碼。The status code.</param>
    /// <param name="error">錯誤代碼(固定常數)。The error code, a fixed constant.</param>
    private static async Task WriteErrorAsync(HttpContext context, int statusCode, string error)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsync($"{{\"error\":\"{error}\"}}", context.RequestAborted).ConfigureAwait(false);
    }

    /// <summary>
    /// 寫出成功的 JSON。
    /// Writes the success JSON.
    /// </summary>
    /// <param name="context">請求內容。The HTTP context.</param>
    /// <param name="userId">LINE 使用者識別碼。The LINE user identifier.</param>
    /// <param name="name">顯示名稱。The display name.</param>
    /// <param name="isFriend">好友狀態。The friendship status.</param>
    /// <param name="returnUrl">返回位址;<see langword="null"/> 時不輸出。The return URL, left out when <see langword="null"/>.</param>
    private static async Task WriteSuccessAsync(HttpContext context, string userId, string? name, bool? isFriend, string? returnUrl)
    {
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "application/json; charset=utf-8";

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("userId", userId);
            writer.WriteString("name", name);

            if (isFriend is { } friend)
            {
                writer.WriteBoolean("isFriend", friend);
            }
            else
            {
                writer.WriteNull("isFriend");
            }

            if (!string.IsNullOrEmpty(returnUrl))
            {
                writer.WriteString("returnUrl", returnUrl);
            }

            writer.WriteEndObject();
        }

        await context.Response.Body.WriteAsync(buffer.ToArray(), context.RequestAborted).ConfigureAwait(false);
    }

    /// <summary>
    /// 要求容器裡有某個服務,否則在掛端點當下擲出。
    /// Requires a service in the container, throwing while mapping if it is missing.
    /// </summary>
    /// <param name="endpoints">端點路由建構器。The endpoint route builder.</param>
    /// <param name="serviceType">服務型別。The service type.</param>
    /// <param name="description">缺少時顯示的說明。The description shown when it is missing.</param>
    private static void RequireService(IEndpointRouteBuilder endpoints, Type serviceType, string description)
    {
        var isService = endpoints.ServiceProvider.GetService<IServiceProviderIsService>();

        // 容器不提供查詢能力時(非預設容器)放行,留給執行期的 GetRequiredService 去說明。
        // A container that cannot answer the question (a non-default one) is let through; the runtime
        // GetRequiredService will explain.
        if (isService is not null && !isService.IsService(serviceType))
        {
            throw new InvalidOperationException(
                $"LIFF 登入端點需要容器裡有 {description}。The LIFF sign-in endpoint needs {serviceType.Name} to be registered.");
        }
    }

    /// <summary>
    /// 取得這個端點用的記錄器。
    /// Gets the logger for this endpoint.
    /// </summary>
    /// <param name="context">請求內容。The HTTP context.</param>
    /// <returns>記錄器。The logger.</returns>
    private static ILogger CreateLogger(HttpContext context) =>
        context.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger("Ozakboy.Line.AspNetCore.Liff");

    /// <summary>
    /// 掛端點時快照的設定。
    /// The settings snapshotted while mapping.
    /// </summary>
    /// <param name="SignInScheme">簽入方案。The sign-in scheme.</param>
    /// <param name="AllowedOrigins">正規化後的允許清單。The normalised allow-list.</param>
    /// <param name="QueryFriendship">是否查詢好友狀態。Whether to query the friendship status.</param>
    /// <param name="MaxRequestBodyBytes">內容位元組上限。The body limit in bytes.</param>
    /// <param name="OnTokenValidated">宿主委派。The host delegate.</param>
    private sealed record Settings(
        string SignInScheme,
        HashSet<string> AllowedOrigins,
        bool QueryFriendship,
        long MaxRequestBodyBytes,
        Func<LineLiffLoginContext, Task<LineLiffLoginResult>> OnTokenValidated);

    /// <summary>
    /// 解析後的登入請求。
    /// A parsed sign-in request.
    /// </summary>
    /// <param name="IdToken">id token。The id token.</param>
    /// <param name="AccessToken">access token;沒有為 <see langword="null"/>。The access token, or <see langword="null"/>.</param>
    private sealed record LoginRequest(string IdToken, string? AccessToken);

    /// <summary>
    /// 記錄訊息的定義。這裡的訊息一律不含權杖、使用者識別碼與任何來自請求的文字。
    /// The log message definitions. None of these messages holds a token, a user identifier or any text from the
    /// request.
    /// </summary>
    private static partial class Log
    {
        /// <summary>origin 被拒絕。An origin was refused.</summary>
        /// <param name="logger">記錄器。The logger.</param>
        [LoggerMessage(
            EventId = 2400,
            Level = LogLevel.Warning,
            Message = "LIFF 登入請求的來源不在允許清單內,回 403。A LIFF sign-in request came from an origin outside the allow-list and was answered with 403.")]
        internal static partial void OriginRejected(ILogger logger);

        /// <summary>請求內容不合格。The request was malformed.</summary>
        /// <param name="logger">記錄器。The logger.</param>
        [LoggerMessage(
            EventId = 2401,
            Level = LogLevel.Information,
            Message = "LIFF 登入請求的格式不合格,回 400。A LIFF sign-in request was malformed and was answered with 400.")]
        internal static partial void InvalidRequest(ILogger logger);

        /// <summary>LINE 認為權杖不合法。LINE judged a token invalid.</summary>
        /// <param name="logger">記錄器。The logger.</param>
        /// <param name="errorCode">失敗代碼。The failure code.</param>
        [LoggerMessage(
            EventId = 2402,
            Level = LogLevel.Information,
            Message = "LIFF 登入的權杖被 LINE 判定不合法({ErrorCode}),回 401。A LIFF sign-in token was judged invalid by LINE ({ErrorCode}) and was answered with 401.")]
        internal static partial void TokenRejected(ILogger logger, string errorCode);

        /// <summary>LINE 暫時無法驗證。LINE could not verify for now.</summary>
        /// <param name="logger">記錄器。The logger.</param>
        /// <param name="errorCode">失敗代碼。The failure code.</param>
        [LoggerMessage(
            EventId = 2403,
            Level = LogLevel.Warning,
            Message = "LIFF 登入無法向 LINE 驗證權杖({ErrorCode}),回 503。A LIFF sign-in could not verify its token with LINE ({ErrorCode}) and was answered with 503.")]
        internal static partial void LineUnavailable(ILogger logger, string errorCode);

        /// <summary>LINE Login 未設定。LINE Login is not configured.</summary>
        /// <param name="logger">記錄器。The logger.</param>
        [LoggerMessage(
            EventId = 2404,
            Level = LogLevel.Error,
            Message = "LIFF 登入失敗:LINE Login 的 ChannelId / ChannelSecret 未設定,回 503。A LIFF sign-in failed: the LINE Login ChannelId / ChannelSecret is not configured; answered with 503.")]
        internal static partial void LoginNotConfigured(ILogger logger);

        /// <summary>id token 的 aud 不是本 channel。The id token's aud is not this channel.</summary>
        /// <param name="logger">記錄器。The logger.</param>
        [LoggerMessage(
            EventId = 2405,
            Level = LogLevel.Warning,
            Message = "LIFF 登入的 id token 對象(aud)不是本 channel,回 401。A LIFF sign-in's id token audience (aud) is not this channel and was answered with 401.")]
        internal static partial void AudienceMismatch(ILogger logger);

        /// <summary>id token 已過期。The id token has expired.</summary>
        /// <param name="logger">記錄器。The logger.</param>
        [LoggerMessage(
            EventId = 2406,
            Level = LogLevel.Information,
            Message = "LIFF 登入的 id token 已過期,回 401。A LIFF sign-in's id token has expired and was answered with 401.")]
        internal static partial void IdTokenExpired(ILogger logger);

        /// <summary>access token 的 client_id 不是本 channel。The access token's client_id is not this channel.</summary>
        /// <param name="logger">記錄器。The logger.</param>
        [LoggerMessage(
            EventId = 2407,
            Level = LogLevel.Warning,
            Message = "LIFF 登入的 access token 不屬於本 channel(client_id 不符),回 401。A LIFF sign-in's access token does not belong to this channel (client_id mismatch) and was answered with 401.")]
        internal static partial void AccessTokenClientMismatch(ILogger logger);

        /// <summary>好友狀態查不到。The friendship status could not be read.</summary>
        /// <param name="logger">記錄器。The logger.</param>
        /// <param name="errorCode">失敗代碼。The failure code.</param>
        [LoggerMessage(
            EventId = 2408,
            Level = LogLevel.Information,
            Message = "LIFF 登入查不到好友狀態({ErrorCode}),登入照常進行。The friendship status could not be read ({ErrorCode}); the sign-in goes on.")]
        internal static partial void FriendshipUnavailable(ILogger logger, string errorCode);

        /// <summary>宿主拒絕登入。The host refused the sign-in.</summary>
        /// <param name="logger">記錄器。The logger.</param>
        [LoggerMessage(
            EventId = 2409,
            Level = LogLevel.Information,
            Message = "LIFF 登入被宿主拒絕(或沒有已驗證的 identity),回 401。A LIFF sign-in was refused by the host (or had no authenticated identity) and was answered with 401.")]
        internal static partial void LoginRejected(ILogger logger);

        /// <summary>id token 沒有 sub。The id token has no sub.</summary>
        /// <param name="logger">記錄器。The logger.</param>
        [LoggerMessage(
            EventId = 2410,
            Level = LogLevel.Warning,
            Message = "LIFF 登入的 id token 沒有 sub(使用者識別碼),回 401。A LIFF sign-in's id token has no sub (user identifier) and was answered with 401.")]
        internal static partial void SubjectMissing(ILogger logger);

        /// <summary>id token 的 iss 不是 LINE。The id token's iss is not LINE.</summary>
        /// <param name="logger">記錄器。The logger.</param>
        [LoggerMessage(
            EventId = 2411,
            Level = LogLevel.Warning,
            Message = "LIFF 登入的 id token 簽發者(iss)不是 LINE,回 401。A LIFF sign-in's id token issuer (iss) is not LINE and was answered with 401.")]
        internal static partial void IssuerMismatch(ILogger logger);

        /// <summary>access token 的主人與 id token 不是同一人。The access token's owner is not the id token's subject.</summary>
        /// <param name="logger">記錄器。The logger.</param>
        [LoggerMessage(
            EventId = 2412,
            Level = LogLevel.Warning,
            Message = "LIFF 登入的 access token 與 id token 不是同一位使用者,回 401。A LIFF sign-in's access token and id token belong to different users and was answered with 401.")]
        internal static partial void AccessTokenSubjectMismatch(ILogger logger);
    }
}
