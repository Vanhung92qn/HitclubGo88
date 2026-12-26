using Games.Plinko;
using Npgsql;
using Platform.Infrastructure.Games.Plinko;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.Plinko;

/// <summary>
/// Plinko (608) in the game host of a generation-B portal (docs/cong/go88/HOP-DONG-PLINKO.md): no round driver and no lease — a spin is
/// the whole of a round, settled as it is taken — so only the store, the jackpots' reader and the three minigame commands. Registered by
/// the generation-B dialect alone, with the portal's games (<see cref="Realtime.Dialects.SocketDialects"/>): Sunwin's host has no 608.
/// The game's switch (game-switch 608, closed by V890) decides whether a spin is taken.
/// </summary>
internal static class PlinkoHosting
{
    public static IServiceCollection AddPlinko(this IServiceCollection services) =>
        services
            .AddSingleton(provider => new PlinkoSpinStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                new CryptoRandomSource(),
                provider.GetRequiredService<IConfiguration>()))
            .AddSingleton(provider => new PlinkoPoolReader(provider.GetRequiredService<NpgsqlDataSource>()))
            .AddSingleton<PlinkoSubscribeCommand>()
            .AddSingleton<PlinkoSpinCommand>()
            .AddSingleton<PlinkoTryCommand>()
            .AddSingleton<PlinkoCommands>();
}
