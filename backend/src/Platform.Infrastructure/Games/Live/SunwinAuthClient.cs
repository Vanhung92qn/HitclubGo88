using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// The upstream auth call of the Sunwin live account (docs/NHIEM-VU-GAME-LIVESTREAM.md §3.2), verified: auth-stream, which issues
/// a game's video ticket for the account's access token. It throws <see cref="LiveUpstreamException"/> when the upstream says no
/// or its answer has no data — the broker catches it, logs it and tries again at the next tick (no money moves here). The old
/// Fast Refresh (<c>/gameapi/public/auth/refresh</c>) is gone: the upstream answers it 400 since 05/2026, and the access token now
/// comes from the relogin's seed (docs/THIET-KE-LIVE.md §4.1).
/// </summary>
public sealed class SunwinAuthClient(IHttpClientFactory clients, LiveConfigResolver resolver, string clientName = "live-sunwin")
{
    /// <summary>The default named HttpClient (<see cref="LiveServiceCollectionExtensions"/>): its timeout and headers. A
    /// second operator (789Club) constructs this with its own client name ("live-789", atpman.net base), so one class serves
    /// both auth hosts without change.</summary>
    public const string ClientName = "live-sunwin";

    private const string AuthStreamPath = "/gameapi/public/livestream/auth-stream";

    // The Origin/Referer the upstream checks is the CURRENT web domain, which rotates every few days; take it from the
    // resolver per request so a domain change is followed with no restart (docs/NHIEM-VU-GAME-LIVESTREAM.md §6).
    private void StampOrigin(HttpRequestMessage request)
    {
        var config = resolver.Current;
        request.Headers.TryAddWithoutValidation("Origin", config.WebOrigin);
        request.Headers.TryAddWithoutValidation("Referer", config.WebBase + "/");
    }

    /// <summary>
    /// POST /gameapi/public/livestream/auth-stream {gameId, platformId} with the access token in the Authorization header
    /// (NO "Bearer" prefix, verified) → the game's {streamName, token, provider} (verified from the client source). Success
    /// is <c>status == 0</c>; <c>provider == "JStream"</c> means the Dolby Millicast fallback, otherwise Nanocosmos.
    /// </summary>
    public async Task<SunwinStreamTicket> AuthStreamAsync(
        string accessToken, int gameId, int platformId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, AuthStreamPath)
        {
            Content = JsonContent.Create(new AuthStreamRequest(gameId, platformId)),
        };
        // The access token is the whole Authorization value, with no scheme — the client sends it exactly so.
        request.Headers.TryAddWithoutValidation("Authorization", accessToken);
        StampOrigin(request);
        using var response = await clients.CreateClient(clientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new LiveUpstreamException($"Sunwin auth-stream (game {gameId}): HTTP {(int)response.StatusCode}.");
        }

        var body = await response.Content.ReadFromJsonAsync<AuthStreamResponse>(cancellationToken).ConfigureAwait(false)
            ?? throw new LiveUpstreamException($"Sunwin auth-stream (game {gameId}): empty body.");
        if (body.Status != 0 || body.Data is null
            || string.IsNullOrEmpty(body.Data.StreamName) || string.IsNullOrEmpty(body.Data.Token))
        {
            throw new LiveUpstreamException($"Sunwin auth-stream (game {gameId}): status {body.Status}, no ticket.");
        }

        var provider = string.Equals(body.Data.Provider, "JStream", StringComparison.OrdinalIgnoreCase) ? "JStream" : "Nanocosmos";
        return new SunwinStreamTicket(body.Data.StreamName, body.Data.Token, provider, body.Data.StreamAccountId);
    }

    private sealed record AuthStreamRequest(
        [property: JsonPropertyName("gameId")] int GameId,
        [property: JsonPropertyName("platformId")] int PlatformId);

    private sealed record AuthStreamResponse(
        [property: JsonPropertyName("status")] int Status,
        [property: JsonPropertyName("data")] AuthStreamData? Data);

    private sealed record AuthStreamData(
        [property: JsonPropertyName("streamName")] string? StreamName,
        [property: JsonPropertyName("token")] string? Token,
        [property: JsonPropertyName("provider")] string? Provider,
        [property: JsonPropertyName("streamAccountId")] string? StreamAccountId);
}

/// <summary>
/// A game's video ticket from auth-stream: the stream name, the short-lived JWT, the provider, and the stream account id
/// (only the JStream "phising/idol notice" streams carry one — the player URL needs it; the Nanocosmos games leave it null).
/// </summary>
public readonly record struct SunwinStreamTicket(string StreamName, string Token, string Provider, string? StreamAccountId);

/// <summary>The upstream said no, or its answer had no usable data. The broker logs it and tries again at the next tick.</summary>
public sealed class LiveUpstreamException(string message) : Exception(message);
