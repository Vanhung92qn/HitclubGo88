using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.BauCua;

namespace Platform.GameHost.Games.BauCua.Bonus;

/// <summary>
/// Bầu Cua Bonus (3012) in the game host of a generation-B portal (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md): the family's parts under
/// 3012 (<see cref="BauCuaHosting.AddBauCuaVersion"/>) — its store given the bonus setting, so its close draws the cells and no round
/// opens without an approved table —, its narrator and its minigame commands. Registered by the generation-B dialect alone, with the
/// portal's games (<see cref="Realtime.Dialects.SocketDialects"/>): Sunwin's host has no 3012. The game's switch (game-switch 3012,
/// closed by V710) decides whether rounds open. Its virtual table's guests, their chat and what they hold for the admin page come with the
/// family's parts (<see cref="BauCuaVirtualTable"/>, <see cref="VirtualTablesShown"/>): display only, never a bet, a row or a ledger entry.
/// </summary>
internal static class BauCuaBonusHosting
{
    public static IServiceCollection AddBauCuaBonus(this IServiceCollection services, IConfiguration configuration)
    {
        const short game = BauCuaBonusOptions.GameId;
        return services
            // Its own parts under 3012, the hosted services ahead of the narrator's.
            .AddBauCuaVersion(configuration, BauCuaBonusOptions.Production, BauCuaBonusOptions.BotsSection, BauCuaBonusOptions.ChatVoice)
            .AddKeyedSingleton(game, (provider, _) => (IBauCuaBonusCells)provider.GetRequiredKeyedService<IBauCuaRoundStore>(game))
            .AddVirtualTablesShown()
            .AddSingleton(provider =>
            {
                var narrator = ActivatorUtilities.CreateInstance<BauCuaBonusNarrator>(provider);
                // One table: its key is ''. What its guests hold, for the admin page.
                provider.GetRequiredService<VirtualTablesShown>().Track(game, string.Empty, narrator.VirtualShown);
                return narrator;
            })
            .AddHostedService(provider => provider.GetRequiredService<BauCuaBonusNarrator>())
            .AddSingleton<BauCuaBonusSubscribeCommand>()
            .AddSingleton<BauCuaBonusUnsubscribeCommand>()
            .AddSingleton<BauCuaBonusBetCommand>()
            .AddSingleton<BauCuaBonusRebetCommand>()
            .AddSingleton<BauCuaBonusChatCommand>()
            .AddSingleton<BauCuaBonusPlayersCommand>()
            .AddSingleton<BauCuaBonusCommands>();
    }
}
