namespace Ozakboy.Line.AspNetCore.Liff;

/// <summary>
/// <see cref="LineLiffEndpointRouteBuilderExtensions.MapLineLiffLogin"/> 的設定。
/// Settings for <see cref="LineLiffEndpointRouteBuilderExtensions.MapLineLiffLogin"/>.
/// </summary>
public sealed class LineLiffLoginOptions
{
    /// <summary>
    /// 簽入時使用的認證方案名稱(例如 cookie 方案);<b>必填</b>。
    /// The authentication scheme the sign-in uses, such as a cookie scheme; <b>required</b>.
    /// </summary>
    public string SignInScheme { get; set; } = string.Empty;

    /// <summary>
    /// 允許呼叫這個端點的 origin(<c>scheme://host[:port]</c>,不含路徑與結尾斜線)。
    /// The origins allowed to call the endpoint (<c>scheme://host[:port]</c>, with no path and no trailing slash).
    /// </summary>
    /// <remarks>
    /// <para>
    /// 空清單(預設)表示<b>只允許請求本身的 origin</b>,也就是 <c>Request.Scheme://Request.Host</c>;
    /// 清單有內容時<b>只</b>允許清單上的,不會再自動放行自己。比對前雙方都會正規化成小寫、省略預設埠。
    /// 瀏覽器的 <c>Origin</c> 標頭優先,沒有時改看 <c>Referer</c> 的 origin,兩者都沒有就拒絕。
    /// An empty list (the default) allows <b>only the request's own origin</b>, <c>Request.Scheme://Request.Host</c>;
    /// a non-empty list allows <b>only</b> what it names and no longer admits the site itself. Both sides are
    /// normalised to lower case with the default port left out before comparing. The browser's <c>Origin</c> header
    /// wins, the origin of <c>Referer</c> is the fallback, and a request with neither is refused.
    /// </para>
    /// <para>
    /// 網域以 <see cref="System.Uri.IdnHost"/> 正規化,Unicode 網域(例如 <c>https://測試.example</c>)可以和瀏覽器送的 punycode Origin 比對成功。
    /// 這道檢查是 <b>CSRF 防護,不是存取控制</b>:非瀏覽器的用戶端可以任意偽造標頭,宿主應另外加 <c>RequireRateLimiting</c>。
    /// Hosts are normalised through <see cref="System.Uri.IdnHost"/>, so a Unicode domain (such as
    /// <c>https://測試.example</c>) matches the punycode Origin a browser sends. This check is <b>CSRF protection, not
    /// access control</b>: a non-browser client can forge the headers, so the host should also add
    /// <c>RequireRateLimiting</c>.
    /// </para>
    /// <para>
    /// <b>網站在反向代理後面時</b>,<c>Request.Scheme</c> 與 <c>Request.Host</c> 可能是內網的值:
    /// 要嘛設好 <c>ForwardedHeaders</c> 讓它們還原成對外的值,要嘛在這裡明確填入對外的 origin。
    /// <b>Behind a reverse proxy</b>, <c>Request.Scheme</c> and <c>Request.Host</c> may hold internal values: either
    /// configure <c>ForwardedHeaders</c> so they are restored to the public ones, or list the public origin here
    /// explicitly.
    /// </para>
    /// </remarks>
    public IList<string> AllowedOrigins { get; } = [];

    /// <summary>
    /// 有帶 access token 時,是否查詢好友狀態並放進 <see cref="LineLiffLoginContext.IsFriend"/>;預設 <see langword="true"/>。
    /// Whether, when an access token is supplied, the friendship status is queried and placed in
    /// <see cref="LineLiffLoginContext.IsFriend"/>; <see langword="true"/> by default.
    /// </summary>
    /// <remarks>
    /// 查詢失敗<b>不會擋下登入</b>,<see cref="LineLiffLoginContext.IsFriend"/> 只是 <see langword="null"/>。
    /// 有帶 access token 時,端點會先以 LINE 的個人檔案確認它與 ID token 是同一位使用者(不同人回 401),
    /// 所以 <see cref="LineLiffLoginContext.IsFriend"/> 已與 ID token 的身分綁定,不會是別人的好友狀態。
    /// A failed query <b>does not block the sign-in</b>; <see cref="LineLiffLoginContext.IsFriend"/> is merely
    /// <see langword="null"/>. When an access token is supplied, the endpoint first confirms through LINE's profile
    /// that it belongs to the same user as the ID token (a different user is a 401), so
    /// <see cref="LineLiffLoginContext.IsFriend"/> is bound to the ID token's identity and is never someone else's
    /// friendship status.
    /// </remarks>
    public bool QueryFriendship { get; set; } = true;

    /// <summary>
    /// 請求內容的位元組上限;預設 16 KB。超過就回 400,不再往下讀。
    /// The request body limit in bytes; 16 KB by default. Beyond it the answer is 400 and reading stops.
    /// </summary>
    public long MaxRequestBodyBytes { get; set; } = 16 * 1024;

    /// <summary>
    /// 權杖驗證通過後呼叫的委派:由宿主對應(或建立)自己的使用者,並決定簽入的 <see cref="System.Security.Claims.ClaimsPrincipal"/>;<b>必填</b>。
    /// The delegate called once the tokens verify: the host maps (or creates) its own user and decides the
    /// <see cref="System.Security.Claims.ClaimsPrincipal"/> to sign in; <b>required</b>.
    /// </summary>
    /// <remarks>
    /// 委派擲出的例外<b>不會被吞掉</b>,照常往外傳(宿主的例外處理中介層會接手)。
    /// An exception thrown by the delegate is <b>not swallowed</b>; it propagates as usual to the host's exception
    /// handling.
    /// 注意:成功簽入會<b>覆蓋目前已登入同方案的身分</b>;<b>帳號連結</b>(把 LINE 綁到既有帳號)不要在這裡做,
    /// 因為這個端點不要求既有登入,應走另一個要求既有登入的端點。id token 是 bearer 憑證,不可外流。
    /// Note: a successful sign-in <b>overwrites any identity already signed in to the same scheme</b>; <b>account
    /// linking</b> (attaching LINE to an existing account) does not belong here, because this endpoint does not
    /// require an existing sign-in; use a separate endpoint that does. The id token is a bearer credential and must
    /// not leak.
    /// </remarks>
    public Func<LineLiffLoginContext, Task<LineLiffLoginResult>>? OnTokenValidated { get; set; }
}
