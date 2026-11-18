using System.Text.Json;

namespace Platform.Infrastructure.Games.Live.Volta;

/// <summary>
/// The one extra HTTP call the Volta S (<c>volta_balance</c>, gid 325) feed needs beyond the shared token mint: its agent
/// SETTING, which carries the home match-feed socket (verified live 2026-11-16). Unlike gid 313's unauthenticated
/// <c>/volta/setting</c>, this one is token-authenticated — <c>GET {apiDomain}/agents/32/settings</c> with the Volta token in a
/// <c>token</c> header (the client's <c>header_token</c>) — and answers with a positional-KEYED object, not <c>{domains:{…}}</c>:
/// index <c>"4"</c> is the wSocket array whose first entry is the home feed (<c>wss://novoba.sb21.net</c>), <c>"7"</c> the betting
/// socket. The token itself is minted by <see cref="VoltaFeedClient.GetVoltaTokenAsync"/> (same account, agent, host as 313),
/// so this reuses the same <c>live-volta</c> HttpClient and adds no new endpoint of its own.
/// </summary>
public sealed class VoltaBalanceFeedClient(IHttpClientFactory clients, string clientName = VoltaFeedClient.DefaultClientName)
{
    /// <summary>GET the agent setting with the Volta token and return its home feed socket base (<c>wSocket[0]</c>,
    /// <c>wss://novoba.sb21.net</c>). Followed live so a provider domain rotation needs no redeploy. Throws
    /// <see cref="LiveUpstreamException"/> on a bad answer.</summary>
    public async Task<string> GetHomeSocketAsync(string settingsUrl, string voltaToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, settingsUrl);
        request.Headers.TryAddWithoutValidation("token", voltaToken); // the client's header_token.
        using var response = await clients.CreateClient(clientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new LiveUpstreamException($"Volta-balance settings: HTTP {(int)response.StatusCode}.");
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(Unwrap(body));
        // Positional-keyed object (parseAgentSettingInfo): "4" = wSocket array; its first entry is the home feed socket.
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("4", out var wsocket)
            || wsocket.ValueKind != JsonValueKind.Array
            || wsocket.GetArrayLength() == 0
            || wsocket[0].GetString() is not { Length: > 0 } socketUrl)
        {
            throw new LiveUpstreamException("Volta-balance settings: no wSocket[0].");
        }

        return socketUrl.TrimEnd('/');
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
