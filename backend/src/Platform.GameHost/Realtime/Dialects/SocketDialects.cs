using Npgsql;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Games.House;
using Platform.GameHost.Games.Slots;
using Platform.GameHost.Games.Slots.Avenger;
using Platform.GameHost.Games.Slots.DragonBall;
using Platform.GameHost.Games.Slots.HaiTac;
using Platform.GameHost.Games.Slots.KimCuong.AnyTwo;
using Platform.GameHost.Games.Slots.KimCuong.Classic;
using Platform.GameHost.Games.Slots.MiniPoker;
using Platform.GameHost.Games.Slots.ThanTai;
using Platform.GameHost.Games.Slots.ThuyCung;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Md5;
using Platform.GameHost.Games.TrenDuoi;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Infrastructure.Hosting;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Games.TaiXiu.LiveBigSmall;
using Platform.GameHost.Games.XocDia.LiveSevenGates;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Games.TaiXiu.Classic;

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
            WireDialect.SimmsJson => AddSimmsJson(services, configuration),
            var wire => throw new InvalidOperationException($"No socket dialect speaks the wire {wire}."),
        };

    /// <summary>Sunwin's slots: every version its client plays, each under its own gid (docs/HOP-DONG-MINI-SLOT.md, docs/HOP-DONG-SLOT-LON.md).</summary>
    internal static SlotWireTable SunwinSlots { get; } = new(
        [new MiniPokerWire(), new KimCuongClassicWire(), new DragonBallWire(), new ThanTaiWire(), new ThuyCungWire(), new AvengerWire(), new HaiTacWire()]);

    /// <summary>
    /// The generation-B clients' mini slots (docs/cong/go88/HOP-DONG-MINI-SLOT.md): Mini Poker under 199, and Kim Cương AnyTwo — 2202 —
    /// under the client's 202; each spin tells its id. No big slot: their games on this wire are later phases'.
    /// </summary>
    internal static SlotWireTable SimmsJsonSlots { get; } = new([new MiniPokerSimmsJsonWire(), new KimCuongAnyTwoWire()]);

    /// <summary>
    /// Sunwin's: every zone request of the host's games (<see cref="ZoneCommands.ForHost"/>), the paths of house rooms only, each
    /// with its own requests (docs/HOP-DONG-PHONG-NHA.md §4) — never one of the wire's other paths — and the card tables and house
    /// rooms the host holds.
    /// </summary>
    private static IServiceCollection AddSunwin(IServiceCollection services) =>
        services
            .AddSingleton<ISocketDialect>(SunwinSocketDialect.Instance)
            .AddSingleton(SunwinSlots)
            .AddSingleton<ILobbyJackpotRows>(NoLobbyJackpotRows.Instance)
            .AddSingleton<ITaiXiuWire>(TaiXiuClassicSunwinWire.Instance)
            .AddSingleton(provider => ZoneCommands.ForHost(
                provider.GetRequiredService<BalanceReader>(),
                provider.GetRequiredService<RealtimeMetrics>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<TaiXiuClassicCommands>(),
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
    /// The generation-B clients' (Hitclub, Go88): the card and minigame sockets with their LogIn, ping, LogOut and kick; of the zone
    /// requests the lobby's balance request (cmd 310, step 2.2), the mini slots under their wires (Pha 3 batch 1, step 1), Tài Xỉu on
    /// its wire (step 4), Trên Dưới as Sunwin's (step 5) and Tài Xỉu MD5 (2100, these clients' alone: <see cref="TaiXiuMd5Hosting"/>) —
    /// any other is dropped, as one no game serves —; no house room, no card table: their frames on this wire are later steps'. The
    /// lobby's 10000 tells Trên Dưới's and Tài Xỉu's jackpots beside the slots' (step 6).
    /// The Live socket's two games (docs/cong/go88/HOP-DONG-LIVE.md): Tài Xỉu Live's gen-B version with its narrator, chat room and commands
    /// (Live L4b), and Xóc Đĩa Live's (L4c), one narrator and one set of commands each (LiveGenerationBHosting), served HERE and not through
    /// LiveGameCatalog, whose Dual gateway is Sunwin's alone. The admin's game bans still gate every new command.
    /// </summary>
    private static IServiceCollection AddSimmsJson(IServiceCollection services, IConfiguration configuration) =>
        services
            .AddTaiXiuMd5(configuration)
            .AddSingleton<ISocketDialect>(SimmsJsonSocketDialect.Instance)
            .AddSingleton(SimmsJsonSlots)
            .AddSingleton<ILobbyJackpotRows>(provider => new SimmsJsonLobbyJackpotRows(
                new TrenDuoiHistoryStore(provider.GetRequiredService<NpgsqlDataSource>()),
                new TaiXiuClassicJackpotHistoryStore(provider.GetRequiredService<NpgsqlDataSource>()),
                JackpotSwitch.Read(provider.GetRequiredService<IConfiguration>(), TaiXiuClassicGame.GameId).On))
            .AddSingleton<ITaiXiuWire>(TaiXiuClassicSimmsJsonWire.Instance)
            .AddLiveGenerationB<TaiXiuLiveBigSmallGame>()
            .AddLiveGenerationB<XocDiaLiveSevenGatesGame>()
            .AddSingleton(provider => ZoneCommands.ForGenerationB(
                provider.GetRequiredService<BalanceReader>(),
                provider.GetRequiredService<RealtimeMetrics>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<SlotCommands>(),
                provider.GetRequiredService<TaiXiuClassicCommands>(),
                provider.GetRequiredService<TrenDuoiCommands>(),
                provider.GetRequiredService<LiveGenerationBCommands<TaiXiuLiveBigSmallGame>>(),
                provider.GetRequiredService<LiveGenerationBCommands<XocDiaLiveSevenGatesGame>>(),
                provider.GetRequiredService<TaiXiuMd5Commands>()))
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
