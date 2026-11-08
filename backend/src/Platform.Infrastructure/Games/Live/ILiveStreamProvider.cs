namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// One isolated live-stream source (docs/NHIEM-VU-GAME-LIVESTREAM.md §4, the "plug-unplug" provider model). A provider owns
/// everything for its games — its own connections, token lifecycle, protocol and reconnect — and writes the rounds it reads
/// to the shared <see cref="ILiveRoundStore"/>. Providers run fully independently (see <see cref="LiveIngestionEngine"/>): no
/// provider may affect or congest another, so adding a new gateway later is a new provider, never a change to an old one.
/// </summary>
public interface ILiveStreamProvider
{
    /// <summary>A short name for logs (e.g. "Sunwin", "C5-BauCua").</summary>
    string Name { get; }

    /// <summary>The game ids this provider serves (for diagnostics; the provider itself owns the routing).</summary>
    IReadOnlyList<int> GameIds { get; }

    /// <summary>Runs until cancelled. A provider keeps its own internal connect/reconnect loop; it should not return until
    /// cancellation. If it throws, the engine restarts it in isolation — other providers are untouched.</summary>
    Task RunAsync(CancellationToken cancellationToken);
}
