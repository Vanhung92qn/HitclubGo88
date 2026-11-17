using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Keno;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Keno;

/// <summary>
/// Keno in the game host (docs/THIET-KE-KENO.md §3.1): its store, the round driver (a drain participant), the bet writer, the table and its
/// narrator, the virtual table and its guests' chat (§4.14, <see cref="KenoBotOptions"/>, read NOW: a host with an invalid Keno:Bots setting dies
/// at startup), and the game on the host's cc30 socket (<see cref="KenoGame"/>; the socket itself is <see cref="Cc30Hosting"/>'s, added after every
/// cc30 game). Requires the realtime services and the shared pieces it registers when they are not there (the switches, the cc30 clock, the crowd
/// names' split — <see cref="CrowdUses"/>, read from the same configuration whoever registers it first).
/// </summary>
internal static class KenoHosting
{
    public static IServiceCollection AddKeno(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        services.AddCrowdTimeline();
        services.TryAddSingleton(provider => new KenoHistoryStore(
            provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<KenoOptions>().GameId));
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));
        return services
            .AddSingleton(KenoOptions.Approved)
            .AddSingleton(KenoBotOptions.FromConfiguration(configuration))
            .AddSingleton<KenoMetrics>()
            .AddSingleton<IKenoRoundStore>(provider => new KenoRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<KenoOptions>().GameId,
                configuration))
            .AddCc30Clock()
            .AddSingleton(provider => new KenoRoom(
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredService<KenoOptions>().GameId,
                provider.GetService<BotChatTails>(),
                provider.GetService<IBotKnobs>()))
            .AddSingleton<KenoCrowd>()
            .AddSingleton<KenoVirtualTable>()
            .AddSingleton<KenoBotChatter>()
            // The game's jackpots JP6 / JP8 (model A version 2, LAB ONLY): on only with the GAME's switch on (Jackpot:Games:415:Enabled) AND public
            // sign-up explicitly closed; the pools are 4156 / 4158 (KenoJackpots).
            .AddSingleton(provider => new KenoJackpot(
                provider.GetRequiredService<KenoOptions>().GameId,
                JackpotSwitch.Asked(configuration, provider.GetRequiredService<KenoOptions>().GameId),
                JackpotSwitch.Read(configuration, provider.GetRequiredService<KenoOptions>().GameId),
                provider.GetRequiredService<JackpotStore>(),
                provider.GetRequiredService<KenoHistoryStore>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<KenoVirtualTable>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<KenoJackpot>>()))
            .AddSingleton<KenoDriver>()
            .AddHostedService(provider => provider.GetRequiredService<KenoDriver>())
            // Before the cc30 sockets' (AddCc30): the round is handed over first, then the sockets are told to go.
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<KenoDriver>())
            .AddSingleton<KenoBetWriter>()
            .AddHostedService(provider => provider.GetRequiredService<KenoBetWriter>())
            .AddSingleton<KenoNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<KenoNarrator>())
            .AddSingleton(provider => new KenoServices(
                provider.GetRequiredService<IKenoRoundStore>(),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<KenoRoom>(),
                provider.GetRequiredService<KenoNarrator>(),
                provider.GetRequiredService<KenoBetWriter>(),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredService<KenoOptions>(),
                provider.GetRequiredService<TimeProvider>()))
            .AddSingleton<ICc30Game, KenoGame>();
    }
}
