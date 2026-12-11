using System.Text;

namespace Platform.Infrastructure.Maintenance;

/// <summary>
/// The worker's heartbeat to healthchecks.io (docs/THIET-KE-VONG-DOI-DU-LIEU.md §17): a round that ran pings the check's URL; a round
/// whose alerts cannot reach the owner pings its <c>/fail</c>. A worker, a database or a machine that stopped pings nothing, and
/// healthchecks.io tells the owner itself once the check's period and grace are over — what the bot cannot say when it is down with them.
/// The URL is a key (whoever pings it says "alive"): it goes over the named HttpClient <see cref="ClientName"/>, registered with no logger
/// (HttpClient's own lines print URLs), and a failure is only its kind — never the URL.
/// </summary>
/// <param name="pingBase">healthchecks.io's origin (<see cref="OpsPings.Origin"/>; a test's server in tests): only the URL's path after
/// <see cref="OpsPings.Origin"/> is sent to it.</param>
public sealed class OpsHeartbeat(IHttpClientFactory clients, Uri pingBase)
{
    public const string ClientName = "ops-heartbeat";

    /// <summary>A ping answers within this, or failed.</summary>
    public static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(10);

    /// <summary>The most of a ping's body (healthchecks.io logs it): a few words, never more.</summary>
    public const int MostBody = 200;

    /// <summary>
    /// Pings <paramref name="url"/> (one <see cref="OpsPings.Normalize"/> took) — its <c>/fail</c> when <paramref name="failed"/> — with
    /// <paramref name="body"/> as what the check's log shows. Null when healthchecks.io took it; the kind of failure otherwise
    /// ("unreachable", "http-404"…), never the URL.
    /// </summary>
    public async Task<string?> PingAsync(string url, bool failed, string body, CancellationToken cancellationToken)
    {
        var path = OpsPings.PathOf(url) + (failed ? "/fail" : string.Empty);
        var text = body.Length <= MostBody ? body : body[..MostBody];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(CallLimit);
        try
        {
            using var client = clients.CreateClient(ClientName);
            using var content = new StringContent(text, Encoding.UTF8, "text/plain");
            using var response = await client.PostAsync(new Uri(pingBase, path), content, timeout.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? null : $"http-{(int)response.StatusCode}";
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return "unreachable";
        }
        catch (HttpRequestException)
        {
            // Its message may name the URL: only the kind is kept.
            return "unreachable";
        }
    }
}
