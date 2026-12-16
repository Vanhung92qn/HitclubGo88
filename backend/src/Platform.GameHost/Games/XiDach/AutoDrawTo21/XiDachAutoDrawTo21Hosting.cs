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
    /// <summary>This version's guests' switches (<see cref="XiDachBotOptions"/>): none may be on.</summary>
    public const string BotsSection = "XiDach:AutoDrawTo21:Bots";

    /// <summary>
    /// Refuses to start with this version's guests on (CLAUDE.md rule 16): its frames have no guest line, and its bots wait for their own
    /// work (the lead, 2026-12-16: bots and guests of 2422 off, owed).
    /// </summary>
    public static IServiceCollection AddXiDachAutoDrawTo21(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (XiDachBotOptions.FromConfiguration(configuration, BotsSection) is { Enabled: true })
        {
            throw new InvalidOperationException(
                $"{BotsSection}:Enabled is on, but Xi Dach AutoDrawTo21 (2422) has no guests yet: its frames show players alone. Refusing to start.");
        }

        var variant = XiDachVariants.AutoDrawTo21;
        var gameId = variant.GameId;
        return services
            .AddKeyedSingleton(gameId, (provider, _) => new XiDachAutoDrawTo21Narrator(
                provider.GetRequiredKeyedService<XiDachRoundStore>(gameId),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<XiDachAutoDrawTo21Narrator>>()))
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
