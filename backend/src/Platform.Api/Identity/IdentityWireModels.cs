using System.Text.Json.Serialization;

namespace Platform.Api.Identity;

// Wire shapes of services.id ("/id"). Every field name is declared explicitly and cites the client line that reads or
// sends it. Client sources live under Client/assets/; abbreviations:
//   AH  = base/_restored_scripts/r000/AuthenHandler.ts (rewritten by client patch #1, docs/VA-CLIENT.md)
//   GHN = base/_restored_scripts/r001/GameHTTPNetwork.ts
//   LP  = lobby/_restored_scripts/r005/LoginPopup.ts
//   LVC = lobby/_restored_scripts/r002/LobbyViewController.ts
//   RP  = lobby/_restored_scripts/r005/RegisterPopup.ts
// One layer, {status, data}, for every command: the login reply is read as such by LP:433-451 and RP:637-653 (once
// patch #1 hands it over unwrapped) and by LVC:1366-1372. Contract: docs/HOP-DONG-DANG-NHAP.md.

/// <summary>Every reply of /id.</summary>
/// <param name="Status">
/// 0 success · 404 a modal (LP:490-503, splits the text on " - " and ". ") · 401 the login has ended (a toast; client
/// patch #1 then forgets its tokens) · anything else a toast of data.message (LP:512-530, RP:685-693). NEVER 500 here:
/// GHN:116-120 answers a body status 500 by refreshing the access token through /id itself — a 500 from /id would loop.
/// </param>
public sealed record IdReply<T>(
    [property: JsonPropertyName("status")] int Status,
    [property: JsonPropertyName("data")] T Data);

/// <summary><c>data</c> of an error, and of getTime (LP:339 reads data.message as the time).</summary>
public sealed record MessageData([property: JsonPropertyName("message")] string Message);

/// <summary><c>data</c> of a successful login, sign-up or loginToken (LP:436-451, RP:640-653, LVC:1369-1379).</summary>
public sealed record LoginData(
    // Sent back in every WebSocket LogIn frame (GameNetworkHandler.ts:96-102).
    [property: JsonPropertyName("signature")] string Signature,
    // Raw Authorization header of later REST calls (GHN:145) and localStorage.user_token (LP:472).
    [property: JsonPropertyName("accessToken")] string AccessToken,
    // localStorage.refresh_token (LP:473); loginToken and refreshToken send it back.
    [property: JsonPropertyName("refreshToken")] string RefreshToken,
    // ?token= of every WebSocket URL (LP:458-471). Not a JWT: StringUtils.decodeJWT then returns null and the email
    // fields keep their "" defaults (GameConfigManager.ts:130-132) instead of undefined.
    [property: JsonPropertyName("wsToken")] string WsToken,
    // JSON.stringify'd into loginInfo and sent in LogIn frames (LP:443-446); info.username is read at LP:447.
    [property: JsonPropertyName("info")] LoginInfo Info);

public sealed record LoginInfo(
    [property: JsonPropertyName("username")] string Username,
    [property: JsonPropertyName("displayName")] string DisplayName);

/// <summary><c>data</c> of refreshToken: only accessToken is read (GHN:358-361).</summary>
public sealed record AccessTokenData([property: JsonPropertyName("accessToken")] string AccessToken);

/// <summary><c>data</c> with nothing to say (checkUserByUsernameOnWeb success, logout).</summary>
public sealed record EmptyData;

/// <summary>
/// getAvatars (ChangeAvatarPopup.ts:66-99 reads <c>status</c> and <c>items</c> at the TOP level, not under <c>data</c>): the 20 avatars,
/// id and url.
/// </summary>
public sealed record AvatarsReply(
    [property: JsonPropertyName("status")] int Status,
    [property: JsonPropertyName("items")] IReadOnlyList<AvatarItem> Items);

public sealed record AvatarItem(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("url")] string Url);

/// <summary>updateAvatar: the client reads only <c>status == 0</c> (ChangeAvatarPopup.ts:85).</summary>
public sealed record StatusReply([property: JsonPropertyName("status")] int Status);

/// <summary>
/// Body of POST /id. One shape for every command; each command reads its own fields. Fields the client also sends
/// and the server ignores: hash and timestamp (an MD5 over a key that ships in the client protects nothing), brand,
/// bundle, os, advid, sessionId, utm*.
/// </summary>
public sealed class IdRequest
{
    [JsonPropertyName("command")]
    public string? Command { get; init; }

    [JsonPropertyName("username")]
    public string? Username { get; init; }

    [JsonPropertyName("password")]
    public string? Password { get; init; }

    [JsonPropertyName("displayName")]
    public string? DisplayName { get; init; }

    [JsonPropertyName("refreshToken")]
    public string? RefreshToken { get; init; }

    [JsonPropertyName("deviceId")]
    public string? DeviceId { get; init; }

    // GamePlatformManager.ts:61-63: a number (5 web mobile, 4 web desktop).
    [JsonPropertyName("platformId")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public short? PlatformId { get; init; }

    // RP:522: the page URL's affId (or aff_id) — a player's invite code.
    [JsonPropertyName("affId")]
    public string? AffId { get; init; }

    // ActiveEmailPopup.ts:47-49: registerEmail's address, as typed.
    [JsonPropertyName("email")]
    public string? Email { get; init; }
}
