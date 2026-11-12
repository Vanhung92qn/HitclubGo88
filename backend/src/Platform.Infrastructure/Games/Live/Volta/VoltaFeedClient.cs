using System.Text.Json;

namespace Platform.Infrastructure.Games.Live.Volta;

/// <summary>
/// The two unauthenticated/token HTTP calls the Volta feed needs before it opens its WebSocket (verified live 2026-11-11):
/// the provider SETTING (its current domains — the match-feed socket and the video player-page base) and the token mint. The
/// match data itself comes over the push socket (<see cref="VoltaFeedWebSocket"/>), not REST, so there is no polling here.
/// </summary>
public sealed class VoltaFeedClient(IHttpClientFactory clients, string clientName = VoltaFeedClient.DefaultClientName)
{
    /// <summary>The named HttpClient the registration configures with the Live lane's proxy and a short timeout.</summary>
    public const string DefaultClientName = "live-volta";

    /// <summary>GET the provider setting and return its domains: <c>socket</c> (the push feed, <c>wss://novoga.sb21.net</c>),
    /// <c>expose</c> (REST base) and <c>urlVideoJS</c> (the player-page base, <c>https://iuvtr.sb21.net</c>). Followed live so a
    /// provider domain rotation needs no redeploy. Unauthenticated. Throws <see cref="LiveUpstreamException"/> on a bad answer.</summary>
    public async Task<VoltaSetting> GetSettingAsync(string settingUrl, int agentId, CancellationToken cancellationToken)
    {
        var url = settingUrl + (settingUrl.Contains('?') ? "&" : "?") + "agentId=" + agentId;
        using var response = await clients.CreateClient(clientName).GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new LiveUpstreamException($"Volta setting: HTTP {(int)response.StatusCode}.");
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(Unwrap(body));
        if (!document.RootElement.TryGetProperty("domains", out var domains)
            || !domains.TryGetProperty("socket", out var socket)
            || socket.GetString() is not { Length: > 0 } socketUrl)
        {
            throw new LiveUpstreamException("Volta setting: no domains.socket.");
        }

        var expose = domains.TryGetProperty("expose", out var e) ? e.GetString() ?? "" : "";
        var videoJs = domains.TryGetProperty("urlVideoJS", out var v) ? v.GetString() ?? "" : "";
        return new VoltaSetting(expose.TrimEnd('/'), videoJs.TrimEnd('/'), socketUrl.TrimEnd('/'));
    }

    /// <summary>GET the Volta token with the Sunwin access token in the Authorization header (no scheme, as the client sends
    /// it). Returns the <c>32-&lt;hex&gt;</c> token used on the feed socket URL. Throws on a bad answer.</summary>
    public async Task<string> GetVoltaTokenAsync(string getTokenUrl, string accessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, getTokenUrl);
        request.Headers.TryAddWithoutValidation("Authorization", accessToken);
        using var response = await clients.CreateClient(clientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new LiveUpstreamException($"Volta get-token: HTTP {(int)response.StatusCode}.");
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(Unwrap(body));
        if (!document.RootElement.TryGetProperty("data", out var data)
            || !data.TryGetProperty("token", out var token)
            || token.GetString() is not { Length: > 0 } value)
        {
            throw new LiveUpstreamException("Volta get-token: no data.token.");
        }

        return value;
    }

    /// <summary>A few provider endpoints wrap their JSON in a JSON STRING; unwrap one layer so the caller parses the object.</summary>
    private static string Unwrap(string body)
    {
        var trimmed = body.TrimStart();
        if (!trimmed.StartsWith('"'))
        {
            return body;
        }

        try
        {
            return JsonSerializer.Deserialize<string>(trimmed) ?? trimmed;
        }
        catch (JsonException)
        {
            return trimmed;
        }
    }
}

/// <summary>The provider's current domains: the push-feed socket, the REST base, and the video player-page base.</summary>
public readonly record struct VoltaSetting(string ExposeBase, string VideoJsBase, string SocketUrl);
