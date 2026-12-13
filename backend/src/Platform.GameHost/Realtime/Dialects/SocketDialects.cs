using Platform.GameHost.Games.Dual;
using Platform.GameHost.Games.House;
using Platform.GameHost.Games.Slots;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TrenDuoi;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Realtime.Dialects;

/// <summary>
/// The host's sockets on one wire, chosen ONCE, here, as its services are built, from the portal it runs for
/// (<see cref="WireDialects"/>): the dialect, and what of the host is reachable on that wire — its table of zone requests, its paths of
/// house rooms and the way to its card tables and house rooms (<see cref="SocketServices"/>). Nothing else asks which wire it is
/// (step 1.3 of docs/cong/KE-HOACH-HITCLUB-GO88.md).
/// </summary>
internal static class SocketDialects
{
    public static IServiceCollection AddSocketDialect(this IServiceCollection services, IConfiguration configuration) =>
        WireDialects.From(configuration) switch
        {
            WireDialect.Sunwin => AddSunwin(services),
            WireDialect.SimmsJson => AddSimmsJson(services),
            var wire => throw new InvalidOperationException($"No socket dialect speaks the wire {wire}."),
        };

    /// <summary>
    /// Sunwin's: every zone request of the host's games (<see cref="ZoneCommands.ForHost"/>), the paths of house rooms only, each
    /// with its own requests (docs/HOP-DONG-PHONG-NHA.md §4) — never one of the wire's other paths — and the card tables and house
    /// rooms the host holds.
    /// </summary>
    private static IServiceCollection AddSunwin(IServiceCollection services) =>
        services
            .AddSingleton<ISocketDialect>(SunwinSocketDialect.Instance)
            .AddSingleton(provider => ZoneCommands.ForHost(
                provider.GetRequiredService<BalanceReader>(),
                provider.GetRequiredService<RealtimeMetrics>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<TaiXiuCommands>(),
                provider.GetRequiredService<DualGateway>(),
                provider.GetService<LobbyTables>(),
                provider.GetRequiredService<HouseRooms>(),
                provider.GetRequiredService<SlotCommands>(),
                provider.GetService<TrenDuoiCommands>()))
            .AddSingleton(provider => HouseSocketPaths.From(
                provider.GetRequiredService<HouseRooms>(),
                provider.GetRequiredService<BalanceReader>(),
                provider.GetRequiredService<RealtimeMetrics>(),
                provider.GetRequiredService<TimeProvider>(),
                SunwinSocketDialect.Instance.Paths))
            .AddSingleton<SocketServices>();

    /// <summary>
    /// The generation-B clients' (Hitclub, Go88): the card and minigame sockets with their LogIn, ping, LogOut and kick, and of the
    /// zone requests the lobby's balance request alone (cmd 310, step 2.2) — any other is dropped, as one no game serves —, no house
    /// room, no card table: their frames on this wire are Pha 3's. The admin's game bans still gate every new command.
    /// </summary>
    private static IServiceCollection AddSimmsJson(IServiceCollection services) =>
        services
            .AddSingleton<ISocketDialect>(SimmsJsonSocketDialect.Instance)
            .AddSingleton(provider => ZoneCommands.ForBalances(
                provider.GetRequiredService<BalanceReader>(),
                provider.GetRequiredService<RealtimeMetrics>(),
                provider.GetRequiredService<TimeProvider>()))
            .AddSingleton(HouseSocketPaths.None)
            .AddSingleton(provider => new SocketServices(
                SimmsJsonSocketDialect.Instance,
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<BalanceReader>(),
                provider.GetRequiredService<ZoneCommands>(),
                provider.GetRequiredService<RetryJitter>(),
                provider.GetRequiredService<RealtimeMetrics>(),
                provider.GetRequiredService<LobbyDirectory>(),
                provider.GetRequiredService<TickerBoard>(),
                provider.GetRequiredService<PlayerBudgets>(),
                provider.GetRequiredService<BadgeQueue>(),
                rooms: null,
                houses: null,
                housePaths: HouseSocketPaths.None,
                restrictions: provider.GetRequiredService<PlayerRestrictions>()));
}
