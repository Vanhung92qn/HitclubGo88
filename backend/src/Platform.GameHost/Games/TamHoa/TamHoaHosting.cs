using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.TamHoa;

/// <summary>
/// Tam Hoa (602) in the game host of a generation-B portal (docs/cong/go88/HOP-DONG-TAM-HOA.md): its round store, the round driver (a drain
/// participant: it hands the round over when the host stops), the round view every host reads, the table's figures (the one place its crowd
/// is read, §6.3), the narrator that tells the minigame zones, and its commands on <c>dynastyWheelPlugin</c> (declared by the dialect:
/// ZoneCommands.ForGenerationB). Registered by the portal's games alone (<see cref="Realtime.Dialects.SocketDialects"/>): Sunwin's host has
/// no 602. The game's switch (game-switch 602, closed by V790) decides whether rounds open; its jackpot runs only with
/// <c>Jackpot:Games:602:Enabled</c> (<see cref="JackpotSwitch"/>).
/// </summary>
internal static class TamHoaHosting
{
    public static IServiceCollection AddTamHoa(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));
        return services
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
            .AddSingleton<ITamHoaTableFigures, TamHoaRealTableFigures>()
            .AddSingleton<TamHoaNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<TamHoaNarrator>())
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
