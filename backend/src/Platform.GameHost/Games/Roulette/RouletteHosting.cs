using Games.Roulette;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Roulette;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Roulette;

/// <summary>
/// Roulette 3D in the game host (docs/THIET-KE-ROULETTE.md §3.1): its store, the round driver (a drain participant), the bet writer, the table and its narrator, the virtual table and its guests' chat (§4.14,
/// <see cref="RouletteBotOptions"/>, read NOW: a host with an invalid Roulette:Bots setting dies at startup), and the game on the host's cc30 socket (<see cref="RouletteGame"/>; the socket itself is
/// <see cref="Cc30Hosting"/>'s, added after every cc30 game). Requires the realtime services and the shared pieces it registers when they are not there (the switches, the cc30 clock, the crowd names' split —
/// <see cref="CrowdUses"/>, read from the same configuration whoever registers it first).
/// </summary>
internal static class RouletteHosting
{
    public static IServiceCollection AddRoulette(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        services.AddCrowdTimeline();
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));
        services.TryAddSingleton(provider => new RouletteHistoryStore(
            provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<RouletteOptions>().GameId));
        return services
            .AddSingleton(RouletteOptions.ThreeD)
            .AddSingleton(RouletteBotOptions.FromConfiguration(configuration))
            .AddSingleton<RouletteMetrics>()
            .AddSingleton<IRouletteRoundStore>(provider => new RouletteRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<RouletteOptions>().GameId,
                configuration))
            .AddCc30Clock()
            .AddSingleton(provider => new RouletteRoom(
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredService<RouletteOptions>().GameId,
                provider.GetService<BotChatTails>(),
                provider.GetService<IBotKnobs>()))
            .AddSingleton<RouletteCrowd>()
            .AddSingleton<RouletteVirtualTable>()
            .AddSingleton<RouletteBotChatter>()
            // The game's jackpot (model A, LAB ONLY): on only with its switch on AND public sign-up explicitly closed.
            .AddSingleton(provider => new RouletteJackpot(
                provider.GetRequiredService<RouletteOptions>().GameId,
                JackpotSwitch.Asked(configuration, provider.GetRequiredService<RouletteOptions>().GameId),
                JackpotSwitch.Read(configuration, provider.GetRequiredService<RouletteOptions>().GameId),
                provider.GetRequiredService<JackpotStore>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<RouletteVirtualTable>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<RouletteJackpot>>()))
            .AddSingleton<RouletteDriver>()
            .AddHostedService(provider => provider.GetRequiredService<RouletteDriver>())
            // Before the cc30 sockets' (AddCc30): the round is handed over first, then the sockets are told to go.
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<RouletteDriver>())
            .AddSingleton<RouletteBetWriter>()
            .AddHostedService(provider => provider.GetRequiredService<RouletteBetWriter>())
            .AddSingleton<RouletteNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<RouletteNarrator>())
            .AddSingleton(provider => new RouletteServices(
                provider.GetRequiredService<IRouletteRoundStore>(),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<RouletteRoom>(),
                provider.GetRequiredService<RouletteNarrator>(),
                provider.GetRequiredService<RouletteBetWriter>(),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredService<RouletteOptions>(),
                provider.GetRequiredService<TimeProvider>()))
            .AddSingleton<ICc30Game, RouletteGame>();
    }
}
