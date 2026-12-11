using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Ozakboy.Line.AspNetCore.Liff;
using Ozakboy.Line.AspNetCore.Tests.TestSupport;

namespace Ozakboy.Line.AspNetCore.Tests;

/// <summary>
/// LIFF 登入端點(<c>MapLineLiffLogin</c>)的測試。全部離線,LINE 一律由假的處理器代替。
/// Tests for the LIFF sign-in endpoint (<c>MapLineLiffLogin</c>). Entirely offline; LINE is always a fake handler.
/// </summary>
[TestClass]
public sealed class LineLiffLoginEndpointTests
{
    private const string IdTokenSentinel = "ID-TOKEN-SENTINEL-0001";
    private const string AccessTokenSentinel = "ACCESS-TOKEN-SENTINEL-0002";

    [TestMethod]
    public async Task SignIn_Success_SignsInAndReturnsTheDocumentedJson()
    {
        using var host = await LiffLoginTestHost.StartAsync();

        using var response = await host.PostAsync(Body(IdTokenSentinel, AccessTokenSentinel));

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        using var json = await ReadJsonAsync(response);
        Assert.AreEqual("U1234567890abcdef", json.RootElement.GetProperty("userId").GetString());
        Assert.AreEqual("阿明", json.RootElement.GetProperty("name").GetString());
        Assert.AreEqual(JsonValueKind.True, json.RootElement.GetProperty("isFriend").ValueKind);
        Assert.IsFalse(json.RootElement.TryGetProperty("returnUrl", out _), "沒有 returnUrl 就不輸出欄位。");

        Assert.IsTrue(response.Headers.TryGetValues("Set-Cookie", out var cookies));
        Assert.IsTrue(cookies.Any(cookie => cookie.Contains(LiffLoginTestHost.Scheme, StringComparison.Ordinal)), "宿主的 cookie 方案必須被呼叫。");

        Assert.AreEqual(1, host.Contexts.Count);
        var context = host.Contexts[0];
        Assert.AreEqual("U1234567890abcdef", context.UserId);
        Assert.AreEqual("阿明", context.Name);
        Assert.AreEqual("https://profile.line-scdn.net/abc", context.Picture);
        Assert.AreEqual("ming@example.com", context.Email);
        Assert.AreEqual(true, context.IsFriend);
        Assert.AreEqual("U1234567890abcdef", context.IdToken.Subject);

        // 宿主簽出去的使用者沒有好友宣告,端點必須補上,字串格式與 LineLoginAuthenticationHandler 一致。
        // The principal the host produced has no friendship claim; the endpoint must add one in the same string
        // form LineLoginAuthenticationHandler uses.
        var claim = host.Principals[0].FindFirst(LineClaimTypes.IsFriend);
        Assert.IsNotNull(claim);
        Assert.AreEqual("true", claim.Value);
        Assert.AreEqual(ClaimValueTypes.Boolean, claim.ValueType);
    }

    [TestMethod]
    public async Task SignIn_Success_SendsTheExpectedRequestsToLine()
    {
        using var host = await LiffLoginTestHost.StartAsync();

        using var response = await host.PostAsync(Body(IdTokenSentinel, AccessTokenSentinel));

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual(
            "POST /oauth2/v2.1/verify|GET /oauth2/v2.1/verify|GET /v2/profile|GET /friendship/v1/status",
            string.Join('|', host.Api.Requests));
    }

    [TestMethod]
    public async Task SignIn_ReturnUrlFromTheHost_IsReported()
    {
        using var host = await LiffLoginTestHost.StartAsync(
            onValidated: context => LineLiffLoginResult.Success(
                LiffLoginTestHost.DefaultResult(context).Principal!,
                new AuthenticationProperties { IsPersistent = true },
                "/orders?x=1"));

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        using var json = await ReadJsonAsync(response);
        Assert.AreEqual("/orders?x=1", json.RootElement.GetProperty("returnUrl").GetString());
    }

    [TestMethod]
    public async Task SignIn_WithoutAccessToken_IsFriendIsNull_AndOnlyTheIdTokenIsVerified()
    {
        using var host = await LiffLoginTestHost.StartAsync();

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        using var json = await ReadJsonAsync(response);
        Assert.AreEqual(JsonValueKind.Null, json.RootElement.GetProperty("isFriend").ValueKind);
        Assert.IsNull(host.Contexts[0].IsFriend);
        Assert.IsNull(host.Principals[0].FindFirst(LineClaimTypes.IsFriend), "不知道好友狀態就不發這個宣告。");
        Assert.AreEqual("POST /oauth2/v2.1/verify", string.Join('|', host.Api.Requests));
    }

