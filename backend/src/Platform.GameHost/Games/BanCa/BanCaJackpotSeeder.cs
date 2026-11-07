using Games.BanCa;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// Every host, once game 400's switch is open: Hũ Rồng (room 3) and Hũ Thiềm Thừ (room 4) seeded from the house, so the lobbies show
/// them before anyone opens a desk of the room (owner 2026-11-08: the lobby's icon read 0). The seed's key (<c>banca:seed:&lt;room&gt;</c>)
/// makes it once, whichever host or desk asks first (<see cref="BanCaSessionStore.SeedJackpotAsync"/>; a desk's opening still seeds
/// its room first). Until the switch is open, or after a failure, the next look is <see cref="BanCaOptions.SweepEvery"/> later; once
/// both are seeded, the service ends.
/// </summary>
internal sealed partial class BanCaJackpotSeeder(
    BanCaSessionStore store,
    IGameSwitches switches,
    DatabaseWork database,
    BanCaOptions options,
    TimeProvider time,
    ILogger<BanCaJackpotSeeder> logger) : BackgroundService
{
    private static readonly RoomKind[] Rooms = [RoomKind.Dragon, RoomKind.Frog];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await SeedAsync(stoppingToken).ConfigureAwait(false))
                {
                    return;
                }

                await Task.Delay(options.SweepEvery, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // The seed's key is fixed, so the next look sends the same transaction again: a seed whose outcome was unknown is
                // either found posted or posted then, never twice. A loop that throws would stop the host, every game of it.
                Log.SeedFailed(logger, ex.GetType().Name, DatabaseWork.Describe(ex));
                try
                {
                    await Task.Delay(options.SweepEvery, time, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }

    /// <summary>Both rooms seeded (true), or the switch closed (false).</summary>
    private async Task<bool> SeedAsync(CancellationToken cancellationToken)
    {
        if (await database.BackgroundAsync(ct => switches.ReadAsync(BanCaGame.GameId, ct), cancellationToken).ConfigureAwait(false) is not { Open: true })
        {
            return false;
        }

        foreach (var room in Rooms)
        {
            var held = await database.BackgroundAsync(ct => store.SeedJackpotAsync(room, ct), cancellationToken).ConfigureAwait(false);
            Log.Holds(logger, (short)room, held);
        }

        return true;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Bắn Cá: room {Room}'s jackpot is seeded and holds {Held}")]
        public static partial void Holds(ILogger logger, short room, long held);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Bắn Cá: seeding the jackpots failed ({Kind}: {Reason}); the next look tries again with the same key")]
        public static partial void SeedFailed(ILogger logger, string kind, string reason);
    }
}
