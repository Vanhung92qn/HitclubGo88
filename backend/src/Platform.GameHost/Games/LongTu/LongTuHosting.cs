using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LongTu;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.LongTu;

/// <summary>
/// Long Tu (612) in the game host of a generation-B portal (docs/cong/go88/HOP-DONG-LONG-TU.md): its round store, the round driver (a drain
/// participant: it hands the round over when the host stops), the round view every host reads, the table's figures (the one place its crowd
/// is read, §6.3), the narrator that tells the minigame zones, and its commands on <c>longTuPlugin</c> (declared by the dialect:
/// ZoneCommands.ForGenerationB). Registered by the portal's games alone (<see cref="Realtime.Dialects.SocketDialects"/>): Sunwin's host has
/// no 612. The game's switch (game-switch 612, closed by V940) decides whether rounds open. The game has no jackpot (contract §8).
/// </summary>
internal static class LongTuHosting
{
    public static IServiceCollection AddLongTu(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        return services
            .AddSingleton<LongTuMetrics>()
            .AddSingleton<ILongTuRoundStore>(provider => new LongTuRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                configuration,
                provider.GetService<ILogger<LongTuRoundStore>>()))
            .AddSingleton<LongTuDriver>()
            .AddHostedService(provider => provider.GetRequiredService<LongTuDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<LongTuDriver>())
            // The view before the narrator: a hosted service starts in the order it is added.
            .AddSingleton<LongTuRoundView>()
            .AddHostedService(provider => provider.GetRequiredService<LongTuRoundView>())
            .AddSingleton<ILongTuTableFigures, LongTuRealTableFigures>()
            .AddSingleton<LongTuNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<LongTuNarrator>())
            .AddSingleton<LongTuBets>()
            .AddSingleton<LongTuSubscribeCommand>()
            .AddSingleton<LongTuUnsubscribeCommand>()
            .AddSingleton<LongTuBetCommand>()
            .AddSingleton<LongTuChatCommand>()
            .AddSingleton<LongTuPlayersCommand>()
            .AddSingleton<LongTuCommands>();
    }
}