    [TestMethod]
    public async Task SignIn_QueryFriendshipOff_DoesNotAskLine()
    {
        using var host = await LiffLoginTestHost.StartAsync(configure: options => options.QueryFriendship = false);

        using var response = await host.PostAsync(Body(IdTokenSentinel, AccessTokenSentinel));

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.IsNull(host.Contexts[0].IsFriend);
        Assert.IsFalse(host.Api.Requests.Any(request => request.Contains("friendship", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task SignIn_NotAFriend_IsReportedAsFalse()
    {
        var api = new FakeLineLoginApi
        {
            FriendshipResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.OK, """{"friendFlag":false}"""),
        };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, AccessTokenSentinel));

        using var json = await ReadJsonAsync(response);
        Assert.AreEqual(JsonValueKind.False, json.RootElement.GetProperty("isFriend").ValueKind);
        Assert.AreEqual("false", host.Principals[0].FindFirst(LineClaimTypes.IsFriend)?.Value);
    }

    [TestMethod]
    [DataRow(HttpStatusCode.Forbidden)]
    [DataRow(HttpStatusCode.BadRequest)]
    [DataRow(HttpStatusCode.InternalServerError)]
    public async Task SignIn_FriendshipQueryFails_StillSucceedsWithIsFriendNull(HttpStatusCode status)
    {
        var api = new FakeLineLoginApi
        {
            FriendshipResponder = _ => FakeLineLoginApi.Json(status, """{"message":"The access token does not have the required scope"}"""),
        };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, AccessTokenSentinel));

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        using var json = await ReadJsonAsync(response);
        Assert.AreEqual(JsonValueKind.Null, json.RootElement.GetProperty("isFriend").ValueKind);
        Assert.IsNull(host.Contexts[0].IsFriend);
    }

    [TestMethod]
    public async Task SignIn_HostAlreadyHasTheFriendClaim_IsNotOverwrittenOrDuplicated()
    {
        using var host = await LiffLoginTestHost.StartAsync(onValidated: context =>
        {
            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, context.UserId), new Claim(LineClaimTypes.IsFriend, "false")],
                "host");
            return LineLiffLoginResult.Success(new ClaimsPrincipal(identity));
        });

        using var response = await host.PostAsync(Body(IdTokenSentinel, AccessTokenSentinel));

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var claims = host.Principals[0].FindAll(LineClaimTypes.IsFriend).ToArray();
        Assert.AreEqual(1, claims.Length);
        Assert.AreEqual("false", claims[0].Value);
    }

    [TestMethod]
    public async Task Origin_NotInTheList_Is403_AndNothingIsCalled()
    {
        using var host = await LiffLoginTestHost.StartAsync(
            configure: options => options.AllowedOrigins.Add("https://liff.example.com"));

        using var response = await host.PostAsync(Body(IdTokenSentinel, null), origin: "https://evil.example.com");

        await AssertErrorAsync(response, HttpStatusCode.Forbidden, "origin_not_allowed");
        Assert.AreEqual(0, host.Api.Requests.Count);
        Assert.AreEqual(0, host.Contexts.Count);
    }

    [TestMethod]
    public async Task Origin_NoOriginHeader_FallsBackToTheRefererOrigin()
    {
        using var host = await LiffLoginTestHost.StartAsync(
            configure: options => options.AllowedOrigins.Add("https://liff.example.com"));

        using var allowed = await host.PostAsync(Body(IdTokenSentinel, null), origin: null, referer: "https://liff.example.com/path/page?x=1#top");
        using var refused = await host.PostAsync(Body(IdTokenSentinel, null), origin: null, referer: "https://evil.example.com/path");

        Assert.AreEqual(HttpStatusCode.OK, allowed.StatusCode);
        await AssertErrorAsync(refused, HttpStatusCode.Forbidden, "origin_not_allowed");
    }

    [TestMethod]
    public async Task Origin_NeitherOriginNorReferer_Is403()
    {
        using var host = await LiffLoginTestHost.StartAsync();

        using var response = await host.PostAsync(Body(IdTokenSentinel, null), origin: null, referer: null);

        await AssertErrorAsync(response, HttpStatusCode.Forbidden, "origin_not_allowed");
        Assert.AreEqual(0, host.Api.Requests.Count);
    }

    [TestMethod]
    public async Task Origin_HeaderWinsOverReferer()
    {
        using var host = await LiffLoginTestHost.StartAsync(
            configure: options => options.AllowedOrigins.Add("https://liff.example.com"));

        using var response = await host.PostAsync(
            Body(IdTokenSentinel, null),
            origin: "https://evil.example.com",
            referer: "https://liff.example.com/page");

        await AssertErrorAsync(response, HttpStatusCode.Forbidden, "origin_not_allowed");
    }

    [TestMethod]
    public async Task Origin_DefaultList_AllowsOnlyTheRequestsOwnOrigin()
    {
        using var host = await LiffLoginTestHost.StartAsync();

        using var self = await host.PostAsync(Body(IdTokenSentinel, null), origin: "http://localhost");
        using var selfUpperCase = await host.PostAsync(Body(IdTokenSentinel, null), origin: "HTTP://LOCALHOST:80");
        using var otherHost = await host.PostAsync(Body(IdTokenSentinel, null), origin: "http://example.com");
        using var otherScheme = await host.PostAsync(Body(IdTokenSentinel, null), origin: "https://localhost");
        using var otherPort = await host.PostAsync(Body(IdTokenSentinel, null), origin: "http://localhost:8080");

        Assert.AreEqual(HttpStatusCode.OK, self.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, selfUpperCase.StatusCode, "大小寫與預設埠要正規化。");
        Assert.AreEqual(HttpStatusCode.Forbidden, otherHost.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, otherScheme.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, otherPort.StatusCode);
    }

    [TestMethod]
    public async Task Origin_ConfiguredList_NormalisesBothSides_AndNoLongerAdmitsTheSiteItself()
    {
        using var host = await LiffLoginTestHost.StartAsync(configure: options =>
        {
            options.AllowedOrigins.Add("https://Liff.Example.com/");
            options.AllowedOrigins.Add("http://localhost:8080");
        });

        using var upper = await host.PostAsync(Body(IdTokenSentinel, null), origin: "HTTPS://LIFF.EXAMPLE.COM");
        using var defaultPort = await host.PostAsync(Body(IdTokenSentinel, null), origin: "https://liff.example.com:443");
        using var withPort = await host.PostAsync(Body(IdTokenSentinel, null), origin: "http://localhost:8080");
        using var self = await host.PostAsync(Body(IdTokenSentinel, null), origin: "http://localhost");
        using var wrongPort = await host.PostAsync(Body(IdTokenSentinel, null), origin: "https://liff.example.com:8443");

        Assert.AreEqual(HttpStatusCode.OK, upper.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, defaultPort.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, withPort.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, self.StatusCode, "清單有內容時只認清單。");
        Assert.AreEqual(HttpStatusCode.Forbidden, wrongPort.StatusCode);
    }

    [TestMethod]
    [DataRow("null")]
    [DataRow("")]
    [DataRow("not a url")]
    [DataRow("file:///etc/passwd")]
    [DataRow("javascript:alert(1)")]
    [DataRow("http://localhost@evil.example.com")]
    [DataRow("http://localhost.evil.example.com")]
    public async Task Origin_Garbage_Is403(string origin)
    {
        using var host = await LiffLoginTestHost.StartAsync();

        using var response = await host.PostAsync(Body(IdTokenSentinel, null), origin: origin);

        await AssertErrorAsync(response, HttpStatusCode.Forbidden, "origin_not_allowed");
    }

    [TestMethod]
    public async Task Request_WrongContentType_Is400()
    {
        using var host = await LiffLoginTestHost.StartAsync();

        using var response = await host.PostAsync(Body(IdTokenSentinel, null), contentType: "text/plain");

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "invalid_request");
        Assert.AreEqual(0, host.Api.Requests.Count);
    }

    [TestMethod]
    public async Task Request_JsonContentTypeWithCharset_IsAccepted()
    {
        using var host = await LiffLoginTestHost.StartAsync();

        using var response = await host.PostAsync(Body(IdTokenSentinel, null), contentType: "application/json; charset=utf-8");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [TestMethod]
    [DataRow("not json")]
    [DataRow("")]
    [DataRow("{")]
    [DataRow("[]")]
    [DataRow("\"idToken\"")]
    [DataRow("{}")]
    [DataRow("{\"accessToken\":\"a\"}")]
    [DataRow("{\"idToken\":\"\"}")]
    [DataRow("{\"idToken\":\"   \"}")]
    [DataRow("{\"idToken\":null}")]
    [DataRow("{\"idToken\":123}")]
    [DataRow("{\"idToken\":[\"a\"]}")]
    [DataRow("{\"idToken\":\"a\",\"accessToken\":123}")]
    [DataRow("{\"idToken\":\"a\",\"accessToken\":{}}")]
    public async Task Request_BadBody_Is400_AndLineIsNotCalled(string body)
    {
        using var host = await LiffLoginTestHost.StartAsync();

        using var response = await host.PostAsync(body);

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "invalid_request");
        Assert.AreEqual(0, host.Api.Requests.Count);
        Assert.AreEqual(0, host.Contexts.Count);
    }

    [TestMethod]
    public async Task Request_BodyOverTheLimit_Is400_WithDeclaredLength()
    {
        using var host = await LiffLoginTestHost.StartAsync(configure: options => options.MaxRequestBodyBytes = 1024);

        using var response = await host.PostAsync(Body(new string('x', 2000), null));

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "invalid_request");
        Assert.AreEqual(0, host.Api.Requests.Count);
    }

    [TestMethod]
    public async Task Request_BodyOverTheLimit_Is400_WithoutADeclaredLength()
    {
        using var host = await LiffLoginTestHost.StartAsync(configure: options => options.MaxRequestBodyBytes = 1024);
        using var content = new UnknownLengthContent(Body(new string('x', 2000), null));

        using var response = await host.PostAsync(string.Empty, content: content);

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "invalid_request");
        Assert.AreEqual(0, host.Api.Requests.Count);
    }

    [TestMethod]
    public async Task Request_DeclaredLengthOverTheLimit_Is400_BeforeTheBodyIsRead()
    {
        // 宣告長度超過上限、實際內容很小(且是合法登入請求):只有「讀 body 之前先看宣告長度」才會擋下。
        // The declared length is over the limit while the real body is small and a valid login: only checking the
        // declared length before reading the body refuses it.
        using var host = await LiffLoginTestHost.StartAsync(configure: options => options.MaxRequestBodyBytes = 1024);
        using var content = new DeclaredLengthContent(Body(IdTokenSentinel, null), 5000);

        using var response = await host.PostAsync(string.Empty, content: content);

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "invalid_request");
        Assert.AreEqual(0, host.Api.Requests.Count);
    }

    [TestMethod]
    public async Task Request_BodyExactlyAtTheLimit_IsAccepted_AndOneOverIsNot()
    {
        var body = Body(IdTokenSentinel, null);
        var size = Encoding.UTF8.GetByteCount(body);

        using var accepting = await LiffLoginTestHost.StartAsync(configure: options => options.MaxRequestBodyBytes = size);
        using var atLimit = await accepting.PostAsync(string.Empty, content: new UnknownLengthContent(body));
        Assert.AreEqual(HttpStatusCode.OK, atLimit.StatusCode);

        using var refusing = await LiffLoginTestHost.StartAsync(configure: options => options.MaxRequestBodyBytes = size - 1);
        using var overLimit = await refusing.PostAsync(string.Empty, content: new UnknownLengthContent(body));
        await AssertErrorAsync(overLimit, HttpStatusCode.BadRequest, "invalid_request");
    }

    [TestMethod]
    public async Task Method_Get_IsNotAccepted()
    {
        using var host = await LiffLoginTestHost.StartAsync();
        using var client = host.CreateClient();

        using var response = await client.GetAsync(new Uri("/liff/login", UriKind.Relative));

        Assert.AreEqual(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.AreEqual(0, host.Api.Requests.Count);
    }

    [TestMethod]
    public async Task IdToken_AudienceNotThisChannel_Is401()
    {
        var api = new FakeLineLoginApi
        {
            IdTokenResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.OK, FakeLineLoginApi.IdTokenClaims(audience: "other-channel-id")),
        };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        await AssertErrorAsync(response, HttpStatusCode.Unauthorized, "invalid_token");
        Assert.AreEqual(0, host.Contexts.Count);
    }

    [TestMethod]
    public async Task IdToken_Expired_Is401()
    {
        var api = new FakeLineLoginApi
        {
            IdTokenResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.OK, FakeLineLoginApi.IdTokenClaims(expiresAt: LiffLoginTestHost.Start.AddSeconds(-1))),
        };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        await AssertErrorAsync(response, HttpStatusCode.Unauthorized, "invalid_token");
        Assert.AreEqual(0, host.Contexts.Count);
    }

    [TestMethod]
    public async Task IdToken_ExpiringExactlyNow_Is401_AndOneSecondLeftIsAccepted()
    {
        var expiringNow = new FakeLineLoginApi
        {
            IdTokenResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.OK, FakeLineLoginApi.IdTokenClaims(expiresAt: LiffLoginTestHost.Start)),
        };
        using var now = await LiffLoginTestHost.StartAsync(expiringNow);
        using var refused = await now.PostAsync(Body(IdTokenSentinel, null));
        await AssertErrorAsync(refused, HttpStatusCode.Unauthorized, "invalid_token");

        var almost = new FakeLineLoginApi
        {
            IdTokenResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.OK, FakeLineLoginApi.IdTokenClaims(expiresAt: LiffLoginTestHost.Start.AddSeconds(1))),
        };
        using var later = await LiffLoginTestHost.StartAsync(almost);
        using var accepted = await later.PostAsync(Body(IdTokenSentinel, null));
        Assert.AreEqual(HttpStatusCode.OK, accepted.StatusCode);
    }

    [TestMethod]
    public async Task IdToken_ExpiryIsJudgedAgainstTheInjectedClock()
    {
        using var host = await LiffLoginTestHost.StartAsync();

        using var before = await host.PostAsync(Body(IdTokenSentinel, null));
        host.Clock.Advance(TimeSpan.FromHours(2));
        using var after = await host.PostAsync(Body(IdTokenSentinel, null));

        Assert.AreEqual(HttpStatusCode.OK, before.StatusCode);
        await AssertErrorAsync(after, HttpStatusCode.Unauthorized, "invalid_token");
    }

    [TestMethod]
    public async Task IdToken_LineAnswers400_Is401()
    {
        var api = new FakeLineLoginApi { IdTokenResponder = _ => FakeLineLoginApi.InvalidRequest("Invalid IdToken.") };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        await AssertErrorAsync(response, HttpStatusCode.Unauthorized, "invalid_token");
        Assert.AreEqual(0, host.Contexts.Count);
    }

    [TestMethod]
    [DataRow(HttpStatusCode.InternalServerError)]
    [DataRow(HttpStatusCode.BadGateway)]
    [DataRow(HttpStatusCode.ServiceUnavailable)]
    [DataRow(HttpStatusCode.TooManyRequests)]
    [DataRow(HttpStatusCode.RequestTimeout)]
    public async Task IdToken_LineAnswersServerErrorOrThrottle_Is503(HttpStatusCode status)
    {
        var api = new FakeLineLoginApi
        {
            IdTokenResponder = _ => FakeLineLoginApi.Json(status, """{"message":"upstream trouble"}"""),
        };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        await AssertErrorAsync(response, HttpStatusCode.ServiceUnavailable, "line_unavailable");
        Assert.AreEqual(0, host.Contexts.Count);
    }

    [TestMethod]
    public async Task IdToken_NetworkFailure_Is503()
    {
        var api = new FakeLineLoginApi
        {
            IdTokenResponder = _ => throw new HttpRequestException("connection refused"),
        };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        await AssertErrorAsync(response, HttpStatusCode.ServiceUnavailable, "line_unavailable");
    }

    [TestMethod]
    public async Task IdToken_HttpClientTimeout_Is503()
    {
        var api = new FakeLineLoginApi
        {
            IdTokenResponder = _ => throw new TaskCanceledException("The request timed out."),
        };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        await AssertErrorAsync(response, HttpStatusCode.ServiceUnavailable, "line_unavailable");
    }

    [TestMethod]
    public async Task IdToken_LineAnswersGarbage_Is503()
    {
        var api = new FakeLineLoginApi
        {
            IdTokenResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.OK, "<html>not json</html>"),
        };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        await AssertErrorAsync(response, HttpStatusCode.ServiceUnavailable, "line_unavailable");
    }

    [TestMethod]
    public async Task LoginNotConfigured_Is503_AndIsLoggedAtErrorLevel_WithoutCallingLine()
    {
        using var host = await LiffLoginTestHost.StartAsync(channelSecret: string.Empty);

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        await AssertErrorAsync(response, HttpStatusCode.ServiceUnavailable, "line_unavailable");
        Assert.AreEqual(0, host.Api.Requests.Count);
        Assert.IsTrue(host.Logs.Entries.Any(entry =>
            entry.Level == LogLevel.Error && entry.Category == "Ozakboy.Line.AspNetCore.Liff"));
    }

    [TestMethod]
    public async Task AccessToken_LineAnswers400_Is401()
    {
        var api = new FakeLineLoginApi { AccessTokenResponder = _ => FakeLineLoginApi.InvalidRequest("access_token expired") };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, AccessTokenSentinel));

        await AssertErrorAsync(response, HttpStatusCode.Unauthorized, "invalid_token");
        Assert.AreEqual(0, host.Contexts.Count);
    }

    [TestMethod]
    public async Task AccessToken_LineAnswers500_Is503()
    {
        var api = new FakeLineLoginApi
        {
            AccessTokenResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.InternalServerError, """{"message":"oops"}"""),
        };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, AccessTokenSentinel));

        await AssertErrorAsync(response, HttpStatusCode.ServiceUnavailable, "line_unavailable");
        Assert.AreEqual(0, host.Contexts.Count);
    }

    [TestMethod]
    public async Task AccessToken_ClientIdNotThisChannel_Is401()
    {
        var api = new FakeLineLoginApi
        {
            AccessTokenResponder = _ => FakeLineLoginApi.Json(
                HttpStatusCode.OK,
                """{"scope":"profile openid","client_id":"some-other-channel","expires_in":2591659}"""),
        };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, AccessTokenSentinel));

        await AssertErrorAsync(response, HttpStatusCode.Unauthorized, "invalid_token");
        Assert.AreEqual(0, host.Contexts.Count);
        Assert.IsFalse(host.Api.Requests.Any(request => request.Contains("friendship", StringComparison.Ordinal)), "client_id 不符就不該再拿這個權杖去問好友狀態。");
    }

    [TestMethod]
    public async Task AccessToken_ProfileBelongsToAnotherUser_Is401_AndFriendshipIsNeverAsked()
    {
        var api = new FakeLineLoginApi
        {
            ProfileResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.OK, FakeLineLoginApi.ProfileJson("Uffffffffffffffff")),
        };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, AccessTokenSentinel));

        await AssertErrorAsync(response, HttpStatusCode.Unauthorized, "invalid_token");
        Assert.AreEqual(0, host.Contexts.Count);
        Assert.IsFalse(host.Api.Requests.Any(request => request.Contains("friendship", StringComparison.Ordinal)), "身分不符就不該再問好友狀態。");
    }

    [TestMethod]
    public async Task AccessToken_ProfileLineAnswers4xx_Is401()
    {
        var api = new FakeLineLoginApi
        {
            ProfileResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.Unauthorized, """{"message":"Invalid access token"}"""),
        };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, AccessTokenSentinel));

        await AssertErrorAsync(response, HttpStatusCode.Unauthorized, "invalid_token");
        Assert.AreEqual(0, host.Contexts.Count);
    }

    [TestMethod]
    [DataRow(HttpStatusCode.InternalServerError)]
    [DataRow(HttpStatusCode.TooManyRequests)]
    public async Task AccessToken_ProfileLineAnswers5xxOrThrottle_Is503(HttpStatusCode status)
    {
        var api = new FakeLineLoginApi
        {
            ProfileResponder = _ => FakeLineLoginApi.Json(status, """{"message":"oops"}"""),
        };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, AccessTokenSentinel));

        await AssertErrorAsync(response, HttpStatusCode.ServiceUnavailable, "line_unavailable");
        Assert.AreEqual(0, host.Contexts.Count);
    }

    [TestMethod]
    public async Task AccessToken_QueryFriendshipOff_StillChecksTheProfileBinding()
    {
        var api = new FakeLineLoginApi
        {
            ProfileResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.OK, FakeLineLoginApi.ProfileJson("Uffffffffffffffff")),
        };
        using var host = await LiffLoginTestHost.StartAsync(api, options => options.QueryFriendship = false);

        using var response = await host.PostAsync(Body(IdTokenSentinel, AccessTokenSentinel));

        await AssertErrorAsync(response, HttpStatusCode.Unauthorized, "invalid_token");
    }

    [TestMethod]
    public async Task IdToken_BlankSubject_Is401()
    {
        var api = new FakeLineLoginApi
        {
            IdTokenResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.OK, FakeLineLoginApi.IdTokenClaims(subject: "  ")),
        };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        await AssertErrorAsync(response, HttpStatusCode.Unauthorized, "invalid_token");
        Assert.AreEqual(0, host.Contexts.Count);
    }

    [TestMethod]
    public async Task IdToken_MissingSubject_Is401()
    {
        var api = new FakeLineLoginApi
        {
            IdTokenResponder = _ => FakeLineLoginApi.Json(
                HttpStatusCode.OK,
                FakeLineLoginApi.IdTokenClaims().Replace("\"sub\":\"U1234567890abcdef\",", string.Empty, StringComparison.Ordinal)),
        };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        await AssertErrorAsync(response, HttpStatusCode.Unauthorized, "invalid_token");
        Assert.AreEqual(0, host.Contexts.Count);
    }

    [TestMethod]
    [DataRow("https://evil.example.com")]
    [DataRow("https://access.line.me/")]
    [DataRow("HTTPS://ACCESS.LINE.ME")]
    [DataRow("")]
    public async Task IdToken_IssuerNotLine_Is401(string issuer)
    {
        var api = new FakeLineLoginApi
        {
            IdTokenResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.OK, FakeLineLoginApi.IdTokenClaims(issuer: issuer)),
        };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        await AssertErrorAsync(response, HttpStatusCode.Unauthorized, "invalid_token");
        Assert.AreEqual(0, host.Contexts.Count);
    }

    [TestMethod]
    public async Task Origin_UnicodeDomainInTheList_MatchesThePunycodeOriginABrowserSends()
    {
        using var host = await LiffLoginTestHost.StartAsync(
            configure: options => options.AllowedOrigins.Add("https://測試.example.com"));

        using var punycode = await host.PostAsync(Body(IdTokenSentinel, null), origin: "https://xn--g6w251d.example.com");
        using var unicode = await host.PostAsync(Body(IdTokenSentinel, null), origin: "https://測試.example.com");
        using var other = await host.PostAsync(Body(IdTokenSentinel, null), origin: "https://xn--other.example.com");

        Assert.AreEqual(HttpStatusCode.OK, punycode.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, unicode.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, other.StatusCode);
    }

    [TestMethod]
    [DataRow("https://evil.example.com")]
    [DataRow("//evil.example.com")]
    [DataRow("/\\evil.example.com")]
    [DataRow("javascript:alert(1)")]
    [DataRow("/a\nb")]
    [DataRow("/a\rb")]
    [DataRow("/a\tb")]
    [DataRow("/a b")]
    [DataRow("/a\\b")]
    [DataRow("/a\u0000b")]
    [DataRow("relative")]
    [DataRow("")]
    public void ReturnUrl_NotALocalRelativePath_ThrowsArgumentException(string returnUrl)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "u")], "test"));

        var thrown = Assert.ThrowsExactly<ArgumentException>(() => LineLiffLoginResult.Success(principal, null, returnUrl));

        Assert.AreEqual("returnUrl", thrown.ParamName);
    }

    [TestMethod]
    [DataRow("/")]
    [DataRow("/a?b=1")]
    [DataRow("/orders/1?x=1&y=%20z#top")]
    [DataRow("/a//b")]
    public void ReturnUrl_LocalRelativePath_IsAccepted(string returnUrl)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "u")], "test"));

        var result = LineLiffLoginResult.Success(principal, null, returnUrl);

        Assert.AreEqual(returnUrl, result.ReturnUrl);
    }

    [TestMethod]
    public void ReturnUrl_Null_IsAccepted()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "u")], "test"));

        Assert.IsNull(LineLiffLoginResult.Success(principal).ReturnUrl);
    }

    [TestMethod]
    public async Task Host_Fail_Is401LoginRejected_AndNothingIsSignedIn()
    {
        using var host = await LiffLoginTestHost.StartAsync(onValidated: _ => LineLiffLoginResult.Fail());

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        await AssertErrorAsync(response, HttpStatusCode.Unauthorized, "login_rejected");
        Assert.IsFalse(response.Headers.Contains("Set-Cookie"));
    }

    [TestMethod]
    public async Task Host_PrincipalWithoutAnAuthenticatedIdentity_Is401LoginRejected()
    {
        using var host = await LiffLoginTestHost.StartAsync(
            onValidated: context => LineLiffLoginResult.Success(
                new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, context.UserId)]))));

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        await AssertErrorAsync(response, HttpStatusCode.Unauthorized, "login_rejected");
        Assert.IsFalse(response.Headers.Contains("Set-Cookie"));
    }

    [TestMethod]
    public async Task Host_ReturningNull_Is401LoginRejected()
    {
        using var host = await LiffLoginTestHost.StartAsync(onValidated: _ => null!);

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        await AssertErrorAsync(response, HttpStatusCode.Unauthorized, "login_rejected");
    }

    [TestMethod]
    public async Task Host_Exception_PropagatesInsteadOfBeingSwallowed()
    {
        using var host = await LiffLoginTestHost.StartAsync(
            onValidated: _ => throw new InvalidOperationException("host failure"));

        var thrown = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => host.PostAsync(Body(IdTokenSentinel, null)));

        Assert.AreEqual("host failure", thrown.Message);
    }

    [TestMethod]
    public async Task EveryResponse_IsNoStore()
    {
        using var host = await LiffLoginTestHost.StartAsync(
            configure: options => options.AllowedOrigins.Add("http://localhost"));

        using var success = await host.PostAsync(Body(IdTokenSentinel, null));
        using var forbidden = await host.PostAsync(Body(IdTokenSentinel, null), origin: "http://evil.example.com");
        using var badRequest = await host.PostAsync("nope");
        using var rejectingHost = await LiffLoginTestHost.StartAsync(onValidated: _ => LineLiffLoginResult.Fail());
        using var unauthorized = await rejectingHost.PostAsync(Body(IdTokenSentinel, null));

        foreach (var response in new[] { success, forbidden, badRequest, unauthorized })
        {
            Assert.IsTrue(response.Headers.CacheControl?.NoStore ?? false, $"{(int)response.StatusCode} 必須帶 Cache-Control: no-store。");
            Assert.IsTrue(response.Headers.Pragma.ToString().Contains("no-cache", StringComparison.OrdinalIgnoreCase), $"{(int)response.StatusCode} 必須帶 Pragma: no-cache。");
        }

        var unavailable = new FakeLineLoginApi { IdTokenResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.InternalServerError, "{}") };
        using var unavailableHost = await LiffLoginTestHost.StartAsync(unavailable);
        using var serviceUnavailable = await unavailableHost.PostAsync(Body(IdTokenSentinel, null));
        Assert.IsTrue(serviceUnavailable.Headers.CacheControl?.NoStore ?? false);
        Assert.IsTrue(serviceUnavailable.Headers.Pragma.ToString().Contains("no-cache", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public async Task ErrorBodies_HoldOnlyTheErrorCode()
    {
        var api = new FakeLineLoginApi { IdTokenResponder = _ => FakeLineLoginApi.InvalidRequest("Invalid IdToken. details-from-line") };
        using var host = await LiffLoginTestHost.StartAsync(api);

        using var response = await host.PostAsync(Body(IdTokenSentinel, null));

        var text = await response.Content.ReadAsStringAsync();
        Assert.AreEqual("""{"error":"invalid_token"}""", text);
    }

    [TestMethod]
    public async Task Tokens_NeverReachLogsOrResponses_OnAnyPath()
    {
        var scenarios = new List<(string Name, FakeLineLoginApi Api, Action<LineLiffLoginOptions>? Configure, Func<LineLiffLoginContext, LineLiffLoginResult>? OnValidated, string Secret, string Body, string? Origin)>
        {
            ("success", new FakeLineLoginApi(), null, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("id token rejected", new FakeLineLoginApi { IdTokenResponder = _ => FakeLineLoginApi.InvalidRequest("Invalid IdToken.") }, null, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("id token 5xx", new FakeLineLoginApi { IdTokenResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.InternalServerError, "{}") }, null, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("id token network", new FakeLineLoginApi { IdTokenResponder = _ => throw new HttpRequestException("connection refused") }, null, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("audience", new FakeLineLoginApi { IdTokenResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.OK, FakeLineLoginApi.IdTokenClaims(audience: "x")) }, null, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("expired", new FakeLineLoginApi { IdTokenResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.OK, FakeLineLoginApi.IdTokenClaims(expiresAt: LiffLoginTestHost.Start)) }, null, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("access token rejected", new FakeLineLoginApi { AccessTokenResponder = _ => FakeLineLoginApi.InvalidRequest("access_token expired") }, null, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("access token 5xx", new FakeLineLoginApi { AccessTokenResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.InternalServerError, "{}") }, null, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("access token client", new FakeLineLoginApi { AccessTokenResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.OK, """{"scope":"profile","client_id":"other","expires_in":10}""") }, null, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("profile other user", new FakeLineLoginApi { ProfileResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.OK, FakeLineLoginApi.ProfileJson("Uffffffffffffffff")) }, null, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("profile 5xx", new FakeLineLoginApi { ProfileResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.InternalServerError, "{}") }, null, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("profile 4xx", new FakeLineLoginApi { ProfileResponder = _ => FakeLineLoginApi.InvalidRequest("bad token") }, null, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("blank subject", new FakeLineLoginApi { IdTokenResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.OK, FakeLineLoginApi.IdTokenClaims(subject: string.Empty)) }, null, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("issuer", new FakeLineLoginApi { IdTokenResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.OK, FakeLineLoginApi.IdTokenClaims(issuer: "https://evil.example.com")) }, null, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("friendship failed", new FakeLineLoginApi { FriendshipResponder = _ => FakeLineLoginApi.Json(HttpStatusCode.Forbidden, "{}") }, null, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("host rejected", new FakeLineLoginApi(), null, _ => LineLiffLoginResult.Fail(), FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("not configured", new FakeLineLoginApi(), null, null, string.Empty, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
            ("origin", new FakeLineLoginApi(), null, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://evil.example.com"),
            ("bad request", new FakeLineLoginApi(), null, null, FakeLineLoginApi.ChannelSecret, "{\"idToken\":\"" + IdTokenSentinel + "\",\"accessToken\":123}", "http://localhost"),
            ("too large", new FakeLineLoginApi(), options => options.MaxRequestBodyBytes = 40, null, FakeLineLoginApi.ChannelSecret, Body(IdTokenSentinel, AccessTokenSentinel), "http://localhost"),
        };

        foreach (var scenario in scenarios)
        {
            using var host = await LiffLoginTestHost.StartAsync(scenario.Api, scenario.Configure, scenario.OnValidated, scenario.Secret);

            using var response = await host.PostAsync(scenario.Body, scenario.Origin);
            var responseText = await response.Content.ReadAsStringAsync();

            Assert.IsFalse(responseText.Contains(IdTokenSentinel, StringComparison.Ordinal), $"{scenario.Name}:回應內容含有 id token。");
            Assert.IsFalse(responseText.Contains(AccessTokenSentinel, StringComparison.Ordinal), $"{scenario.Name}:回應內容含有 access token。");

            foreach (var header in response.Headers)
            {
                var value = string.Join(",", header.Value);
                Assert.IsFalse(value.Contains(IdTokenSentinel, StringComparison.Ordinal) || value.Contains(AccessTokenSentinel, StringComparison.Ordinal), $"{scenario.Name}:回應標頭含有權杖。");
            }

            foreach (var entry in host.Logs.Entries)
            {
                Assert.IsFalse(entry.Text.Contains(IdTokenSentinel, StringComparison.Ordinal), $"{scenario.Name}:日誌({entry.Category})含有 id token:{entry.Text}");
                Assert.IsFalse(entry.Text.Contains(AccessTokenSentinel, StringComparison.Ordinal), $"{scenario.Name}:日誌({entry.Category})含有 access token:{entry.Text}");
            }

            // 成功時宿主脈絡也不得帶原始權杖(型別上就沒有欄位,這裡確認序列化後也找不到)。
            // On success the host context must not carry a raw token either: there is no field for it, and nothing
            // found after stringifying the payload.
            foreach (var context in host.Contexts)
            {
                var dump = JsonSerializer.Serialize(context.IdToken);
                Assert.IsFalse(dump.Contains(IdTokenSentinel, StringComparison.Ordinal));
            }
        }

        // 這個測試要有意義,至少成功與失敗路徑上都得真的有日誌可看。
        // For this test to mean anything, log entries must actually exist on the paths exercised.
        using var probe = await LiffLoginTestHost.StartAsync(new FakeLineLoginApi { IdTokenResponder = _ => FakeLineLoginApi.InvalidRequest("Invalid IdToken.") });
        using var probeResponse = await probe.PostAsync(Body(IdTokenSentinel, AccessTokenSentinel));
        Assert.IsTrue(probe.Logs.Entries.Any(entry => entry.Category == "Ozakboy.Line.AspNetCore.Liff"), "端點自己的失敗日誌必須存在。");
    }

    [TestMethod]
    public async Task Map_WithoutALoginClient_ThrowsWhileMapping()
    {
        var builder = WebApplication.CreateBuilder();
        await using var app = builder.Build();

        var thrown = Assert.ThrowsExactly<InvalidOperationException>(() => app.MapLineLiffLogin("/liff/login", ValidOptions));

        StringAssert.Contains(thrown.Message, "ILineLoginClient");
    }

    [TestMethod]
    public async Task Map_BadSettings_ThrowWhileMapping()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddLineLogin(options =>
        {
            options.ChannelId = FakeLineLoginApi.ChannelId;
            options.ChannelSecret = FakeLineLoginApi.ChannelSecret;
        });
        await using var app = builder.Build();

        Assert.ThrowsExactly<InvalidOperationException>(() => app.MapLineLiffLogin("/a", options =>
        {
            ValidOptions(options);
            options.SignInScheme = " ";
        }));
        Assert.ThrowsExactly<InvalidOperationException>(() => app.MapLineLiffLogin("/b", options =>
        {
            ValidOptions(options);
            options.OnTokenValidated = null;
        }));
        Assert.ThrowsExactly<InvalidOperationException>(() => app.MapLineLiffLogin("/c", options =>
        {
            ValidOptions(options);
            options.MaxRequestBodyBytes = 0;
        }));
        Assert.ThrowsExactly<InvalidOperationException>(() => app.MapLineLiffLogin("/d", options =>
        {
            ValidOptions(options);
            options.AllowedOrigins.Add("liff.example.com");
        }));
        Assert.ThrowsExactly<InvalidOperationException>(() => app.MapLineLiffLogin("/e", options =>
        {
            ValidOptions(options);
            options.AllowedOrigins.Add("https://liff.example.com/app");
        }));

        // 設定正確時掛得上,而且回傳值讓宿主可以再加慣例(例如 RequireRateLimiting)。
        // With valid settings it maps, and the returned builder lets the host add conventions such as
        // RequireRateLimiting.
        var builderResult = app.MapLineLiffLogin("/ok", ValidOptions);
        Assert.IsNotNull(builderResult);
    }

    /// <summary>
    /// 合法的最小設定。
    /// The smallest valid settings.
    /// </summary>
    /// <param name="options">設定。The options.</param>
    private static void ValidOptions(LineLiffLoginOptions options)
    {
        options.SignInScheme = "cookie";
        options.OnTokenValidated = _ => Task.FromResult(LineLiffLoginResult.Fail());
    }

    /// <summary>
    /// 組出登入請求內容。
    /// Builds a sign-in request body.
    /// </summary>
    /// <param name="idToken">id token。The id token.</param>
    /// <param name="accessToken">access token;<see langword="null"/> 時不帶。The access token, omitted when <see langword="null"/>.</param>
    /// <returns>JSON 文字。The JSON text.</returns>
    private static string Body(string idToken, string? accessToken) =>
        accessToken is null
            ? JsonSerializer.Serialize(new { idToken })
            : JsonSerializer.Serialize(new { idToken, accessToken });

    /// <summary>
    /// 讀取回應內容為 JSON。
    /// Reads the response body as JSON.
    /// </summary>
    /// <param name="response">回應。The response.</param>
    /// <returns>JSON 文件。The JSON document.</returns>
    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    /// <summary>
    /// 斷言回應是指定狀態碼,且內容恰好只有指定的錯誤代碼。
    /// Asserts the response has the given status code and a body that is exactly the given error code.
    /// </summary>
    /// <param name="response">回應。The response.</param>
    /// <param name="status">狀態碼。The status code.</param>
    /// <param name="error">錯誤代碼。The error code.</param>
    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string error)
    {
        Assert.AreEqual(status, response.StatusCode);
        Assert.AreEqual("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.AreEqual($"{{\"error\":\"{error}\"}}", await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// 宣告長度與實際內容不同的內容。
    /// Content whose declared length differs from the real body.
    /// </summary>
    private sealed class DeclaredLengthContent : HttpContent
    {
        private readonly byte[] _bytes;
        private readonly long _declared;

        internal DeclaredLengthContent(string text, long declared)
        {
            _bytes = Encoding.UTF8.GetBytes(text);
            _declared = declared;
            Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        }

        /// <inheritdoc />
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(_bytes).AsTask();

        /// <inheritdoc />
        protected override bool TryComputeLength(out long length)
        {
            length = _declared;
            return true;
        }
    }

    /// <summary>
    /// 沒有 Content-Length 的內容,模擬分塊傳輸。
    /// Content without a Content-Length, simulating chunked transfer.
    /// </summary>
    private sealed class UnknownLengthContent : HttpContent
    {
        private readonly byte[] _bytes;

        internal UnknownLengthContent(string text)
        {
            _bytes = Encoding.UTF8.GetBytes(text);
            Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        }

        /// <inheritdoc />
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(_bytes).AsTask();

        /// <inheritdoc />
        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
