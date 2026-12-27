using Games.Baccarat;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Infrastructure.Ledger;
using Platform.Protocol.Baccarat;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Baccarat;

/// <summary>
/// Baccarat Kim Tài in the game host (docs/THIET-KE-BACCARAT.md §3): its store, the round driver (a drain participant), the
/// bet writer, the table and its narrator, the virtual table and its guests' chat (§4.12, <see cref="BaccaratBotOptions"/>,
/// read NOW: a host with an invalid Baccarat:Bots setting dies at startup), and the game on the host's cc30 socket
/// (<see cref="BaccaratGame"/>; the socket itself is <see cref="Cc30Hosting"/>'s, added after every cc30 game). Requires the
/// realtime services and Sicbo's shared pieces it registers when it is not there (the switches, the random source, the cc30
/// clock, the crowd names' split — <see cref="CrowdUses"/>, read from the same configuration whoever registers it first).
/// </summary>
internal static class BaccaratHosting
{
    public static IServiceCollection AddBaccarat(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        services.TryAddSingleton<IRandomSource, CryptoRandomSource>();
        services.AddCrowdTimeline();
        services.TryAddSingleton(provider => new BaccaratHistoryStore(
            provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<BaccaratOptions>().GameId));

        // The family's meter is ONE for every version in the host (a second would publish the same instrument twice):
        // Baccarat Classic registers it the same way, and whichever composes first wins.
        services.TryAddSingleton<BaccaratMetrics>();
        return services
            .AddSingleton(BaccaratOptions.KimTai)
            .AddSingleton(BaccaratBotOptions.FromConfiguration(configuration))
            .AddSingleton<IBaccaratRoundStore>(provider => new BaccaratRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<BaccaratOptions>().GameId,
                configuration))
            .AddCc30Clock()
            .AddSingleton(provider => new BaccaratRoom(
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredService<BaccaratOptions>().GameId,
                BaccaratWire.ServiceId,
                BaccaratWire.TableId,
                BaccaratWire.SeatCount,
                provider.GetService<BotChatTails>(),
                provider.GetService<IBotKnobs>()))
            .AddSingleton<BaccaratCrowd>()
            .AddSingleton<BaccaratVirtualTable>()
            .AddSingleton<BaccaratBotChatter>()
            .AddSingleton<BaccaratDriver>()
            .AddHostedService(provider => provider.GetRequiredService<BaccaratDriver>())
            // Before the cc30 sockets' (AddCc30): the round is handed over first, then the sockets are told to go.
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<BaccaratDriver>())
            .AddSingleton<BaccaratBetWriter>()
            .AddHostedService(provider => provider.GetRequiredService<BaccaratBetWriter>())
            .AddSingleton<BaccaratNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<BaccaratNarrator>())
            .AddSingleton(provider => new BaccaratServices(
                provider.GetRequiredService<IBaccaratRoundStore>(),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<BaccaratRoom>(),
                provider.GetRequiredService<BaccaratNarrator>(),
                provider.GetRequiredService<BaccaratBetWriter>(),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredService<BaccaratOptions>(),
                provider.GetRequiredService<TimeProvider>()))
            .AddSingleton<ICc30Game, BaccaratGame>();
    }
}
