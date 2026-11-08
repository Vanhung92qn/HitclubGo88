using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Platform.Infrastructure.Games.Live.Hit;

/// <summary>
/// HITCLUB's live-video auth (verified from the client's own player page taixiulivepre.html / xocdialive.html, 2026-11-08):
/// <c>POST authenstreamapi.hytsocesk.com/api/v4/auth/verify {site, token, gameCode}</c> → <c>{streamId, token, expireIn}</c>,
/// where <c>token</c> is the short-lived Nanocosmos JWT and <c>streamId</c> the stream name. Same Nanocosmos (bintu) backend
/// as Sunwin/789, so the monitor plays it through its own <c>/live-player</c> page. <c>gameCode</c> is "tx" for Tài Xỉu Live
/// and "xd" for Xóc Đĩa Live. The JWT is not origin-bound (a VPS-minted token plays in the browser), exactly like Sunwin's.
/// </summary>
public sealed class HitAuthClient(IHttpClientFactory clients, string siteKey, string clientName = HitAuthClient.ClientName)
{
    public const string ClientName = "live-hit";

    /// <summary>The web origin HITCLUB's auth-verify checks (the player page's own host); the browser sends it, so the
    /// server-side call must too, or the verify answers 401 (confirmed live 2026-11-08 — the token is valid, only the
    /// Origin was missing). HITCLUB does not rotate this web host like Sunwin, so it is fixed.</summary>
    public const string WebOrigin = "https://v.hitclub.dealer";

    private const string VerifyPath = "/api/v4/auth/verify";

    /// <summary>The full auth-verify URL, as the HITCLUB player page's <c>authLive</c> query parameter wants it (the page
    /// mints browser-side against this). Used to build the popup player URL — HITCLUB's video is domain+IP-bound, so it can
    /// only be minted in the viewer's own browser on HITCLUB's own page, never server-side into our /live-player.</summary>
    public const string VerifyUrl = "https://authenstreamapi.hytsocesk.com/api/v4/auth/verify";

    /// <summary>Mints the Nanocosmos video ticket for a game, using the account's user token and the game's code.</summary>
    public async Task<SunwinStreamTicket> VerifyAsync(string userToken, string gameCode, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, VerifyPath)
        {
            Content = JsonContent.Create(new VerifyRequest(siteKey, userToken, gameCode)),
        };
        request.Headers.TryAddWithoutValidation("Origin", WebOrigin);
        request.Headers.TryAddWithoutValidation("Referer", WebOrigin + "/");
        using var response = await clients.CreateClient(clientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new LiveUpstreamException($"HIT auth/verify ({gameCode}): HTTP {(int)response.StatusCode}.");
        }

        var body = await response.Content.ReadFromJsonAsync<VerifyResponse>(cancellationToken).ConfigureAwait(false)
            ?? throw new LiveUpstreamException($"HIT auth/verify ({gameCode}): empty body.");
        if (string.IsNullOrEmpty(body.StreamId) || string.IsNullOrEmpty(body.Token))
        {
            throw new LiveUpstreamException($"HIT auth/verify ({gameCode}): no streamId/token.");
        }

        // Nanocosmos (the player page only ever uses bintu/Nanocosmos); the stream account id is not used by this player.
        return new SunwinStreamTicket(body.StreamId, body.Token, "Nanocosmos", null);
    }

    private sealed record VerifyRequest(
        [property: JsonPropertyName("site")] string Site,
        [property: JsonPropertyName("token")] string Token,
        [property: JsonPropertyName("gameCode")] string GameCode);

    private sealed record VerifyResponse(
        [property: JsonPropertyName("streamId")] string? StreamId,
        [property: JsonPropertyName("token")] string? Token,
        [property: JsonPropertyName("expireIn")] int? ExpireIn);
}
