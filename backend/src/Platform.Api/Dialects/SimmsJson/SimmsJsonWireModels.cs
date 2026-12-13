using System.Text.Json.Serialization;

namespace Platform.Api.Dialects.SimmsJson;

// The generation-B clients' REST, spelled as the client reads it (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7). Every wire name is an
// explicit [JsonPropertyName]: a naming policy would silently respell them. [H] = the patched Hitclub client's assets/scripts/.

/// <summary>
/// A login or sign-up body ([H] T619/PopupDangNhap.ts, PopupDangKy.ts): only what the server reads. <c>token</c> here is the CAPTCHA's
/// token (not the reply's), <c>captcha</c> what the player typed. Everything else the client sends — <c>fg</c>, <c>time</c>, <c>sign</c>,
/// <c>fullname</c>, <c>avatar</c>, <c>os</c>… — is not read.
/// </summary>
internal sealed record SimmsJsonForm(
    [property: JsonPropertyName("username")] string? Username,
    [property: JsonPropertyName("password")] string? Password,
    [property: JsonPropertyName("token")] string? Token,
    [property: JsonPropertyName("captcha")] string? Captcha,
    [property: JsonPropertyName("aff_id")] string? AffId);

/// <summary>A reply without data: every error of login and sign-up (PopupDangKy takes any <c>data</c> for a success), logout.</summary>
internal sealed record StatusReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message);

/// <summary>[H] PopupDangNhap: code 400 with <c>auth: 1</c> shows the captcha box.</summary>
internal sealed record CaptchaRequiredReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("auth")] int Auth);

/// <summary>Login, sign-up and a live session check: <c>data</c> is an array, the client reads <c>data[0]</c>.</summary>
internal sealed record SessionReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<SessionData> Data);

/// <param name="SessionId">The login's refresh token: <c>X-TOKEN</c> of every later REST call, <c>?token=</c> of the session check.</param>
/// <param name="Token">A socket signature: the <c>accessToken</c> of the card socket's login frame.</param>
/// <param name="Token2">The login's socket handle: the subprotocol <c>["jwt", token2]</c>.</param>
/// <param name="Username">The name that signs in.</param>
/// <param name="Fullname">The display name.</param>
internal sealed record SessionData(
    [property: JsonPropertyName("session_id")] string SessionId,
    [property: JsonPropertyName("token")] string Token,
    [property: JsonPropertyName("token2")] string Token2,
    [property: JsonPropertyName("username")] string Username,
    [property: JsonPropertyName("fullname")] string Fullname);

/// <summary>An ended or locked session: the empty <c>data</c> sends the client to its login screen, or signs the player out.</summary>
internal sealed record VerifyRefusedReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<SessionData> Data);

/// <summary>[H] T024/CaptchaManager.requestNewCaptcha reads <c>auth</c> (1: a captcha is needed) and <c>c</c>.</summary>
internal sealed record CaptchaReply(
    [property: JsonPropertyName("auth")] int Auth,
    [property: JsonPropertyName("c")] CaptchaImage C);

/// <param name="Color">Kept by the client, shown nowhere.</param>
/// <param name="Token">The captcha's token, sent back with the answer.</param>
/// <param name="B64">The PNG, base64.</param>
/// <param name="Message">Shown under the image (T024/Captcha.ts showMessage); empty.</param>
internal sealed record CaptchaImage(
    [property: JsonPropertyName("color")] int Color,
    [property: JsonPropertyName("token")] string Token,
    [property: JsonPropertyName("b64")] string B64,
    [property: JsonPropertyName("message")] string Message);

/// <summary>[H] T592/LoadingScene.loginWithToken: <c>data[0].extra_balance</c>.</summary>
internal sealed record SafeReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<SafeData> Data);

/// <param name="ExtraBalance">The coins in the player's safe (the ledger's).</param>
internal sealed record SafeData([property: JsonPropertyName("extra_balance")] long ExtraBalance);
