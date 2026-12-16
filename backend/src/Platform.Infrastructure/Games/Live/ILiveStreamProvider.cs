namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// One isolated live-stream source (docs/NHIEM-VU-GAME-LIVESTREAM.md §4, the "plug-unplug" provider model): a provider owns everything
/// for its games — its own connections, token lifecycle, protocol and reconnect — and writes the rounds it reads to the shared
/// <see cref="ILiveRoundStore"/>. The HITCLUB provider (<see cref="Hit.HitLiveProvider"/>) is one.
/// </summary>
public interface ILiveStreamProvider
{
    /// <summary>A short name for logs (e.g. "HITCLUB").</summary>
    string Name { get; }

    /// <summary>The game ids this provider serves (for diagnostics; the provider itself owns the routing).</summary>
    IReadOnlyList<int> GameIds { get; }

    /// <summary>Runs until cancelled. A provider keeps its own internal connect/reconnect loop; it should not return until cancellation.</summary>
    Task RunAsync(CancellationToken cancellationToken);
}
