using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.BiNgo;
using Games.Slots.Frankenstein;
using Games.Slots.LanSinh;
using Games.Slots.LocMaNhuY;
using Games.Slots.Momotaro;
using Games.Slots.NaTra;
using Games.Slots.OngDo;
using Games.Slots.Santa;
using Games.Slots.TayDu;
using Games.Slots.TuThanThu;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Slots.BiNgo;
using Platform.GameHost.Games.Slots.Frankenstein;
using Platform.GameHost.Games.Slots.LanSinh;
using Platform.GameHost.Games.Slots.LocMaNhuY;
using Platform.GameHost.Games.Slots.Momotaro;
using Platform.GameHost.Games.Slots.NaTra;
using Platform.GameHost.Games.Slots.OngDo;
using Platform.GameHost.Games.Slots.Santa;
using Platform.GameHost.Games.Slots.TayDu;
using Platform.GameHost.Games.Slots.TuThanThu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Ledger;
using Platform.Protocol.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.Cc30;

/// <summary>
/// The cc30 slot family in the game host (docs/THIET-KE-SLOT-CC30.md §4): its session store, one cc30 game a version (Na Tra), the
/// pump of its jackpots' channels, and the draws of its trial play. Added before the cc30 socket (<see cref="Cc30Hosting.AddCc30"/>), as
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
            .AddSingleton(provider => new Cc30SlotServices(
                provider.GetRequiredService<Cc30SlotSessionStore>(),
                provider.GetRequiredService<Cc30SlotPoolReader>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredService<Cc30SlotTrialRandom>().Source))
            .AddSingleton<ICc30Game>(provider => new Cc30SlotGame(
                new NaTraGame(),
                new NaTraFrames(),
                provider.GetRequiredService<Cc30SlotServices>(),
                provider.GetRequiredService<ILoggerFactory>().CreateLogger<Cc30SlotSeat>()))
            .AddSingleton<ICc30Game>(provider => new Cc30SlotGame(
                new OngDoGame(),
                new OngDoFrames(),
                provider.GetRequiredService<Cc30SlotServices>(),
                provider.GetRequiredService<ILoggerFactory>().CreateLogger<Cc30SlotSeat>()))
            .AddSingleton<ICc30Game>(provider => new Cc30SlotGame(
                new BiNgoGame(),
                new BiNgoFrames(),
                provider.GetRequiredService<Cc30SlotServices>(),
                provider.GetRequiredService<ILoggerFactory>().CreateLogger<Cc30SlotSeat>()))
            .AddSingleton<ICc30Game>(provider => new Cc30SlotGame(
                new TuThanThuGame(),
                new TuThanThuFrames(),
                provider.GetRequiredService<Cc30SlotServices>(),
                provider.GetRequiredService<ILoggerFactory>().CreateLogger<Cc30SlotSeat>()))
            .AddSingleton<ICc30Game>(provider => new Cc30SlotGame(
                new LanSinhGame(),
                new LanSinhFrames(),
                provider.GetRequiredService<Cc30SlotServices>(),
                provider.GetRequiredService<ILoggerFactory>().CreateLogger<Cc30SlotSeat>()))
            .AddSingleton<ICc30Game>(provider => new Cc30SlotGame(
                new FrankensteinGame(),
                new FrankensteinFrames(),
                provider.GetRequiredService<Cc30SlotServices>(),
                provider.GetRequiredService<ILoggerFactory>().CreateLogger<Cc30SlotSeat>()))
            .AddSingleton<ICc30Game>(provider => new Cc30SlotGame(
                new TayDuGame(),
                new TayDuFrames(),
                provider.GetRequiredService<Cc30SlotServices>(),
                provider.GetRequiredService<ILoggerFactory>().CreateLogger<Cc30SlotSeat>()))
            .AddSingleton<ICc30Game>(provider => new Cc30SlotGame(
                new SantaGame(),
                new SantaFrames(),
                provider.GetRequiredService<Cc30SlotServices>(),
                provider.GetRequiredService<ILoggerFactory>().CreateLogger<Cc30SlotSeat>()))
            .AddSingleton<ICc30Game>(provider => new Cc30SlotGame(
                new MomotaroGame(),
                new MomotaroFrames(),
                provider.GetRequiredService<Cc30SlotServices>(),
                provider.GetRequiredService<ILoggerFactory>().CreateLogger<Cc30SlotSeat>()))
            .AddSingleton<ICc30Game>(provider => new Cc30SlotGame(
                new LocMaNhuYGame(),
                new LocMaNhuYFrames(),
                provider.GetRequiredService<Cc30SlotServices>(),
                provider.GetRequiredService<ILoggerFactory>().CreateLogger<Cc30SlotSeat>()))
            .AddHostedService<Cc30SlotJackpotPump>();
    }
}

