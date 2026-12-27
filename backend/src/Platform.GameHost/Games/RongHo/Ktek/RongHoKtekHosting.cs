using Games.RongHo;
using Games.RongHo.Ktek;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.RongHo;
using Platform.Infrastructure.Ledger;
using Platform.Protocol.RongHo.Ktek;

namespace Platform.GameHost.Games.RongHo.Ktek;

/// <summary>
/// Rồng Hổ Ktek (2507, the generation-B clients' <c>ktek_rng_3919</c>; docs/cong/go88/HOP-DONG-RONG-HO-3919.md) in the game host,
/// every part of it KEYED under 2507. The family's other version that runs here — Rồng Hổ Live (320) — is on the shared Live money
/// layer and registers none of these types; a third version on the family's own tables would, so nothing of this one is registered by
/// type alone (CLAUDE.md §2, the family/version split; <see cref="SicboDragonHosting"/> keyed Dragon's for the same reason). What it
/// brings of its own:
/// <list type="bullet">
/// <item>its version's values (<see cref="RongHoKtekVariant"/>) and a round store under 2507 with ITS board
///   (<see cref="RongHoKtekBoard"/>) — the family's tables, keyed by <c>game_id</c>, so a round of 2507 is never settled under another
///   version's paytable;</item>
/// <item>its own table (<see cref="RongHoKtekRoom"/> under service "3919" and table id <c>3919-1</c>, contract §2: ONE public table of
///   five seats with a crowd behind them), the family's round driver with this version's deal
///   (<see cref="RongHoKtekDeal"/>: the cards and the MD5 commitment) and the family's bet writer;</item>
/// <item>its narrator and its game, which speak the short-name cc30 wire (<see cref="RongHoKtekNarrator"/>,
///   <see cref="RongHoKtekGame"/>).</item>
/// </list>
/// Its virtual table, its guests' chat and its virtual top winners are switched on their own
/// (<see cref="RongHoKtekBotOptions"/>, compose's <c>RongHo__Ktek__Bots__Enabled</c>): off unless set, and read NOW so a host with an
/// invalid setting dies at startup. While 2507's game switch is closed — as V1075 brought it in — the driver opens no round and every
/// join is answered 0099. Requires the realtime services (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>).
/// </summary>
internal static class RongHoKtekHosting
{
    /// <summary>The version this host's parts are keyed by and play: 2507.</summary>
    public const short GameId = RongHoKtekVariant.GameId;

    public static IServiceCollection AddRongHoKtek(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // Whoever of the host's games is composed first registers these; the rest read the same.
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        services.TryAddSingleton<BotFund>();
        // The family's instruments once a host; each version's own RongHoMetrics tags them with its game.
        services.TryAddSingleton<RongHoInstruments>();
        services.TryAddSingleton<IRandomSource, CryptoRandomSource>();
        services.AddCrowdTimeline();
        services.AddBotChatTails();
        services.AddCc30Clock();

        // Read NOW: a host with an invalid RongHo:Ktek:Bots setting dies at startup, as Sicbo Dragon's does.
        var bots = RongHoKtekBotOptions.FromConfiguration(configuration);

        // Every hosted service by AddSingleton<IHostedService>, never AddHostedService (TryAddEnumerable takes one hosted service a
        // type, and the family's driver and writer may one day run for a second version in the same process).
        return services
            .AddKeyedSingleton(GameId, new RongHoOptions(
                GameId, RongHoKtekVariant.Schedule, RongHoKtekVariant.MinimumStake, RongHoKtekVariant.Limits))
            .AddKeyedSingleton(GameId, bots)
            .AddKeyedSingleton(GameId, (provider, _) => new RongHoMetrics(provider.GetRequiredService<RongHoInstruments>(), GameId))
            .AddKeyedSingleton<IRongHoRoundStore>(GameId, (provider, _) => new RongHoRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                GameId,
                RongHoKtekBoard.Instance,
                configuration))
            .AddKeyedSingleton(GameId, (provider, _) => new RongHoKtekRoom(
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetService<BotChatTails>(),
                provider.GetService<IBotKnobs>()))
            .AddKeyedSingleton(GameId, (provider, _) => new RongHoKtekCrowd(
                provider.GetRequiredKeyedService<RongHoOptions>(GameId),
                provider.GetRequiredKeyedService<RongHoKtekBotOptions>(GameId),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetService<IBotKnobs>()))
            .AddKeyedSingleton(GameId, (provider, _) => new RongHoKtekVirtualTable(
                provider.GetRequiredKeyedService<RongHoKtekCrowd>(GameId),
                provider.GetRequiredKeyedService<RongHoKtekRoom>(GameId),
                provider.GetRequiredKeyedService<RongHoOptions>(GameId)))
            .AddKeyedSingleton(GameId, (provider, _) => new RongHoKtekBotChatter(
                provider.GetRequiredKeyedService<RongHoKtekRoom>(GameId),
                provider.GetRequiredKeyedService<RongHoKtekBotOptions>(GameId),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<RongHoKtekBotChatter>>(),
                provider.GetService<IBotKnobs>()))
            .AddKeyedSingleton(GameId, (provider, _) => new RongHoDriver(
                provider.GetRequiredKeyedService<IRongHoRoundStore>(GameId),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredKeyedService<RongHoOptions>(GameId),
                RongHoKtekDeal.Instance,
                provider.GetRequiredService<IRandomSource>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredKeyedService<RongHoMetrics>(GameId),
                provider.GetRequiredService<ILogger<RongHoDriver>>()))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<RongHoDriver>(GameId))
            // Before the cc30 sockets' (AddCc30): the round is handed over first, then the sockets are told to go.
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredKeyedService<RongHoDriver>(GameId))
            .AddKeyedSingleton(GameId, (provider, _) => new RongHoBetWriter(
                provider.GetRequiredKeyedService<IRongHoRoundStore>(GameId),
                provider.GetRequiredKeyedService<RongHoOptions>(GameId),
                provider.GetRequiredService<RetryJitter>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredKeyedService<RongHoMetrics>(GameId),
                provider.GetRequiredService<ILogger<RongHoBetWriter>>()))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<RongHoBetWriter>(GameId))
            // The history store and the virtual top the narrator and the REST calls share.
            .AddRongHoKtekRest()
            .AddSingleton(provider => new RongHoKtekNarrator(
                provider.GetRequiredKeyedService<IRongHoRoundStore>(GameId),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredKeyedService<RongHoKtekRoom>(GameId),
                provider.GetRequiredKeyedService<RongHoKtekCrowd>(GameId),
                provider.GetRequiredKeyedService<RongHoKtekVirtualTable>(GameId),
                provider.GetRequiredKeyedService<RongHoKtekBotChatter>(GameId),
                provider.GetRequiredKeyedService<RongHoHistoryStore>(GameId),
                provider.GetRequiredService<Cc30Sockets>(),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredKeyedService<RongHoOptions>(GameId),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<RongHoKtekNarrator>>()))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredService<RongHoKtekNarrator>())
            .AddSingleton(provider => new RongHoKtekServices(
                provider.GetRequiredKeyedService<IRongHoRoundStore>(GameId),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredKeyedService<RongHoKtekRoom>(GameId),
                provider.GetRequiredService<RongHoKtekNarrator>(),
                provider.GetRequiredKeyedService<RongHoBetWriter>(GameId),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredKeyedService<RongHoOptions>(GameId),
                provider.GetRequiredService<TimeProvider>()))
            .AddSingleton<ICc30Game, RongHoKtekGame>();
    }
}
