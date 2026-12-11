using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;

namespace Ozakboy.Line.AspNetCore.Liff;

/// <summary>
/// 宿主對一次 LIFF 登入的決定:簽入哪個使用者,或拒絕。
/// The host's decision about one LIFF sign-in: which user to sign in, or a refusal.
/// </summary>
public sealed class LineLiffLoginResult
{
    private LineLiffLoginResult(ClaimsPrincipal? principal, AuthenticationProperties? properties, string? returnUrl)
    {
        Principal = principal;
        Properties = properties;
        ReturnUrl = returnUrl;
    }

    /// <summary>
    /// 是否接受這次登入。
    /// Whether the sign-in is accepted.
    /// </summary>
    public bool Succeeded => Principal is not null;

    /// <summary>
    /// 要簽入的使用者;拒絕時為 <see langword="null"/>。
    /// The user to sign in, or <see langword="null"/> for a refusal.
    /// </summary>
    public ClaimsPrincipal? Principal { get; }

    /// <summary>
    /// 簽入時的屬性(例如是否持久 cookie);沒有時為 <see langword="null"/>。
    /// The sign-in properties, such as a persistent cookie, or <see langword="null"/>.
    /// </summary>
    public AuthenticationProperties? Properties { get; }

    /// <summary>
    /// 要回報給前端的返回位址;沒有時為 <see langword="null"/>,回應也不輸出這個欄位。
    /// The return URL reported back to the front end, or <see langword="null"/>, in which case the field is left out.
    /// </summary>
    public string? ReturnUrl { get; }

    /// <summary>
    /// 接受登入並簽入指定的使用者。
    /// Accepts the sign-in and signs the given user in.
    /// </summary>
    /// <param name="principal">要簽入的使用者;至少要有一個已驗證的 identity。The user to sign in; it needs at least one authenticated identity.</param>
    /// <param name="properties">簽入屬性。The sign-in properties.</param>
    /// <param name="returnUrl">
    /// 要回報給前端的返回位址;<b>只收本站相對路徑</b>:以 <c>/</c> 開頭、不以 <c>//</c> 或 <c>/\</c> 開頭、不含反斜線、
    /// 控制字元與空白。理由:前端通常會直接導向這個值,絕對網址會造成開放轉址,<c>javascript:</c> 則是 XSS。
    /// The return URL to report to the front end; <b>only a same-site relative path is accepted</b>: it starts with
    /// <c>/</c>, does not start with <c>//</c> or <c>/\</c>, and holds no backslash, control character or whitespace.
    /// The reason is that the front end usually navigates straight to this value, so an absolute URL is an open
    /// redirect and <c>javascript:</c> is XSS.
    /// </param>
    /// <returns>結果。The result.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="principal"/> 為 <see langword="null"/>。<paramref name="principal"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="returnUrl"/> 不是本站相對路徑(這是宿主程式的錯誤,不是請求的錯誤)。
    /// <paramref name="returnUrl"/> is not a same-site relative path (a bug in the host program, not a bad request).
    /// </exception>
    public static LineLiffLoginResult Success(
        ClaimsPrincipal principal,
        AuthenticationProperties? properties = null,
        string? returnUrl = null)
    {
        ArgumentNullException.ThrowIfNull(principal);

        if (returnUrl is not null && !IsLocalRelativePath(returnUrl))
        {
            throw new ArgumentException(
                "returnUrl 只能是本站相對路徑(以 / 開頭,不可是 // 或 /\\ 開頭,不可含反斜線、控制字元與空白)。returnUrl must be a same-site relative path (it starts with /, not // or /\\, and holds no backslash, control character or whitespace).",
                nameof(returnUrl));
        }

        return new LineLiffLoginResult(principal, properties, returnUrl);
    }

    /// <summary>
    /// 判斷是不是安全的本站相對路徑。
    /// Tells whether a value is a safe same-site relative path.
    /// </summary>
    /// <param name="value">要檢查的字串。The string to check.</param>
    /// <returns>安全為 <see langword="true"/>。<see langword="true"/> when safe.</returns>
    private static bool IsLocalRelativePath(string value)
    {
        if (value.Length == 0 || value[0] != '/')
        {
            return false;
        }

        // 「//host」是協定相對網址,「/\host」會被瀏覽器當成「//host」。
        // "//host" is a protocol-relative URL and "/\host" is treated by browsers as "//host".
        if (value.Length > 1 && (value[1] == '/' || value[1] == '\\'))
        {
            return false;
        }

        foreach (var character in value)
        {
            if (character == '\\' || char.IsControl(character) || char.IsWhiteSpace(character))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 拒絕這次登入;端點回 401。
    /// Refuses the sign-in; the endpoint answers 401.
    /// </summary>
    /// <returns>結果。The result.</returns>
    public static LineLiffLoginResult Fail() => new(null, null, null);
}
