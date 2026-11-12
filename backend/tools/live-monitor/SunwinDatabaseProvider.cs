using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Infrastructure.Games.Live;

namespace LiveMonitor;

/// <summary>
/// The Sunwin tiles (305/306) read back from the round mirror instead of a socket of the monitor's own (--sunwin-from-db,
/// docs/THIET-KE-LIVE.md §4.7 (a)). Sunwin feeds game frames only to the NEWEST socket of a token, so once the worker holds the
/// seed's socket a second one here would mute it (prod 2026-11-12): the monitor opens none and draws what the worker recorded in
/// game.live_round, logged in as its own read-only role (live_monitor_reader). A failed read keeps the last tiles — whose
/// freshness is the mirror's newest write, so they age into a dead feed on the dashboard instead of lying — and is tried again at
/// the next poll. Logged once per outage, without the connection string or the server's message.
/// </summary>
public sealed class SunwinDatabaseProvider(
    LiveRoundSnapshotReader reader,
    MonitorStore store,
    IReadOnlyList<int> gameIds,
    TimeProvider time,
    ILogger<SunwinDatabaseProvider> logger) : ILiveStreamProvider
{
    /// <summary>How often the mirror is read: well inside a round's betting window, two indexed reads of a few rows each.</summary>
    public static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(1.5);

    public string Name => "Sunwin (round mirror)";

    public IReadOnlyList<int> GameIds => gameIds;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Sunwin DB reader: tiles {Games} read from game.live_round; the monitor opens no Sunwin socket", string.Join(",", gameIds));
        using var timer = new PeriodicTimer(PollEvery, time);
        var failing = false;
        do
        {
            try
            {
                var tiles = await reader.ReadAsync(gameIds, cancellationToken).ConfigureAwait(false);
                foreach (var tile in tiles.Values)
                {
                    store.ApplyDatabaseTile(tile);
                }

                if (failing)
                {
                    failing = false;
                    logger.LogInformation("Sunwin DB reader: reading the round mirror again");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                if (!failing)
                {
                    failing = true;
                    logger.LogWarning("Sunwin DB reader: could not read the round mirror ({Error}); keeping the last tiles", Describe(ex));
                }
            }
        }
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false));
    }

    // The kind of failure only: a server or driver message can carry the host, the database or the role.
    private static string Describe(Exception ex) => ex switch
    {
        PostgresException pg => "PostgreSQL " + pg.SqlState,
        NpgsqlException => "Npgsql " + ex.GetType().Name,
        _ => ex.GetType().Name,
    };
}
