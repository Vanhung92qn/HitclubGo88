using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.NaTra;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Slots.NaTra;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Ledger;
using Platform.Protocol.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.Cc30;

/// <summary>
/// The cc30 slot family in the game host (docs/THIET-KE-SLOT-CC30.md §4): its session store, one cc30 game a version (Na Tra), the
/// room of its seats, the pump of its jackpots' channel, and the draws of its trial play. Added before the cc30 socket (<see cref="Cc30Hosting.AddCc30"/>), as
/// every cc30 game is; another version is one more line here.
/// </summary>
internal static class Cc30SlotHosting
{
    public static IServiceCollection AddCc30Slots(this IServiceCollection services)
    {
        services.TryAddSingleton(provider => new Cc30SlotPoolReader(provider.GetRequiredService<NpgsqlDataSource>()));
        services.TryAddSingleton(provider => new Cc30SlotHistoryStore(provider.GetRequiredService<NpgsqlDataSource>()));
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        services.TryAddSingleton(new Cc30SlotTrialRandom(new CryptoRandomSource()));
        return services
            .AddCc30Clock()
            .AddSingleton(provider => new Cc30SlotSessionStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<BusinessCalendar>(),
                new CryptoRandomSource(),
                provider.GetRequiredService<IConfiguration>(),
                provider.GetRequiredService<ILogger<Cc30SlotSessionStore>>()))
            .AddSingleton<Cc30SlotRoom>()
            .AddSingleton(provider => new Cc30SlotServices(
                provider.GetRequiredService<Cc30SlotSessionStore>(),
                provider.GetRequiredService<Cc30SlotPoolReader>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<Cc30SlotRoom>(),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredService<Cc30SlotTrialRandom>().Source))
            .AddSingleton<ICc30Game>(provider => new Cc30SlotGame(
                new NaTraGame(),
                new NaTraFrames(),
                provider.GetRequiredService<Cc30SlotServices>(),
                provider.GetRequiredService<ILoggerFactory>().CreateLogger<Cc30SlotSeat>()))
            .AddHostedService<Cc30SlotJackpotPump>();
    }
}

/// <summary>
/// Reads each version's pools every <see cref="Every"/> while a seat of it joined, and tells the ones that moved on the version's
/// channel as <c>jud</c> (the client merges them into what it shows: Jackpot.ts:58-61). A read that fails is tried at the next tick:
/// the client keeps what it shows.
/// </summary>
internal sealed partial class Cc30SlotJackpotPump(
    IEnumerable<ICc30Game> games,
    Cc30SlotRoom room,
    Cc30SlotPoolReader pools,
    Cc30Clock clock,
    TimeProvider time,
    ILogger<Cc30SlotJackpotPump> logger) : BackgroundService
{
    /// <summary>The client renders a jackpot over 3 s (TIME_UPDATE_JACKPOT_VALUE, Config9929.ts:219): no faster than that.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(3);

    // What each version's channel was told last, by pool key: only what moved is told again.
    private readonly Dictionary<Cc30SlotGame, Dictionary<string, long>> _shown = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var slots = games.OfType<Cc30SlotGame>().ToList();
        using var timer = new PeriodicTimer(Every, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                foreach (var game in slots)
                {
                    var seats = room.Of(game);
                    if (seats.Count == 0)
                    {
                        // A seat that joins is told every pool at its join; the next tick after it tells what moved since.
                        _shown.Remove(game);
                        continue;
                    }

                    try
                    {
                        await TellAsync(game, seats, stoppingToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                    {
                        LogReadFailed(logger, game.ServiceId, DatabaseWork.Describe(ex));
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
    }

    private async Task TellAsync(Cc30SlotGame game, IReadOnlyList<Cc30SlotSeat> seats, CancellationToken cancellationToken)
    {
        var read = await pools.ReadAsync(game.Slot.GameId, cancellationToken).ConfigureAwait(false);
        if (!_shown.TryGetValue(game, out var shown))
        {
            _shown[game] = shown = [];
        }

        var moved = new JsonObject();
        foreach (var pool in read)
        {
            var key = Cc30SlotFrame.PoolKey(game.ServiceId, pool.BetLevel, pool.Tier);
            if (!shown.TryGetValue(key, out var was) || was != pool.Amount)
            {
                moved[key] = pool.Amount;
                shown[key] = pool.Amount;
            }
        }

        if (moved.Count == 0)
        {
            return;
        }

        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            Cc30Session.NewId(), Cc30SlotWire.JackpotUpdated, Cc30Wire.Presence, clock.NowMilliseconds, game.ServiceId, Cc30Session.NewId(), moved, Cc30Session.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(game.JackpotNamespace, json)];
        foreach (var seat in seats)
        {
            seat.Socket.SendChannel(game.JackpotNamespace, group);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The jackpots of cc30 slot {Service} could not be read: {Reason}")]
    private static partial void LogReadFailed(ILogger logger, string service, string reason);
}