/// <summary>
/// Reads each version's pools every <see cref="Every"/> while a socket has the version's channel open, and tells them on it as
/// <c>jud</c> (the client merges them into what it shows: Jackpot.ts:58-61): every pool to a socket new to the channel, then what moved.
/// The channel is the socket's namespace, not its join: a client back on a new socket after a lost network opens the channel again by
/// itself and sends no join (gameStateSlot.ts:421-423 only marks the network resumed). A read that fails is tried at the next tick: the
/// client keeps what it shows.
/// </summary>
internal sealed partial class Cc30SlotJackpotPump(
    IEnumerable<ICc30Game> games,
    Cc30Sockets sockets,
    Cc30SlotPoolReader pools,
    Cc30Clock clock,
    TimeProvider time,
    ILogger<Cc30SlotJackpotPump> logger) : BackgroundService
{
    /// <summary>The client renders a jackpot over 3 s (TIME_UPDATE_JACKPOT_VALUE, Config9929.ts:219): no faster than that.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(3);

    // What each version's channel was told last, by pool key: only what moved is told again.
    private readonly Dictionary<Cc30SlotGame, Dictionary<string, long>> _shown = [];

    // The sockets each version's channel has told every pool: one that opens the channel since is told them all at its first tick.
    private readonly Dictionary<Cc30SlotGame, HashSet<Cc30Session>> _told = [];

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
                    var listening = sockets.Listening(game.JackpotNamespace);
                    if (listening.Count == 0)
                    {
                        _shown.Remove(game);
                        _told.Remove(game);
                        continue;
                    }

                    try
                    {
                        await TellAsync(game, listening, stoppingToken).ConfigureAwait(false);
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

    private async Task TellAsync(Cc30SlotGame game, IReadOnlyList<Cc30Session> listening, CancellationToken cancellationToken)
    {
        var read = await pools.ReadAsync(game.Slot.GameId, cancellationToken).ConfigureAwait(false);
        if (!_shown.TryGetValue(game, out var shown))
        {
            _shown[game] = shown = [];
        }

        if (!_told.TryGetValue(game, out var told))
        {
            _told[game] = told = [];
        }

        var every = new JsonObject();
        var moved = new JsonObject();
        foreach (var pool in read)
        {
            var key = Cc30SlotFrame.PoolKey(game.ServiceId, pool.BetLevel, pool.Tier);
            every[key] = pool.Amount;
            if (!shown.TryGetValue(key, out var was) || was != pool.Amount)
            {
                moved[key] = pool.Amount;
                shown[key] = pool.Amount;
            }
        }

        // The sockets gone or closed to the channel are forgotten: one that opens it again is new to it.
        told.IntersectWith(listening);
        var newcomers = listening.Where(socket => !told.Contains(socket)).ToList();
        if (moved.Count > 0 && told.Count > 0)
        {
            var group = Group(game, moved);
            foreach (var socket in told)
            {
                socket.SendChannel(game.JackpotNamespace, group);
            }
        }

        if (newcomers.Count > 0)
        {
            var group = Group(game, every);
            foreach (var socket in newcomers)
            {
                socket.SendChannel(game.JackpotNamespace, group);
                told.Add(socket);
            }
        }
    }

    private Cc30WireMessage[] Group(Cc30SlotGame game, JsonObject pools)
    {
        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            Cc30Session.NewId(), Cc30SlotWire.JackpotUpdated, Cc30Wire.Presence, clock.NowMilliseconds, game.ServiceId, Cc30Session.NewId(), pools, Cc30Session.MessageVersion));
        return [.. Cc30Envelope.EncodePlusOne(game.JackpotNamespace, json)];
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The jackpots of cc30 slot {Service} could not be read: {Reason}")]
    private static partial void LogReadFailed(ILogger logger, string service, string reason);
}
