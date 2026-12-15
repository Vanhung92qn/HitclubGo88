using Games.XiDach;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.XiDach;

namespace Platform.GameHost.Games.XiDach.HoangGia;

/// <summary>
/// Xì Hoàng Gia (Sunwin, gid 422) in the game host (docs/THIET-KE-XI-HOANG-GIA.md §3): the narrator that tells each socket its view, the
/// family's parts under its gid (<see cref="XiDachHosting.AddXiDachVersion"/>), and the game on the host's cc30 socket, service "3966" —
/// added BEFORE <see cref="Cc30Hosting.AddCc30"/>. Its guests' switches are read under <see cref="XiDachBotOptions.Section"/>.
/// </summary>
internal static class XiDachHoangGiaHosting
{
    public static IServiceCollection AddXiDachHoangGia(this IServiceCollection services)
    {
        var variant = XiDachVariants.HoangGia;
        var gameId = variant.GameId;
        return services
            .AddKeyedSingleton(gameId, (provider, _) => new XiDachHoangGiaNarrator(
                provider.GetRequiredKeyedService<XiDachRoundStore>(gameId),
                provider.GetRequiredKeyedService<XiDachBotChatter>(gameId),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<XiDachHoangGiaNarrator>>(),
                provider.GetService<BotChatTails>(),
                provider.GetService<IBotKnobs>()))
            .AddKeyedSingleton<IXiDachNarrator>(gameId, (provider, _) => provider.GetRequiredKeyedService<XiDachHoangGiaNarrator>(gameId))
            // Before the driver's (XiDachHosting.AddXiDachVersion): the narrator starts first and stops last, as it always did.
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<XiDachHoangGiaNarrator>(gameId))
            .AddXiDachVersion(variant, XiDachBotOptions.Section)
            .AddSingleton(provider => new XiDachHoangGiaServices(
                provider.GetRequiredKeyedService<XiDachRoundStore>(gameId),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredKeyedService<XiDachHoangGiaNarrator>(gameId),
                provider.GetRequiredService<IRandomSource>(),
                provider.GetRequiredService<TimeProvider>()))
            .AddSingleton<ICc30Game, XiDachHoangGiaGame>();
    }
}
