using System.Diagnostics.Metrics;
using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Npgsql;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.GameHost.Realtime;
using Platform.Core.Time;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Md5;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.TaiXiu.Md5;

/// <summary>
/// Tài Xỉu MD5 (2100) in the game host of a generation-B portal (docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md; the lead's M3b, 2026-12-14): the
/// family's parts — the round as this host reads it, the bet writer, the round driver, the narrator — over this game's own store
/// (<see cref="TaiXiuMd5RoundStore"/>), chat room and numbers, each registered under 2100 and NONE without a key, as Aviator's versions
/// (AviatorHosting): Tài Xỉu 100's unkeyed parts (<see cref="TaiXiuServiceCollectionExtensions.AddTaiXiu"/>) are never handed this game's,
/// nor this game's theirs. What the two share is Tài Xỉu 100's to register: the switches' store and the dice source (the driver's roll,
/// which this game's store does not use: its result was drawn at the open). No bots betting, no crowd pool: its virtual table
/// (<see cref="TaiXiuMd5VirtualTable"/>, Phiếu B M2) shows crowd names betting and chatting, and those that won on the lobby's ticker
/// beside the people (Phiếu A F4, way B) — display only, no money, no bet row — under
/// <c>TaiXiu:Md5:Bots:Enabled</c>; its parts are registered whatever the switch says, and do nothing while it is off. Registered by the
/// generation-B dialect alone (<see cref="Realtime.Dialects.SocketDialects"/>): Sunwin's host has no 2100.
/// </summary>
internal static class TaiXiuMd5Hosting
{
    /// <summary>
    /// Reads <see cref="TaiXiuMd5Options"/> NOW: a host with an invalid setting dies at startup. Its hosted services are registered as
    /// <see cref="IHostedService"/> each, not by AddHostedService — that takes one hosted service per implementation type, and Tài Xỉu 100's
    /// view, writer, driver and narrator are of the same types. Its driver is a drain participant: it hands the round over when the host stops.
    /// </summary>
    public static IServiceCollection AddTaiXiuMd5(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        const short game = TaiXiuMd5Game.GameId;
        var options = TaiXiuMd5Options.FromConfiguration(configuration);
        var bots = TaiXiuMd5BotOptions.From(configuration);
        return services
            .AddCrowdTimeline()
            .AddVirtualTablesShown()
            .AddKeyedSingleton(game, options)
            .AddKeyedSingleton(game, bots)
            .AddKeyedSingleton(game, (provider, _) => new TaiXiuMd5Crowd(
                bots,
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<IBotKnobs>()))
            .AddKeyedSingleton(game, (provider, _) =>
            {
                // One room: what its guests show of the round on the table, for the admin page.
                var table = new TaiXiuMd5VirtualTable(provider.GetRequiredKeyedService<TaiXiuMd5Crowd>(game));
                var view = provider.GetRequiredKeyedService<TaiXiuRoundView>(game);
                provider.GetRequiredService<VirtualTablesShown>().Track(game, "", () => view.Current is { } round ? table.ForAdmin(round, view.Since(round.OpensAt)) : null);
                return table;
            })
            .AddSingleton<IHostedService>(provider => new TaiXiuMd5CrowdRoster(
                provider.GetRequiredKeyedService<TaiXiuMd5Crowd>(game),
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<TaiXiuMd5CrowdRoster>>()))
            .AddSingleton<IHostedService>(provider => new TaiXiuMd5GuestChatter(
                provider.GetRequiredKeyedService<TaiXiuMd5Crowd>(game),
                provider.GetRequiredKeyedService<TaiXiuMd5VirtualTable>(game),
                bots,
                provider.GetRequiredKeyedService<RoundDriver>(game),
                provider.GetRequiredKeyedService<TaiXiuRoundView>(game),
                provider.GetRequiredKeyedService<TaiXiuNarrator>(game),
                provider.GetRequiredKeyedService<ITaiXiuChat>(game),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<TaiXiuMd5GuestChatter>>()))
            .AddKeyedSingleton(game, (provider, _) => new TaiXiuMetrics(provider.GetRequiredService<IMeterFactory>(), game))
            .AddKeyedSingleton(game, (provider, _) => new TaiXiuMd5RoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                game,
                options.Limits,
                provider.GetService<IConfiguration>()))
            .AddKeyedSingleton<ITaiXiuChat>(game, (provider, _) => new TaiXiuChatStore(provider.GetRequiredService<NpgsqlDataSource>(), game))
            .AddKeyedSingleton(game, (provider, _) => new TaiXiuRoundView(
                provider.GetRequiredKeyedService<TaiXiuMd5RoundStore>(game),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<TaiXiuRoundView>>()))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<TaiXiuRoundView>(game))
            .AddKeyedSingleton(game, (provider, _) => new BetWriter(
                provider.GetRequiredKeyedService<TaiXiuMd5RoundStore>(game),
                provider.GetRequiredKeyedService<TaiXiuRoundView>(game),
                provider.GetRequiredService<RetryJitter>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredKeyedService<TaiXiuMetrics>(game),
                provider.GetRequiredService<ILogger<BetWriter>>())
            {
                // The narrator learns a bet where its batch's outcome is handed out, as Tài Xỉu 100's.
                Taken = provider.GetRequiredKeyedService<TaiXiuNarrator>(game).BetTaken,
            })
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<BetWriter>(game))
            .AddKeyedSingleton(game, (provider, _) => new RoundDriver(
                provider.GetRequiredKeyedService<TaiXiuMd5RoundStore>(game),
                provider.GetRequiredService<IGameSwitches>(),
                options.Rounds,
                provider.GetRequiredService<IDieSource>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredKeyedService<TaiXiuMetrics>(game),
                provider.GetRequiredService<ILogger<RoundDriver>>()))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<RoundDriver>(game))
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredKeyedService<RoundDriver>(game))
            .AddKeyedSingleton(game, (provider, _) => new WakePump(provider.GetRequiredService<TimeProvider>()))
            .AddKeyedSingleton(game, (provider, _) => new TaiXiuNarrator(
                game,
                provider.GetRequiredKeyedService<TaiXiuRoundView>(game),
                provider.GetRequiredKeyedService<TaiXiuMd5RoundStore>(game),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredKeyedService<ITaiXiuChat>(game),
                TaiXiuMd5SimmsJsonWire.Instance,
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<RetryJitter>(),
                provider.GetRequiredKeyedService<WakePump>(game),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredKeyedService<TaiXiuMetrics>(game),
                provider.GetRequiredService<ILogger<TaiXiuNarrator>>(),
                provider.GetRequiredKeyedService<TaiXiuMd5RoundStore>(game),
                // The lobby's ticker (cmd 10): the settled round's bets, as Tài Xỉu 100's reads its own (one reader, the game's id) — the
                // people's: no bot bets here and no crowd chunk. The virtual table's winning guests join them from its plan (guests, below):
                // they have no bet to read.
                winners: new TaiXiuRoundWinners(provider.GetRequiredService<NpgsqlDataSource>(), game),
                guests: provider.GetRequiredKeyedService<TaiXiuMd5VirtualTable>(game)))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<TaiXiuNarrator>(game))
            .AddSingleton(provider =>
            {
                var store = provider.GetRequiredKeyedService<TaiXiuMd5RoundStore>(game);
                var view = provider.GetRequiredKeyedService<TaiXiuRoundView>(game);
                var narrator = provider.GetRequiredKeyedService<TaiXiuNarrator>(game);
                var database = provider.GetRequiredService<DatabaseWork>();
                var wire = TaiXiuMd5SimmsJsonWire.Instance;
                return new TaiXiuMd5Commands(
                    new TaiXiuBetCommand(view, provider.GetRequiredKeyedService<BetWriter>(game), narrator, wire, new TaiXiuMd5Bets(store, database)),
                    new TaiXiuSubscribeCommand(narrator, wire),
                    new TaiXiuUnsubscribeCommand(wire),
                    new TaiXiuMd5SessionDetailCommand(store, database, view, provider.GetRequiredKeyedService<TaiXiuMd5VirtualTable>(game)),
                    new TaiXiuChatCommand(provider.GetRequiredKeyedService<ITaiXiuChat>(game), database, wire),
                    new TaiXiuClassicJackpotHistoryCommand(store, database, wire, provider.GetRequiredService<BusinessCalendar>()),
                    new TaiXiuLobbyFollower(narrator));
            });
    }
}
