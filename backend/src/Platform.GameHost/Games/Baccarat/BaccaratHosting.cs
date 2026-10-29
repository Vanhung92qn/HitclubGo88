using Games.Baccarat;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.Baccarat;

/// <summary>
/// Baccarat Kim Tài in the game host (docs/THIET-KE-BACCARAT.md §3): its store, the round driver (a drain participant), the
/// bet writer, the table and its narrator, and the game on the host's cc30 socket (<see cref="BaccaratGame"/>; the socket
/// itself is <see cref="Cc30Hosting"/>'s, added after every cc30 game). Requires the realtime services and Sicbo's shared
/// pieces it registers when it is not there (the switches, the random source, the cc30 clock).
/// </summary>
internal static class BaccaratHosting
{
    public static IServiceCollection AddBaccarat(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        services.TryAddSingleton<IRandomSource, CryptoRandomSource>();
        return services
            .AddSingleton(BaccaratOptions.KimTai)
            .AddSingleton<BaccaratMetrics>()
            .AddSingleton<IBaccaratRoundStore>(provider => new BaccaratRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<BaccaratOptions>().GameId,
                configuration))
            .AddCc30Clock()
            .AddSingleton<BaccaratRoom>()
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
