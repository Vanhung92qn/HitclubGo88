using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// Runs every <see cref="ILiveStreamProvider"/> concurrently and in ISOLATION (docs/NHIEM-VU-GAME-LIVESTREAM.md §4, the
/// owner's hard rule: no stream may affect or congest another). Each provider runs in its own supervised task: a provider
/// that throws is logged and restarted with its own backoff, and a provider that hangs blocks only itself — the others keep
/// running, because nothing is shared on the ingestion path (each provider has its own connections; the round store is
/// written per game). "Plug-unplug": adding a gateway is a new provider in the list, nothing else changes.
/// </summary>
public sealed partial class LiveIngestionEngine(IEnumerable<ILiveStreamProvider> providers, TimeProvider time, ILogger<LiveIngestionEngine> logger)
{
    private static readonly TimeSpan RestartBackoffBase = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan RestartBackoffMax = TimeSpan.FromSeconds(30);

    private readonly List<ILiveStreamProvider> _providers = providers.ToList();

    /// <summary>Runs all providers until cancelled. Returns only when every provider has stopped (i.e. on cancellation).</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (_providers.Count == 0)
        {
            Log.NoProviders(logger);
            return;
        }

        var names = string.Join(", ", _providers.Select(p => p.Name));
        Log.Starting(logger, _providers.Count, names);
        await Task.WhenAll(_providers.Select(p => SuperviseAsync(p, cancellationToken))).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs one provider forever, restarting it with a capped backoff if it ever throws — all caught at THIS provider's
    /// boundary, so a failure here never propagates to another provider's task.
    /// </summary>
    private async Task SuperviseAsync(ILiveStreamProvider provider, CancellationToken cancellationToken)
    {
        var attempts = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var games = string.Join(",", provider.GameIds);
                Log.ProviderStarting(logger, provider.Name, games);
                await provider.RunAsync(cancellationToken).ConfigureAwait(false);
                attempts = 0; // a provider returning without cancellation is unusual; restart it at once.
                if (!cancellationToken.IsCancellationRequested)
                {
                    Log.ProviderReturned(logger, provider.Name);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.ProviderFailed(logger, provider.Name, ex);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            var delay = TimeSpan.FromMilliseconds(Math.Min(
                RestartBackoffBase.TotalMilliseconds * Math.Pow(2, attempts), RestartBackoffMax.TotalMilliseconds));
            attempts++;
            try
            {
                await Task.Delay(delay, time, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Live ingestion: starting {Count} provider(s): {Names}")]
        public static partial void Starting(ILogger logger, int count, string names);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live ingestion: no providers registered; nothing to ingest")]
        public static partial void NoProviders(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live ingestion: provider {Provider} starting (games {Games})")]
        public static partial void ProviderStarting(ILogger logger, string provider, string games);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live ingestion: provider {Provider} returned without cancellation; restarting")]
        public static partial void ProviderReturned(ILogger logger, string provider);

        [LoggerMessage(Level = LogLevel.Error, Message = "Live ingestion: provider {Provider} threw; restarting it (others unaffected)")]
        public static partial void ProviderFailed(ILogger logger, string provider, Exception exception);
    }
}
