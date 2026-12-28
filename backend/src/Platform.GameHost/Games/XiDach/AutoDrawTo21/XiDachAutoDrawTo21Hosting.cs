using Games.XiDach;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.XiDach;

namespace Platform.GameHost.Games.XiDach.AutoDrawTo21;

/// <summary>
/// Xì Dách AutoDrawTo21 (2422, the generation-B client's 7994) in the game host of a portal that serves it (docs/cong/THIET-KE-XI-DACH-DOI-B.md
/// §3; composed by <see cref="Realtime.Dialects.SocketDialects"/> from the portal's games): the narrator that tells each socket its view, the
/// family's parts under 2422 (<see cref="XiDachHosting.AddXiDachVersion"/>), the game on the host's cc30 socket — service "7994", added before
/// <see cref="Cc30Hosting.AddCc30"/> — and its history popup. Its REST's other call is mapped by <see cref="XiDachAutoDrawTo21Module"/>.
/// </summary>
internal static class XiDachAutoDrawTo21Hosting
{
    /// <summary>
    /// This version's guests' switches (<see cref="XiDachBotOptions"/>): the master alone is set (deploy/compose.portal.yml); how many guests,
    /// how often they bet, their chat and the virtual top are 2422's row of the bot settings (V1125).
    /// </summary>
    public const string BotsSection = "XiDach:AutoDrawTo21:Bots";

    public static IServiceCollection AddXiDachAutoDrawTo21(this IServiceCollection services)
    {
        var variant = XiDachVariants.AutoDrawTo21;
        var gameId = variant.GameId;
        return services
            .AddKeyedSingleton(gameId, (provider, _) => new XiDachAutoDrawTo21Narrator(
                provider.GetRequiredKeyedService<XiDachRoundStore>(gameId),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<XiDachAutoDrawTo21Narrator>>(),
                provider.GetRequiredKeyedService<XiDachBotChatter>(gameId)))
            .AddKeyedSingleton<IXiDachNarrator>(gameId, (provider, _) => provider.GetRequiredKeyedService<XiDachAutoDrawTo21Narrator>(gameId))
            // Before the driver's (XiDachHosting.AddXiDachVersion): the narrator starts first and stops last.
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<XiDachAutoDrawTo21Narrator>(gameId))
            .AddXiDachVersion(variant, BotsSection)
            .AddSingleton(provider => new XiDachAutoDrawTo21Services(
                provider.GetRequiredKeyedService<XiDachRoundStore>(gameId),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredKeyedService<XiDachAutoDrawTo21Narrator>(gameId),
                provider.GetRequiredService<IRandomSource>(),
                provider.GetRequiredService<TimeProvider>()))
            .AddSingleton<ICc30Game, XiDachAutoDrawTo21Game>()
            .AddSingleton<ICc30History>(provider => new XiDachAutoDrawTo21History(
                provider.GetRequiredKeyedService<XiDachRoundStore>(gameId), provider.GetRequiredService<DatabaseWork>()));
    }
}
