namespace Platform.Infrastructure.Hosting;

/// <summary>
/// The loops of a background service, run together until it stops. The first that ends while the service runs ends the
/// service with it — its fault, or an error if it returned — so the host sees it now (BackgroundServiceExceptionBehavior
/// stops it, and the container restarts). Under Task.WhenAll the fault waited for the other loops to end at shutdown,
/// unobserved, the service half-running all the while (review P4.6: the cluster bus in round 1, the login sweep in round 2).
/// </summary>
public static class BackgroundLoops
{
    /// <param name="owner">The service, as an error names it: "the cluster bus".</param>
    /// <param name="stoppingToken">The service's stop: once it is asked, every loop is awaited to its end.</param>
    /// <param name="loops">Each loop, already running; each ends only once <paramref name="stoppingToken"/> is cancelled.</param>
    public static async Task SuperviseAsync(string owner, CancellationToken stoppingToken, params Task[] loops)
    {
        var first = await Task.WhenAny(loops).ConfigureAwait(false);
        if (!stoppingToken.IsCancellationRequested)
        {
            await first.ConfigureAwait(false);
            throw new InvalidOperationException($"A loop of {owner} ended while it was running.");
        }

        await Task.WhenAll(loops).ConfigureAwait(false);
    }
}
