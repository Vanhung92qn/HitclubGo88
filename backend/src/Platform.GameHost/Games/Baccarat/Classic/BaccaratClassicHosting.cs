using Games.Baccarat;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Ledger;
using Platform.Protocol.Baccarat.Classic;

namespace Platform.GameHost.Games.Baccarat.Classic;

/// <summary>
/// Baccarat Classic (2420, the generation-B clients' <c>ktek_rng_3997</c>; docs/cong/go88/HOP-DONG-BACCARAT-3997.md) in the
/// game host, every part of it KEYED under 2420. Kim Tài (420) runs in the same process and its parts are registered by type
/// (<see cref="BaccaratHosting"/>), so none of Classic's may be: a second <see cref="BaccaratRoom"/>,
/// <see cref="BaccaratBetWriter"/> or <see cref="BaccaratDriver"/> of the same type would replace it. What it brings of its
/// own:
/// <list type="bullet">
/// <item>its version's values (<see cref="BaccaratOptions.Classic"/>: its paytable and ONE deck,
///   <see cref="BaccaratVariants"/>) and a round store under 2420 — the family's tables, keyed by <c>game_id</c>, so a round
///   of 2420 is never read or settled as one of 420;</item>
/// <item>its own table (<see cref="BaccaratRoom"/> under service "3997" and table id <c>3997T000001</c>: ONE public table,
///   six seats), its round driver and its bet writer — the family's classes with Classic's values;</item>
/// <item>its narrator and game, which speak the long-key Ktek wire (<see cref="BaccaratClassicNarrator"/>,
///   <see cref="BaccaratClassicGame"/>).</item>
/// </list>
/// Its virtual table, its guests' chat and its virtual top winners are switched apart from Kim Tài's
/// (<see cref="BaccaratBotOptions.ClassicSection"/>, compose's <c>Baccarat__Classic__Bots__Enabled</c>): off unless set.
/// While 2420's game switch is closed — as V1040 brought it in — the driver opens no round and every join is answered 0099.
/// Requires the realtime services (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>).
/// </summary>
internal static class BaccaratClassicHosting
{
    /// <summary>The version Classic's parts are keyed by and play: 2420.</summary>
    public const short GameId = BaccaratVariants.ClassicGameId;

    public static IServiceCollection AddBaccaratClassic(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // Tài Xỉu registers the one store of the switches; this version's driver and narrator read the same.
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        services.TryAddSingleton<IRandomSource, CryptoRandomSource>();
        services.TryAddSingleton<BaccaratMetrics>();
        services.AddCrowdTimeline();
        services.AddBotChatTails();
        services.AddCc30Clock();

        // Read NOW: a host with an invalid Baccarat:Classic:Bots setting dies at startup, as Kim Tài's does.
        var bots = BaccaratBotOptions.FromConfiguration(configuration, BaccaratBotOptions.ClassicSection);

        // Every hosted service by AddSingleton<IHostedService>, never AddHostedService (TryAddEnumerable takes one hosted
        // service a type: Kim Tài's driver, writer and narrator are already registered under theirs).
        return services
            .AddKeyedSingleton(GameId, BaccaratOptions.Classic)
            .AddKeyedSingleton(GameId, bots)
            .AddKeyedSingleton<IBaccaratRoundStore>(GameId, (provider, _) => new BaccaratRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                GameId,
                configuration))
            .AddKeyedSingleton(GameId, (provider, _) => new BaccaratRoom(
                provider.GetRequiredService<Cc30Clock>(),
                GameId,
                BaccaratClassicWire.ServiceId,
                BaccaratClassicWire.TableId,
                BaccaratClassicWire.SeatCount,
                provider.GetService<BotChatTails>(),
                provider.GetService<IBotKnobs>()))
            .AddKeyedSingleton(GameId, (provider, _) => new BaccaratCrowd(
                provider.GetRequiredKeyedService<BaccaratOptions>(GameId),
                provider.GetRequiredKeyedService<BaccaratBotOptions>(GameId),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetService<IBotKnobs>()))
            .AddKeyedSingleton(GameId, (provider, _) => new BaccaratVirtualTable(
                provider.GetRequiredKeyedService<BaccaratCrowd>(GameId),
                provider.GetRequiredKeyedService<BaccaratRoom>(GameId),
                provider.GetRequiredKeyedService<BaccaratOptions>(GameId)))
            .AddKeyedSingleton(GameId, (provider, _) => new BaccaratBotChatter(
                provider.GetRequiredKeyedService<BaccaratRoom>(GameId),
                provider.GetRequiredKeyedService<BaccaratBotOptions>(GameId),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<BaccaratBotChatter>>(),
                provider.GetService<IBotKnobs>()))
            .AddKeyedSingleton(GameId, (provider, _) => new BaccaratDriver(
                provider.GetRequiredKeyedService<IBaccaratRoundStore>(GameId),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredKeyedService<BaccaratOptions>(GameId),
                provider.GetRequiredService<IRandomSource>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<BaccaratMetrics>(),
                provider.GetRequiredService<ILogger<BaccaratDriver>>()))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<BaccaratDriver>(GameId))
            // Before the cc30 sockets' (AddCc30): the round is handed over first, then the sockets are told to go.
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredKeyedService<BaccaratDriver>(GameId))
            .AddKeyedSingleton(GameId, (provider, _) => new BaccaratBetWriter(
                provider.GetRequiredKeyedService<IBaccaratRoundStore>(GameId),
                provider.GetRequiredKeyedService<BaccaratOptions>(GameId),
                provider.GetRequiredService<RetryJitter>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<BaccaratMetrics>(),
                provider.GetRequiredService<ILogger<BaccaratBetWriter>>()))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<BaccaratBetWriter>(GameId))
            .AddSingleton(provider => new BaccaratClassicNarrator(
                provider.GetRequiredKeyedService<IBaccaratRoundStore>(GameId),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredKeyedService<BaccaratRoom>(GameId),
                provider.GetRequiredKeyedService<BaccaratCrowd>(GameId),
                provider.GetRequiredKeyedService<BaccaratVirtualTable>(GameId),
                provider.GetRequiredKeyedService<BaccaratBotChatter>(GameId),
                provider.GetRequiredKeyedService<BaccaratHistoryStore>(GameId),
                provider.GetRequiredService<Cc30Sockets>(),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredKeyedService<BaccaratOptions>(GameId),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<BaccaratClassicNarrator>>()))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredService<BaccaratClassicNarrator>())
            .AddSingleton(provider => new BaccaratClassicServices(
                provider.GetRequiredKeyedService<IBaccaratRoundStore>(GameId),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredKeyedService<BaccaratRoom>(GameId),
                provider.GetRequiredService<BaccaratClassicNarrator>(),
                provider.GetRequiredKeyedService<BaccaratBetWriter>(GameId),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredKeyedService<BaccaratOptions>(GameId),
                provider.GetRequiredService<TimeProvider>()))
            .AddSingleton<ICc30Game, BaccaratClassicGame>()
            .AddBaccaratClassicRest();
    }
}
