using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// The two upstream auth calls of the Sunwin live account (docs/NHIEM-VU-GAME-LIVESTREAM.md §3.1.D, §3.2), both verified:
/// the Fast Refresh that renews the access token without a browser, and auth-stream that issues a game's video ticket. Each
/// throws <see cref="LiveUpstreamException"/> when the upstream says no or its answer has no data — the broker catches it,
/// logs it and tries again at the next tick (no money moves here).
/// </summary>
public sealed class SunwinAuthClient(IHttpClientFactory clients, LiveConfigResolver resolver, string clientName = "live-sunwin")
{
    /// <summary>The default named HttpClient (<see cref="LiveServiceCollectionExtensions"/>): its timeout and headers. A
    /// second operator (789Club) constructs this with its own client name ("live-789", atpman.net base), so one class serves
    /// both auth hosts without change.</summary>
    public const string ClientName = "live-sunwin";

    private const string RefreshPath = "/gameapi/public/auth/refresh";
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
    /// POST /gameapi/public/auth/refresh {refreshToken, deviceId, platformId} → a new access token (verified from
    /// refresh-token.js). Success is <c>code == 0</c>; the answer may carry a rotated refresh token, or none.
    /// </summary>
    public async Task<SunwinRefreshResult> RefreshAccessTokenAsync(
        string refreshToken, string deviceId, int platformId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, RefreshPath)
        {
            Content = JsonContent.Create(new RefreshRequest(refreshToken, deviceId, platformId)),
        };
        StampOrigin(request);
        using var response = await clients.CreateClient(clientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new LiveUpstreamException($"Sunwin refresh: HTTP {(int)response.StatusCode}.");
        }

        var body = await response.Content.ReadFromJsonAsync<RefreshResponse>(cancellationToken).ConfigureAwait(false)
            ?? throw new LiveUpstreamException("Sunwin refresh: empty body.");
        if (body.Code != 0 || body.Data is null || string.IsNullOrEmpty(body.Data.AccessToken))
        {
            throw new LiveUpstreamException($"Sunwin refresh: code {body.Code}, no access token.");
        }

        return new SunwinRefreshResult(body.Data.AccessToken, body.Data.RefreshToken);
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

    private sealed record RefreshRequest(
        [property: JsonPropertyName("refreshToken")] string RefreshToken,
        [property: JsonPropertyName("deviceId")] string DeviceId,
        [property: JsonPropertyName("platformId")] int PlatformId);

    private sealed record RefreshResponse(
        [property: JsonPropertyName("code")] int Code,
        [property: JsonPropertyName("data")] RefreshData? Data);

    private sealed record RefreshData(
        [property: JsonPropertyName("accessToken")] string? AccessToken,
        [property: JsonPropertyName("refreshToken")] string? RefreshToken);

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

/// <summary>A refresh's result: the new access token, and a rotated refresh token when the upstream sent one.</summary>
public readonly record struct SunwinRefreshResult(string AccessToken, string? RotatedRefreshToken);

/// <summary>
/// A game's video ticket from auth-stream: the stream name, the short-lived JWT, the provider, and the stream account id
/// (only the JStream "phising/idol notice" streams carry one — the player URL needs it; the Nanocosmos games leave it null).
/// </summary>
public readonly record struct SunwinStreamTicket(string StreamName, string Token, string Provider, string? StreamAccountId);

/// <summary>The upstream said no, or its answer had no usable data. The broker logs it and tries again at the next tick.</summary>
public sealed class LiveUpstreamException(string message) : Exception(message);
