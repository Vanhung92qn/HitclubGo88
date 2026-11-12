using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Platform.Infrastructure.Games.Live.Hit;

/// <summary>
/// A hytsocesk-family live-video auth client, shared by every operator on that backend (HITCLUB v.hitclub.dealer, B52
/// play.b52r.club — same Cocos 2.1.3 client, same player pages). Verified from each client's own player page: <c>POST
/// &lt;verifyUrl&gt; {site, token, gameCode}</c> → <c>{streamId, token, expireIn}</c>, where <c>token</c> is the short-lived
/// Nanocosmos JWT and <c>streamId</c> the stream name; <c>gameCode</c> is "tx" (Tài Xỉu Live) or "xd" (Xóc Đĩa Live). The
/// site key, web origin and verify URL differ per operator (HITCLUB 3550581795 / v.hitclub.dealer / authenstreamapi.hytsocesk.com;
/// B52 1370443343 / play.b52r.club / authenstreamapi.genesockezlyfeapy.com), so they are per-instance, not constants.
/// </summary>
public sealed class HitAuthClient(IHttpClientFactory clients, string siteKey, string webOrigin, string verifyUrl, string clientName = HitAuthClient.ClientName)
{
    public const string ClientName = "live-hit";

    private const string VerifyPath = "/api/v4/auth/verify";

    /// <summary>The site key this operator's auth-verify expects (the player page's <c>siteKey</c> query parameter).</summary>
    public string SiteKey { get; } = siteKey;

    /// <summary>The web origin this operator's auth-verify checks (the player page's own host); the browser sends it, so the
    /// server-side call must too, or the verify answers 401 (confirmed live — the token is valid, only the Origin was missing).
    /// Neither HITCLUB nor B52 rotates this web host like Sunwin, so it is fixed per operator.</summary>
    public string WebOrigin { get; } = webOrigin;

    /// <summary>The full auth-verify URL, as the operator player page's <c>authLive</c> query parameter wants it (the page mints
    /// browser-side against this). Used to build the popup player URL — this video is domain+IP-bound, so it can only be minted
    /// in the viewer's own browser on the operator's own page, never server-side into our /live-player.</summary>
    public string VerifyUrl { get; } = verifyUrl;

    /// <summary>Mints the Nanocosmos video ticket for a game, using the account's user token and the game's code.</summary>
    public async Task<SunwinStreamTicket> VerifyAsync(string userToken, string gameCode, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, VerifyPath)
        {
            Content = JsonContent.Create(new VerifyRequest(SiteKey, userToken, gameCode)),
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
        // HITCLUB answers a single streamId; B52 answers streamIds[] (several bintu edges) — take the first either way.
        var streamId = !string.IsNullOrEmpty(body.StreamId) ? body.StreamId
            : body.StreamIds is { Length: > 0 } ids ? ids[0] : null;
        if (string.IsNullOrEmpty(streamId) || string.IsNullOrEmpty(body.Token))
        {
            throw new LiveUpstreamException($"HIT auth/verify ({gameCode}): no streamId/token.");
        }

        // Nanocosmos (the player page only ever uses bintu/Nanocosmos); the stream account id is not used by this player.
        return new SunwinStreamTicket(streamId, body.Token, "Nanocosmos", null);
    }

    private sealed record VerifyRequest(
        [property: JsonPropertyName("site")] string Site,
        [property: JsonPropertyName("token")] string Token,
        [property: JsonPropertyName("gameCode")] string GameCode);

    private sealed record VerifyResponse(
        [property: JsonPropertyName("streamId")] string? StreamId,
        [property: JsonPropertyName("streamIds")] string[]? StreamIds,
        [property: JsonPropertyName("token")] string? Token,
        [property: JsonPropertyName("expireIn")] int? ExpireIn);
}
