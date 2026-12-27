using Games.Sicbo;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Infrastructure.Ledger;
using Platform.Protocol.Sicbo.Super;

namespace Platform.GameHost.Games.Sicbo.Super;

/// <summary>
/// Sicbo Super (3407, the generation-B clients' <c>ktek_rng_3932</c>; docs/cong/go88/HOP-DONG-SICBO-SUPER.md) in the game host,
/// every part of it KEYED under 3407. Tài Phú (407) runs in the same process and its parts are registered by type
/// (<see cref="SicboHosting"/>), so none of Super's may be: a second <see cref="SicboRoom"/>, <see cref="SicboBetWriter"/> or
/// <see cref="SicboDriver"/> of the same type would replace it. Dragon (2407) is keyed under its own id, so the three stand
/// side by side. What Super brings of its own:
/// <list type="bullet">
/// <item>its version's values (<see cref="SicboVariants.Super"/>) and a round store under 3407 — the family's tables, keyed by
///   <c>game_id</c>, so a round of 2407 is never read or settled as one of 407;</item>
/// <item>its own table (<see cref="SicboRoom"/> under service "3932" and table id <c>3932000001</c>: ONE public table, for
///   this bundle has no table lobby), its round driver and its bet writer — the family's classes with Super's values;</item>
/// <item>Tụ Phú Quý: its variant draws raised gates at every close (<see cref="SicboVariant.RichGates"/>), the store writes
///   them in the close's own transaction, and the narrator tells them only on the player frames;</item>
/// <item>its narrator and game, which speak the SHORT-name wire with this bundle's plural field names
///   (<see cref="SicboSuperNarrator"/>, <see cref="SicboSuperGame"/>).</item>
/// </list>
/// Its virtual table, its guests' chat and its virtual top winners are switched apart from Tài Phú's
/// (<see cref="SicboBotOptions.SuperSection"/>, compose's <c>Sicbo__Super__Bots__Enabled</c>): off unless set. While 3407's
/// game switch is closed — as V1009 brought it in — the driver opens no round and every join is answered 0099.
/// Requires the realtime services (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>).
/// </summary>
internal static class SicboSuperHosting
{
    /// <summary>The version Super's parts are keyed by and play: 3407.</summary>
    public const short GameId = SicboVariants.SuperGameId;

    public static IServiceCollection AddSicboSuper(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // Tài Xỉu registers the one store of the switches; this version's driver and narrator read the same.
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        services.TryAddSingleton<BotFund>();
        services.TryAddSingleton<SicboMetrics>();
        services.TryAddSingleton<IRandomSource, CryptoRandomSource>();
        services.AddCrowdTimeline();
        services.AddBotChatTails();
        services.AddCc30Clock();

        // Read NOW: a host with an invalid Sicbo:Super:Bots setting dies at startup, as Tài Phú's does.
        var bots = SicboBotOptions.FromConfiguration(configuration, SicboBotOptions.SuperSection);

        // Every hosted service by AddSingleton<IHostedService>, never AddHostedService (TryAddEnumerable takes one hosted service
        // a type: Tài Phú's driver, writer and narrator are already registered under theirs).
        return services
            .AddKeyedSingleton(GameId, SicboVariants.Super)
            .AddKeyedSingleton(GameId, bots)
            .AddKeyedSingleton<ISicboRoundStore>(GameId, (provider, _) => new SicboRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                GameId,
                configuration))
            .AddKeyedSingleton(GameId, (provider, _) => new SicboRoom(
                provider.GetRequiredService<Cc30Clock>(),
                GameId,
                SicboSuperWire.ServiceId,
                SicboSuperWire.TableId,
                provider.GetService<BotChatTails>(),
                provider.GetService<IBotKnobs>()))
            .AddKeyedSingleton(GameId, (provider, _) => new SicboCrowd(
                GameId,
                provider.GetRequiredKeyedService<SicboBotOptions>(GameId),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetService<IBotKnobs>()))
            .AddKeyedSingleton(GameId, (provider, _) => new SicboVirtualTable(
                provider.GetRequiredKeyedService<SicboCrowd>(GameId),
                provider.GetRequiredKeyedService<SicboRoom>(GameId)))
            .AddKeyedSingleton(GameId, (provider, _) => new SicboBotChatter(
                provider.GetRequiredKeyedService<SicboRoom>(GameId),
                provider.GetRequiredKeyedService<SicboBotOptions>(GameId),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<SicboBotChatter>>(),
                provider.GetService<IBotKnobs>()))
            .AddKeyedSingleton(GameId, (provider, _) => new SicboDriver(
                provider.GetRequiredKeyedService<ISicboRoundStore>(GameId),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredKeyedService<SicboVariant>(GameId),
                provider.GetRequiredService<IRandomSource>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<SicboMetrics>(),
                provider.GetRequiredService<ILogger<SicboDriver>>()))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<SicboDriver>(GameId))
            // Before the cc30 sockets' (AddCc30): the round is handed over first, then the sockets are told to go.
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredKeyedService<SicboDriver>(GameId))
            .AddKeyedSingleton(GameId, (provider, _) => new SicboBetWriter(
                provider.GetRequiredKeyedService<ISicboRoundStore>(GameId),
                provider.GetRequiredKeyedService<SicboVariant>(GameId),
                provider.GetRequiredService<RetryJitter>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<SicboMetrics>(),
                provider.GetRequiredService<ILogger<SicboBetWriter>>()))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<SicboBetWriter>(GameId))
            .AddSingleton(provider => new SicboSuperNarrator(
                provider.GetRequiredKeyedService<ISicboRoundStore>(GameId),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredKeyedService<SicboRoom>(GameId),
                provider.GetRequiredKeyedService<SicboCrowd>(GameId),
                provider.GetRequiredKeyedService<SicboVirtualTable>(GameId),
                provider.GetRequiredKeyedService<SicboBotChatter>(GameId),
                provider.GetRequiredService<Cc30Sockets>(),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredKeyedService<SicboVariant>(GameId),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<SicboSuperNarrator>>()))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredService<SicboSuperNarrator>())
            .AddSingleton(provider => new SicboSuperServices(
                provider.GetRequiredKeyedService<ISicboRoundStore>(GameId),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredKeyedService<SicboRoom>(GameId),
                provider.GetRequiredService<SicboSuperNarrator>(),
                provider.GetRequiredKeyedService<SicboBetWriter>(GameId),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredKeyedService<SicboVariant>(GameId),
                provider.GetRequiredService<TimeProvider>()))
            .AddSingleton<ICc30Game, SicboSuperGame>()
            .AddSicboSuperRest();
    }
}
