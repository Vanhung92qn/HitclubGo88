using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Platform.Infrastructure.Games.Live.C5;

/// <summary>
/// Mints a C5/TechPlay Dealer-video token (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3, confirmed live). Unlike the game WS, the
/// video token is UNauthenticated: <c>POST {groupId, streamId, site}</c> to the stream-token API returns a short-lived
/// (~5 min) Nanocosmos JWT whose <c>domain</c> claim is <c>site</c> — so it only plays in an iframe served from that web
/// domain. The broker mints one per video load (lazy), which keeps every open iframe on its first, still-connected token and
/// still hands a fresh token to each new page load. Goes through the VN proxy like the rest of the C5 traffic.
/// </summary>
public sealed class C5VideoClient(IHttpClientFactory clients)
{
    public async Task<string> GetStreamTokenAsync(string groupId, string streamId, string siteHost, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, C5GameOptions.StreamTokenApiUrl)
        {
            Content = JsonContent.Create(new StreamTokenRequest(groupId, streamId, siteHost)),
        };
        // The token's domain claim is taken from the `site` field, not these headers, but the client sends them, so do too.
        request.Headers.TryAddWithoutValidation("Origin", $"https://{siteHost}");
        request.Headers.TryAddWithoutValidation("Referer", $"https://{siteHost}/");
        using var response = await clients.CreateClient(C5AuthClient.ClientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new LiveUpstreamException($"C5 stream-token (stream {streamId}): HTTP {(int)response.StatusCode}.");
        }

        var body = await response.Content.ReadFromJsonAsync<StreamTokenResponse>(cancellationToken).ConfigureAwait(false)
            ?? throw new LiveUpstreamException($"C5 stream-token (stream {streamId}): empty body.");
        if (body.Data is null || string.IsNullOrEmpty(body.Data.Token))
        {
            throw new LiveUpstreamException($"C5 stream-token (stream {streamId}): no token.");
        }

        return body.Data.Token;
    }

    private sealed record StreamTokenRequest(
        [property: JsonPropertyName("groupId")] string GroupId,
        [property: JsonPropertyName("streamId")] string StreamId,
        [property: JsonPropertyName("site")] string Site);

    private sealed record StreamTokenResponse([property: JsonPropertyName("data")] StreamTokenData? Data);

    private sealed record StreamTokenData([property: JsonPropertyName("token")] string? Token);
}
