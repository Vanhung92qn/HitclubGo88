using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.HacHong;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.HacHong;

/// <summary>
/// Hắc Hồng (610) in the game host of a generation-B portal (docs/cong/go88/HOP-DONG-HAC-HONG.md): its round store, the round driver (a
/// drain participant: it hands the round over when the host stops), the round view every host reads, the table's figures (the one place
/// its crowd is read, §6.3), the narrator that tells the minigame zones, and its commands on <c>redBlackPlugin</c> (declared by the
/// dialect: ZoneCommands.ForGenerationB). Registered by the portal's games alone (<see cref="Realtime.Dialects.SocketDialects"/>):
/// Sunwin's host has no 610. The game's switch (game-switch 610, closed by V920) decides whether rounds open; its jackpot runs only with
/// <c>Jackpot:Games:610:Enabled</c> (<see cref="JackpotSwitch"/>).
/// </summary>
internal static class HacHongHosting
{
    public static IServiceCollection AddHacHong(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));
        return services
            .AddSingleton<HacHongMetrics>()
            .AddSingleton<IHacHongRoundStore>(provider => new HacHongRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                configuration,
                provider.GetService<ILogger<HacHongRoundStore>>()))
            .AddSingleton<HacHongDriver>()
            .AddHostedService(provider => provider.GetRequiredService<HacHongDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<HacHongDriver>())
            // The view before the narrator: a hosted service starts in the order it is added.
            .AddSingleton<HacHongRoundView>()
            .AddHostedService(provider => provider.GetRequiredService<HacHongRoundView>())
            .AddSingleton<IHacHongTableFigures, HacHongRealTableFigures>()
            .AddSingleton<HacHongNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<HacHongNarrator>())
            .AddSingleton<HacHongBets>()
            .AddSingleton<HacHongSubscribeCommand>()
            .AddSingleton<HacHongUnsubscribeCommand>()
            .AddSingleton<HacHongBetCommand>()
            .AddSingleton<HacHongRebetCommand>()
            .AddSingleton<HacHongChatCommand>()
            .AddSingleton<HacHongJackpotHistoryCommand>()
            .AddSingleton<HacHongPlayersCommand>()
            .AddSingleton<HacHongCommands>();
    }
}
