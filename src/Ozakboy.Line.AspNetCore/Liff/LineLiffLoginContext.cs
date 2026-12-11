using Microsoft.AspNetCore.Http;
using Ozakboy.Line.Login;

namespace Ozakboy.Line.AspNetCore.Liff;

/// <summary>
/// 權杖驗證通過後交給宿主的脈絡。
/// The context handed to the host once the tokens verify.
/// </summary>
/// <remarks>
/// 刻意<b>不含原始的 id token 與 access token</b>:宿主不需要它們,少一個放它們的地方就少一個洩漏的地方。
/// The raw id token and access token are deliberately <b>not included</b>: the host does not need them, and one
/// fewer place holding them is one fewer place to leak from.
/// </remarks>
public sealed class LineLiffLoginContext
{
    /// <summary>
    /// 目前的請求。
    /// The current request.
    /// </summary>
    public required HttpContext HttpContext { get; init; }

    /// <summary>
    /// LINE 使用者識別碼(id token 的 <c>sub</c>)。
    /// The LINE user identifier (the id token's <c>sub</c>).
    /// </summary>
    public required string UserId { get; init; }

    /// <summary>
    /// 顯示名稱;id token 沒有時為 <see langword="null"/>。
    /// The display name, or <see langword="null"/> when the id token has none.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// 大頭貼位址;id token 沒有時為 <see langword="null"/>。
    /// The picture URL, or <see langword="null"/> when the id token has none.
    /// </summary>
    public string? Picture { get; init; }

    /// <summary>
    /// 電子郵件;id token 沒有時為 <see langword="null"/>。
    /// The email address, or <see langword="null"/> when the id token has none.
    /// </summary>
    public string? Email { get; init; }

    /// <summary>
    /// 是否已加官方帳號好友;沒帶 access token、關閉查詢或查詢失敗時為 <see langword="null"/>。
    /// Whether the user has added the official account as a friend; <see langword="null"/> without an access token,
    /// with the query turned off, or when the query failed.
    /// 這個值已與 ID token 的身分綁定:端點確認過 access token 與 ID token 是同一位使用者才會查詢。
    /// The value is bound to the ID token's identity: the endpoint only queries it after confirming that the access
    /// token and the ID token belong to the same user.
    /// </summary>
    public bool? IsFriend { get; init; }

    /// <summary>
    /// 驗證過的 id token 內容。
    /// The verified id token payload.
    /// </summary>
    public required LineIdTokenPayload IdToken { get; init; }

    /// <summary>
    /// 請求被中斷時發出訊號的權杖。
    /// The token signalled when the request is aborted.
    /// </summary>
    public CancellationToken RequestAborted { get; init; }
}
