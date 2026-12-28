using Games.TamHoa;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.TamHoa;

/// <summary>
/// Tam Hoa (602) in the game host of a generation-B portal (docs/cong/go88/HOP-DONG-TAM-HOA.md): its round store, the round driver (a drain
/// participant: it hands the round over when the host stops), the round view every host reads, the table's figures (the one place its crowd
/// is read, §6.3 — <see cref="TamHoaVirtualTableFigures"/> around the real ones while its virtual table is on:
/// <see cref="TamHoaVirtualTable"/>, crowd names betting and chatting, display only, under <c>TamHoa:Bots:Enabled</c>; its parts are
/// registered whatever the switch says and do nothing while it is off), the narrator that tells the minigame zones, and its commands on
/// <c>dynastyWheelPlugin</c> (declared by the dialect: ZoneCommands.ForGenerationB). Registered by the portal's games alone
/// (<see cref="Realtime.Dialects.SocketDialects"/>): Sunwin's host has no 602. The game's switch (game-switch 602, closed by V790) decides
/// whether rounds open; its jackpot runs only with <c>Jackpot:Games:602:Enabled</c> (<see cref="JackpotSwitch"/>).
/// </summary>
internal static class TamHoaHosting
{
    public static IServiceCollection AddTamHoa(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));
        var bots = TamHoaBotOptions.From(configuration);
        return services
            .AddCrowdTimeline()
            .AddVirtualTablesShown()
            .AddSingleton(bots)
            .AddSingleton(provider => new TamHoaCrowd(
                provider.GetRequiredService<TamHoaBotOptions>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<IBotKnobs>()))
            .AddSingleton<TamHoaVirtualTable>()
            .AddHostedService<TamHoaCrowdRoster>()
            .AddSingleton<TamHoaMetrics>()
            .AddSingleton<ITamHoaRoundStore>(provider => new TamHoaRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                configuration,
                provider.GetService<ILogger<TamHoaRoundStore>>()))
            .AddSingleton<TamHoaDriver>()
            .AddHostedService(provider => provider.GetRequiredService<TamHoaDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<TamHoaDriver>())
            // The view before the narrator: a hosted service starts in the order it is added.
            .AddSingleton<TamHoaRoundView>()
            .AddHostedService(provider => provider.GetRequiredService<TamHoaRoundView>())
            .AddSingleton<TamHoaRealTableFigures>()
            .AddSingleton<ITamHoaTableFigures>(provider => bots.Enabled
                ? new TamHoaVirtualTableFigures(
                    provider.GetRequiredService<TamHoaRealTableFigures>(),
                    provider.GetRequiredService<TamHoaVirtualTable>(),
                    provider.GetRequiredService<TamHoaRoundView>())
                : provider.GetRequiredService<TamHoaRealTableFigures>())
            .AddSingleton(provider =>
            {
                // One table, one room: what it shows, for the admin page.
                var view = provider.GetRequiredService<TamHoaRoundView>();
                var table = provider.GetRequiredService<TamHoaVirtualTable>();
                provider.GetRequiredService<VirtualTablesShown>().Track(
                    TamHoaGame.GameId, string.Empty, () => view.DatabaseNow is { } now ? table.ToldToAdmins(view.Current, now) : null);
                return ActivatorUtilities.CreateInstance<TamHoaNarrator>(provider);
            })
            .AddHostedService(provider => provider.GetRequiredService<TamHoaNarrator>())
            .AddHostedService<TamHoaGuestChatter>()
            .AddSingleton<TamHoaBets>()
            .AddSingleton<TamHoaSubscribeCommand>()
            .AddSingleton<TamHoaUnsubscribeCommand>()
            .AddSingleton<TamHoaBetCommand>()
            .AddSingleton<TamHoaRebetCommand>()
            .AddSingleton<TamHoaChatCommand>()
            .AddSingleton<TamHoaJackpotHistoryCommand>()
            .AddSingleton<TamHoaPlayersCommand>()
            .AddSingleton<TamHoaCommands>();
    }
}
