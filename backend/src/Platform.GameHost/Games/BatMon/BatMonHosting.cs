using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.BatMon;

/// <summary>
/// Bát Môn (601) in the game host of a generation-B portal (docs/cong/go88/HOP-DONG-BAT-MON.md): its round store, the round driver (a drain
/// participant: it hands the round over when the host stops), the round view every host reads, the narrator that tells the minigame zones,
/// and its commands on <c>eightGatesPlugin</c> (declared by the dialect: ZoneCommands.ForGenerationB). Registered by the portal's games alone
/// (<see cref="Realtime.Dialects.SocketDialects"/>): Sunwin's host has no 601. The game's switch (game-switch 601, closed by V750) decides
/// whether rounds open; its jackpot runs only with <c>Jackpot:Games:601:Enabled</c> (<see cref="JackpotSwitch"/>).
/// </summary>
internal static class BatMonHosting
{
    public static IServiceCollection AddBatMon(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));
        return services
            .AddSingleton<BatMonMetrics>()
            .AddSingleton<IBatMonRoundStore>(provider => new BatMonRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                configuration,
                provider.GetService<ILogger<BatMonRoundStore>>()))
            .AddSingleton<BatMonDriver>()
            .AddHostedService(provider => provider.GetRequiredService<BatMonDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<BatMonDriver>())
            // The view before the narrator: a hosted service starts in the order it is added.
            .AddSingleton<BatMonRoundView>()
            .AddHostedService(provider => provider.GetRequiredService<BatMonRoundView>())
            .AddSingleton<BatMonNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<BatMonNarrator>())
            .AddSingleton<BatMonBets>()
            .AddSingleton<BatMonSubscribeCommand>()
            .AddSingleton<BatMonUnsubscribeCommand>()
            .AddSingleton<BatMonBetCommand>()
            .AddSingleton<BatMonRebetCommand>()
            .AddSingleton<BatMonChatCommand>()
            .AddSingleton<BatMonJackpotHistoryCommand>()
            .AddSingleton<BatMonPlayersCommand>()
            .AddSingleton<BatMonCommands>();
    }
}
