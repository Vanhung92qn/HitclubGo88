using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Platform.Infrastructure.Games.Live.C5;

/// <summary>
/// Exchanges the Sunwin access token for a C5/StreamingTP agent token (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3, captured):
/// <c>GET sport.azhkthg1.com/?command=get-token</c> with the access token as the raw <c>Authorization</c> value (no
/// "Bearer", exactly like Sunwin's auth-stream) returns <c>{ "data": { "token": "32-…" }, "status": 0 }</c>. That token goes
/// on the game WS URL. Throws <see cref="LiveUpstreamException"/> on any non-answer so the provider retries.
/// </summary>
public sealed class C5AuthClient(IHttpClientFactory clients)
{
    /// <summary>The named HttpClient (registered with the VN proxy), shared by all C5 games.</summary>
    public const string ClientName = "live-c5";

    public async Task<string> GetAgentTokenAsync(string getTokenUrl, string accessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, getTokenUrl);
        request.Headers.TryAddWithoutValidation("Authorization", accessToken);
        using var response = await clients.CreateClient(ClientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new LiveUpstreamException($"C5 get-token: HTTP {(int)response.StatusCode}.");
        }

        var body = await response.Content.ReadFromJsonAsync<GetTokenResponse>(cancellationToken).ConfigureAwait(false)
            ?? throw new LiveUpstreamException("C5 get-token: empty body.");
        if (body.Status != 0 || body.Data is null || string.IsNullOrEmpty(body.Data.Token))
        {
            throw new LiveUpstreamException($"C5 get-token: status {body.Status}, no token.");
        }

        return body.Data.Token;
    }

    private sealed record GetTokenResponse(
        [property: JsonPropertyName("status")] int Status,
        [property: JsonPropertyName("data")] GetTokenData? Data);

    private sealed record GetTokenData([property: JsonPropertyName("token")] string? Token);
}
