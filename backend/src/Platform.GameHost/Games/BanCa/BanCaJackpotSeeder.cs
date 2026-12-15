using Games.BanCa;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// Every host, once its version's switch is open (<see cref="BanCaVersion"/>; Thiềm Thừ, 400, on Sunwin): Hũ Rồng (room 3) and Hũ Thiềm
/// Thừ (room 4) — those of the version's rooms, each jackpot of each (Hải Thần's room 4, once its rules have it: Hũ Vàng and Hũ Bạc) — seeded from the house, so the lobbies show them before
/// anyone opens a desk of the room (owner 2026-11-08: the lobby's icon read 0). The seed's key (<see cref="BanCaSessionStore.SeedKeyOf"/>) makes it once, whichever host or desk asks first (<see cref="BanCaSessionStore.SeedJackpotAsync"/>; a desk's opening still seeds
/// its room first). Until the switch is open, or after a failure, the next look is <see cref="BanCaOptions.SweepEvery"/> later; once
/// all are seeded, the service ends.
/// </summary>
internal sealed partial class BanCaJackpotSeeder(
    BanCaSessionStore store,
    IGameSwitches switches,
    DatabaseWork database,
    BanCaOptions options,
    BanCaVersion version,
    TimeProvider time,
    ILogger<BanCaJackpotSeeder> logger) : BackgroundService
{
    /// <summary>The rooms that have a jackpot, of those the version has (<see cref="BanCaRules.Rooms"/>): Thiềm Thừ's 3 and 4, Hải Thần's 3 and 4 (the gods' two).</summary>
    private readonly RoomKind[] _rooms = [.. BanCaRules.Of(version.GameId).Rooms.Where(room => room is RoomKind.Dragon or RoomKind.Frog)];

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

    /// <summary>Every jackpot room seeded (true), or the switch closed (false).</summary>
    private async Task<bool> SeedAsync(CancellationToken cancellationToken)
    {
        if (await database.BackgroundAsync(ct => switches.ReadAsync(version.GameId, ct), cancellationToken).ConfigureAwait(false) is not { Open: true })
        {
            return false;
        }

        foreach (var room in _rooms)
        {
            // Every jackpot of the room: its one, or the gods' two (V605).
            var held = await database.BackgroundAsync(ct => store.SeedRoomJackpotsAsync(version.GameId, room, ct), cancellationToken).ConfigureAwait(false);
            foreach (var (pot, amount) in held)
            {
                Log.Holds(logger, (short)room, (short)pot, amount);
            }
        }

        return true;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Bắn Cá: room {Room}'s jackpot {Pot} is seeded and holds {Held}")]
        public static partial void Holds(ILogger logger, short room, short pot, long held);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Bắn Cá: seeding the jackpots failed ({Kind}: {Reason}); the next look tries again with the same key")]
        public static partial void SeedFailed(ILogger logger, string kind, string reason);
    }
}
