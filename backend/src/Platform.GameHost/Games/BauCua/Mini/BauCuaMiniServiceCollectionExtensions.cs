using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.BauCua.Mini;

/// <summary>
/// Bầu Cua Mini (4012) in the game host: the family's parts under its gid (<see cref="BauCuaHosting.AddBauCuaVersion"/> —
/// its options, bot settings, metrics, round store, history, round view, bet writer, driver, crowd, virtual table, jackpot
/// and its guests' chat), then its narrator and the game on the host's cc30 socket. The socket itself is
/// <see cref="Cc30Hosting"/>'s, added after every cc30 game: the rounds are handed over before the sockets are told to go.
/// </summary>
internal static class BauCuaMiniServiceCollectionExtensions
{
    public static IServiceCollection AddBauCuaMini(this IServiceCollection services, IConfiguration configuration) =>
        services
            .AddBauCuaVersion(configuration, BauCuaMiniOptions.Production, BauCuaMiniOptions.BotsSection, BauCuaMiniOptions.ChatVoice)
            .AddCc30Clock()
            .AddSingleton<BauCuaMiniNarrator>()
            .AddSingleton<IHostedService>(provider => provider.GetRequiredService<BauCuaMiniNarrator>())
            .AddSingleton(provider => new BauCuaMiniServices(
                provider.GetRequiredService<BauCuaMiniNarrator>(),
                provider.GetRequiredKeyedService<BauCuaRoundView>(BauCuaMiniOptions.GameId),
                provider.GetRequiredKeyedService<IBauCuaRoundStore>(BauCuaMiniOptions.GameId),
                provider.GetRequiredKeyedService<BauCuaBetWriter>(BauCuaMiniOptions.GameId),
                provider.GetRequiredKeyedService<BauCuaOptions>(BauCuaMiniOptions.GameId),
                provider.GetRequiredKeyedService<BauCuaJackpot>(BauCuaMiniOptions.GameId),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<BalanceReader>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<TimeProvider>()))
            .AddSingleton<ICc30Game, BauCuaMiniCc30Game>()
            .AddBauCuaMiniRest();
}
