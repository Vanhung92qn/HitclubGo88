using Games.RussianRoulette;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.RussianRoulette;

/// <summary>
/// Russian Roulette (611) in the game host of a generation-B portal (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md): its round store, the round driver (a drain
/// participant: it hands the round over when the host stops), the round view every host reads, the table's figures (the one place its crowd
/// is read, §6.3 — <see cref="RussianRouletteVirtualTableFigures"/> around the real ones while its virtual table is on:
/// <see cref="RussianRouletteVirtualTable"/>, crowd names betting and chatting, display only, under <c>RussianRoulette:Bots:Enabled</c>; its
/// parts are registered whatever the switch says and do nothing while it is off), the narrator that tells the minigame zones, and its commands
/// on <c>roulettePlugin</c> (declared by the dialect:
/// ZoneCommands.ForGenerationB). Registered by the portal's games alone (<see cref="Realtime.Dialects.SocketDialects"/>): Sunwin's host has
/// no 611. The game's switch (game-switch 611, closed by V930) decides whether rounds open; its jackpot runs only with
/// <c>Jackpot:Games:611:Enabled</c> (<see cref="JackpotSwitch"/>).
/// </summary>
internal static class RussianRouletteHosting
{
    public static IServiceCollection AddRussianRoulette(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));
        var bots = RussianRouletteBotOptions.From(configuration);
        return services
            .AddCrowdTimeline()
            .AddVirtualTablesShown()
            .AddSingleton(bots)
            .AddSingleton(provider => new RussianRouletteCrowd(
                provider.GetRequiredService<RussianRouletteBotOptions>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<IBotKnobs>()))
            .AddSingleton<RussianRouletteVirtualTable>()
            .AddHostedService<RussianRouletteCrowdRoster>()
            .AddSingleton<RussianRouletteMetrics>()
            .AddSingleton<IRussianRouletteRoundStore>(provider => new RussianRouletteRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                configuration,
                provider.GetService<ILogger<RussianRouletteRoundStore>>()))
            .AddSingleton<RussianRouletteDriver>()
            .AddHostedService(provider => provider.GetRequiredService<RussianRouletteDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<RussianRouletteDriver>())
            // The view before the narrator: a hosted service starts in the order it is added.
            .AddSingleton<RussianRouletteRoundView>()
            .AddHostedService(provider => provider.GetRequiredService<RussianRouletteRoundView>())
            .AddSingleton<RussianRouletteRealTableFigures>()
            .AddSingleton<IRussianRouletteTableFigures>(provider => bots.Enabled
                ? new RussianRouletteVirtualTableFigures(
                    provider.GetRequiredService<RussianRouletteRealTableFigures>(),
                    provider.GetRequiredService<RussianRouletteVirtualTable>(),
                    provider.GetRequiredService<RussianRouletteRoundView>())
                : provider.GetRequiredService<RussianRouletteRealTableFigures>())
            .AddSingleton(provider =>
            {
                // One table, one room: what it shows, for the admin page.
                var view = provider.GetRequiredService<RussianRouletteRoundView>();
                var table = provider.GetRequiredService<RussianRouletteVirtualTable>();
                provider.GetRequiredService<VirtualTablesShown>().Track(
                    RussianRouletteGame.GameId,
                    string.Empty,
                    () => view.DatabaseNow is { } now ? table.ToldToAdmins(view.Current, now) : null);
                return ActivatorUtilities.CreateInstance<RussianRouletteNarrator>(provider);
            })
            .AddHostedService(provider => provider.GetRequiredService<RussianRouletteNarrator>())
            .AddHostedService<RussianRouletteGuestChatter>()
            .AddSingleton<RussianRouletteBets>()
            .AddSingleton<RussianRouletteSubscribeCommand>()
            .AddSingleton<RussianRouletteUnsubscribeCommand>()
            .AddSingleton<RussianRouletteBetCommand>()
            .AddSingleton<RussianRouletteRebetCommand>()
            .AddSingleton<RussianRouletteChatCommand>()
            .AddSingleton<RussianRouletteJackpotHistoryCommand>()
            .AddSingleton<RussianRoulettePlayersCommand>()
            .AddSingleton<RussianRouletteCommands>();
    }
}
