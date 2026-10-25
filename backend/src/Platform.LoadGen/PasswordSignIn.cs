using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Platform.LoadGen;

/// <summary>Why a password sign-in gave no session: the server's status and words, or what failed on the way to them.</summary>
internal sealed class SignInFailedException(string reason, Exception? innerException = null) : Exception(reason, innerException);

/// <summary>
/// A password sign-in as the client makes one (client patch #1, AuthenHandler.doLogin; docs/HOP-DONG-DANG-NHAP.md §1.1-1.2):
/// <c>POST /id</c> with a JSON body <c>{command:"login", username, password, deviceId, platformId}</c>, answered HTTP 200
/// whatever happened — its body's <c>status</c> 0 with the session's socket credentials (<c>wsToken</c>, <c>signature</c>),
/// anything else with <c>data.message</c>. It opens a session, which ends the player's other live one (one live session per
/// player, §2). How an account made by the worker's <c>create-account</c> gets its sockets; the credentials are live, and
/// nothing here prints them.
/// </summary>
internal static class PasswordSignIn
{
    /// <summary>A desktop web page (GamePlatformManager.ts:61-63), as the lobby's LogIn says (pid 4).</summary>
    public const int PlatformId = 4;

    public const string DeviceId = "loadgen-probe";

    /// <summary>A client whose TLS is verified as <see cref="NetworkConnector"/> verifies the sockets'.</summary>
    public static HttpClient ClientFor(X509Certificate2? trustedRoot)
    {
        var handler = new SocketsHttpHandler();
        if (trustedRoot is not null)
        {
            handler.SslOptions.RemoteCertificateValidationCallback =
                (_, certificate, chain, errors) => NetworkConnector.ChainsTo(trustedRoot, certificate, chain, errors);
        }

        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    }

    public static async Task<ProbePlayer> SignInAsync(HttpClient http, Uri origin, string username, string password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(origin);
        LoginReply? reply;
        try
        {
            using var response = await http.PostAsJsonAsync(new Uri(origin, "/id"), new LoginRequest("login", username, password, DeviceId, PlatformId), cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new SignInFailedException($"HTTP {(int)response.StatusCode}");
            }

            reply = await response.Content.ReadFromJsonAsync<LoginReply>(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // Unreachable, refused at TLS, no answer in time, or an answer that is no reply of /id.
            throw new SignInFailedException(ex.GetType().Name, ex);
        }

        if (reply is not { Status: 0, Data: { Signature: { Length: > 0 } signature, WsToken: { Length: > 0 } wsToken } })
        {
            throw new SignInFailedException($"status {reply?.Status}: {reply?.Data?.Message}");
        }

        return new ProbePlayer(username, wsToken, signature);
    }

    /// <summary>The body of POST /id (Platform.Api IdRequest), spelled as the client spells it.</summary>
    private sealed record LoginRequest(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("username")] string Username,
        [property: JsonPropertyName("password")] string Password,
        [property: JsonPropertyName("deviceId")] string DeviceId,
        [property: JsonPropertyName("platformId")] int PlatformId);

    /// <summary>{status, data} (Platform.Api IdReply): a login's data, or an error's message.</summary>
    private sealed record LoginReply(
        [property: JsonPropertyName("status")] int Status,
        [property: JsonPropertyName("data")] LoginData? Data);

    private sealed record LoginData(
        [property: JsonPropertyName("signature")] string? Signature,
        [property: JsonPropertyName("wsToken")] string? WsToken,
        [property: JsonPropertyName("message")] string? Message);
}
