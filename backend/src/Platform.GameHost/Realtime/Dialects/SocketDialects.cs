using Games.Aviator.Classic;
using Games.Lieng;
using Games.SamLoc;
using Games.TienLen;
using Npgsql;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Games.House;
using Platform.GameHost.Games.Slots;
using Platform.GameHost.Games.Slots.KimCuong.AnyTwo;
using Platform.GameHost.Games.Slots.MeoTaiLoc;
using Platform.GameHost.Games.Slots.MiniPoker;
using Platform.GameHost.Games.Slots.TayDuKy;
using Platform.GameHost.Games.Slots.ThanTai.WildPops;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.Keno.TwentyOfEighty;
using Platform.GameHost.Games.TaiXiu.Md5;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.GameHost.Games.LoDe.Md5;
using Games.LoDe.Md5;
using Games.NumberGame;
using Platform.GameHost.Games.NumberGame;
using Platform.GameHost.Games.XiDach.AutoDrawTo21;
using Platform.GameHost.Games.TrenDuoi;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Games.XocDia.SevenGates;
using Platform.Infrastructure.Hosting;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Games.TaiXiu.LiveBigSmall;
using Platform.GameHost.Games.XocDia.LiveSevenGates;
using Platform.Protocol.XocDia.SevenGates;
using Platform.Protocol.BauCua.FourReels;
using Games.XocDia;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Games.TaiXiu.Classic;
using Games.Keno.TwentyOfEighty;
using Games.TaiXiu.Md5;
using Games.XiDach;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Volta.Classic;
using Platform.GameHost.Games.Aviator.Classic;
using Platform.GameHost.Games.BanCa;
using Platform.GameHost.Games.Cc30;
using Platform.Protocol.CaoRua;
using Platform.Protocol.Catte;
using Platform.Protocol.Lieng;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Phom;
using Platform.Protocol.Poker;
using Platform.Protocol.SamLoc;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using Platform.Protocol.TienLen.StakeMultiples;
using Platform.Protocol.XiTo;
using MauBinhVariants = Games.MauBinh.MauBinhVariants;
using PhomVariants = Games.Phom.PhomVariants;
using XiToVariants = Games.XiTo.XiToVariants;
using Games.BauCua.Bonus;
using Games.BauCua.Mini;
using Platform.GameHost.Games.BauCua.Bonus;
using Platform.GameHost.Games.BauCua.Mini;
using Platform.GameHost.Games.BauCua.FourReels;
using Games.Slots.Aztec;
using Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.GameHost.Games.C6;
using Platform.GameHost.Games.Slots.Aztec;
using Platform.GameHost.Games.Slots.Cc30;
using Games.BatMon;
using Platform.GameHost.Games.BatMon;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Games.HacHong;
using Platform.Infrastructure.Games.Plinko;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Infrastructure.Games.BauCua;
using Games.HacHong;
using Games.RussianRoulette;
using Games.Plinko;
using Platform.GameHost.Games.Plinko;
using Platform.GameHost.Games.Sicbo.Dragon;
using Platform.GameHost.Games.Baccarat.Classic;
using Games.Baccarat;
using Platform.GameHost.Games.Sicbo.Super;
using Platform.GameHost.Games.RongHo.Ktek;
using Games.RongHo.Ktek;
using Games.Sicbo;
using Games.TamHoa;
using Platform.GameHost.Games.HacHong;
using Platform.GameHost.Games.RussianRoulette;
using Platform.GameHost.Games.TamHoa;
using Games.LongTu;
using Platform.GameHost.Games.LongTu;
using Platform.GameHost.Games.DaoVang;
using Games.Aviator;
using Games.DaoVang;
using Platform.Infrastructure.Games.Aviator;

namespace Platform.GameHost.Realtime.Dialects;

/// <summary>
/// The host's sockets on one wire, chosen ONCE, here, as its services are built, from the portal it runs for
/// (<see cref="WireDialects"/>): the dialect, and what of the host is reachable on that wire — its table of zone requests, its paths of
/// house rooms and the way to its card tables and house rooms (<see cref="SocketServices"/>). Nothing else asks which wire it is
/// (step 1.3 of docs/cong/KE-HOACH-HITCLUB-GO88.md).
/// </summary>
internal static class SocketDialects
{
    public static IServiceCollection AddSocketDialect(this IServiceCollection services, IConfiguration configuration)
    {
        var wire = WireDialects.From(configuration);
        var composed = wire switch
        {
            WireDialect.Sunwin => AddSunwin(services),
            WireDialect.SimmsJson => AddSimmsJson(services, configuration),
            _ => throw new InvalidOperationException($"No socket dialect speaks the wire {wire}."),
        };
        return AddPortalGames(composed, WireDialects.GamesOf(wire), configuration);
    }

    /// <summary>
    /// The games only some portals serve, composed from the portal layer's one table of them (<see cref="WireDialects.GamesOf"/>), the
    /// table the admin pages them from (portal-games): a game there is hosted, a game not there is not. An id with no composition here
    /// stops the host (CLAUDE.md rule 16); a dialect whose zone requests need a game the table leaves out stops it too, as its commands
    /// cannot be built.
    /// </summary>
    private static IServiceCollection AddPortalGames(IServiceCollection services, PortalGames games, IConfiguration configuration)
    {
        foreach (var game in games.Ids)
        {
            services = game switch
            {
                TaiXiuMd5Game.GameId => services.AddTaiXiuMd5(configuration),
                LoDeMd5Game.GameId => services.AddLoDeMd5(configuration),
                TwentyOfEightyGame.GameId => services.AddKenoTwentyOfEighty(configuration),
                XiDachVariants.AutoDrawTo21GameId => services.AddXiDachAutoDrawTo21(),
                BauCuaBonusGame.GameId => services.AddBauCuaBonus(configuration),
                BauCuaMiniGame.GameId => services.AddBauCuaMini(configuration),
                BatMonGame.GameId => services.AddBatMon(configuration),
                TamHoaGame.GameId => services.AddTamHoa(configuration),
                HacHongGame.GameId => services.AddHacHong(configuration),
                NumberGameGame.GameId => services.AddNumberGame(configuration),
                RussianRouletteGame.GameId => services.AddRussianRoulette(configuration),
                LongTuGame.GameId => services.AddLongTu(configuration),
                PlinkoGame.GameId => services.AddPlinko(),
                DaoVangGame.GameId => services.AddDaoVang(configuration),
                SicboVariants.DragonGameId => services.AddSicboDragon(configuration),
                BaccaratVariants.ClassicGameId => services.AddBaccaratClassic(configuration),
                SicboVariants.SuperGameId => services.AddSicboSuper(configuration),
                RongHoKtekVariant.GameId => services.AddRongHoKtek(configuration),
                // 🔴 Before the family's arm below, which it would otherwise fall into: Kho Báu Aztec is of the cc30 slot
                // family in its MONEY alone (Cc30Slots.All lists it), and is played over the C6 wire — AddCc30Slots would
                // give it a cc30 game and a jackpot pump it has neither frames nor a pool for, and stop the host.
                AztecGame.Gid => services.AddAztec(),
                // Every version of the cc30 slot family: the family's services once, each version's own cc30 game (AddCc30Slots).
                _ when Cc30Slots.Of(game) is not null => services.AddCc30Slots(game),
                _ => throw new InvalidOperationException(
                    $"The portal game {game} has no composition in the game host (SocketDialects.AddPortalGames). Refusing to start."),
            };
        }

        return services;
    }

    /// <summary>Sunwin's slots that this line serves: Mini Poker, under its own gid (docs/HOP-DONG-MINI-SLOT.md).</summary>
    internal static SlotWireTable SunwinSlots { get; } = new([new MiniPokerWire()]);

    /// <summary>
    /// The generation-B clients' mini slots (docs/cong/go88/HOP-DONG-MINI-SLOT.md): Mini Poker under 199, and Kim Cương AnyTwo — 2202 —
    /// under the client's 202; each spin tells its id.
    /// </summary>
    /// <remarks>
    /// Its big slots (docs/cong/go88/HOP-DONG-SLOT-LON.md): Thần Tài WildPops — 2204 — under the client's 204, Tây Du Ký — 606 — under the
    /// client's 218, and Mèo Tài Lộc — 605 — under the client's 224 (§6), which pays by count and tumbles. Bóng Đá (205) has no wire yet:
    /// its scene opens and spins, and reads a refusal <c>{cmd, gid, mgs}</c> as Thần Tài's does (T679/SFController.ts:347-354 of Go88;
    /// Hitclub's the same), so a spin of it is told the game is paused.
    /// </remarks>
    internal static SlotWireTable SimmsJsonSlots { get; } = new(
        [new MiniPokerSimmsJsonWire(), new KimCuongAnyTwoWire(), new ThanTaiWildPopsWire(), new TayDuKyWire(), new MeoTaiLocWire()],
        unwired: [205]);

    /// <summary>Sunwin's card games, each under its own id, drawn as they always were (docs/cong/go88/THIET-KE-BAN-CHOI.md §3.2, §3.6).</summary>
    internal static TableWireTable SunwinTables { get; } = new(
        TableWireKind.Sunwin,
        [
            new(TienLenWire.GameId, TienLenWire.GameId),
            new(SamLocWire.GameId, SamLocWire.GameId),
            new(MauBinhWire.GameId, MauBinhWire.GameId),
            new(LiengWire.GameId, LiengWire.GameId),
            new(PokerWire.GameId, PokerWire.GameId),
            new(XiToWire.GameId, XiToWire.GameId),
            new(PhomWire.GameId, PhomWire.GameId),
        ]);

    /// <summary>
    /// The generation-B clients' card games (docs/cong/go88/HOP-DONG-BAN-CHOI.md §6): Sâm under the client's 2 is 2002 — never Sunwin's 2;
    /// Tiến Lên Đếm Lá under the client's 1 is 2001 — never Sunwin's 1; Tiến Lên Miền Nam under the client's 11 is 3001; Poker under
    /// the client's 6 is Sunwin's 6, whose rules its pictures match (docs/cong/go88/HOP-DONG-POKER.md §1); Liêng under the client's 5 is
    /// 2005 — Sunwin's rules with three full betting rounds (docs/cong/go88/HOP-DONG-LIENG.md §1) —, never Sunwin's 5; Xì Tố under the
    /// client's 7 is 2007 — three streets from the third card, no cap (docs/cong/go88/HOP-DONG-XI-TO.md §1) —, never Sunwin's 7; Mậu Binh
    /// under the client's 4 is 2004 — rows, scoops and fouls priced by its help image (docs/cong/go88/HOP-DONG-MAU-BINH.md §1) —, never
    /// Sunwin's 4; Phỏm under the client's 8 is 2008 — eats priced 1, 2, 2 and 4, a lay or a send down to one card wins
    /// (docs/cong/go88/HOP-DONG-PHOM.md §0) —, never Sunwin's 8; Catte under the client's 18 is 603, a game Sunwin has not
    /// (docs/cong/go88/HOP-DONG-CATTE.md §1); Cào Rùa under the client's 15 is 604, a game Sunwin has not either
    /// (docs/cong/go88/HOP-DONG-CAO-RUA.md §1). Drawn the generation-B way (<see cref="TableWireKind.GenerationB"/>).
    /// </summary>
    internal static TableWireTable SimmsJsonTables { get; } = new(
        TableWireKind.GenerationB,
        [
            new(SamLocWire.GameId, SamLocVariants.PairStraightsGameId),
            new(TienLenWire.GameId, TienLenVariants.HeavyBombsGameId),
            new(StakeMultiplesWire.GameId, TienLenVariants.StakeMultiplesGameId),
            new(PokerWire.GameId, PokerWire.GameId),
            new(LiengWire.GameId, LiengVariants.ThreeBettingRoundsGameId),
            new(XiToWire.GameId, XiToVariants.UncappedThreeStreetsGameId),
            new(MauBinhWire.GameId, MauBinhVariants.ScaledScoopsGameId),
            new(PhomWire.GameId, PhomVariants.RisingEatsGameId),
            new(CatteWire.GameId, CatteWire.CanonicalGameId),
            new(CaoRuaWire.GameId, CaoRuaWire.CanonicalGameId),
        ]);

    /// <summary>
    /// The generation-B clients' house games by the gid each client names it (docs/cong/go88/HOP-DONG-XOC-DIA.md §1): Xóc Đĩa under the
    /// client's 9 is 2009, SevenGates — never Sunwin's 9, whose six gates its tables do not take; Bầu Cua under the client's 14 is 2012,
    /// FourReels (docs/cong/go88/HOP-DONG-BAU-CUA.md §1) — Sunwin's 14 is another game (Xóc Đĩa Tứ Linh), its Bầu Cua the 12 of no reel cells.
    /// </summary>
    internal static IReadOnlyDictionary<long, long> SimmsJsonHouses { get; } = new Dictionary<long, long>
    {
        [XocDiaSevenGatesWire.GameId] = XocDiaVariants.SevenGatesGameId,
        [BauCuaFourReelsWire.ClientGameId] = BauCuaFourReelsWire.GameId,
    };

    /// <summary>The key of the house games as the generation-B wire reaches them (<see cref="HouseRooms.ForWire"/>).</summary>
    internal const string SimmsJsonHousesKey = "simms-json";

    /// <summary>
    /// The card tables' wire of a host whose socket speaks <paramref name="dialect"/>: the table <see cref="AddSocketDialect"/> registers
    /// for it. The card tables read it here, from the same choice (<see cref="WireDialects.From"/>), never from the container: a host
    /// composed without the socket's services (a test's) still draws its tables for its portal, and a host's tables and its socket can
    /// never speak two wires.
    /// </summary>
    internal static TableWireTable TablesOf(WireDialect dialect) => dialect switch
    {
        WireDialect.Sunwin => SunwinTables,
        WireDialect.SimmsJson => SimmsJsonTables,
        _ => throw new InvalidOperationException($"No card tables speak the wire {dialect}."),
    };

    /// <summary>
    /// The wire a host's card tables are drawn on (TableServices.Wire, and a version's own frames), from the one choice its socket is
    /// made by (<see cref="AddSocketDialect"/>): the card tables ask the configuration through this, never which portal or dialect it
    /// is, and a host composed without the socket's services (a test's) still draws its tables for its portal. No portal set is
    /// Sunwin's (Portal.Original): Sunwin's host stays Sunwin's.
    /// </summary>
    public static TableWireKind CardTablesWire(this IConfiguration configuration) => TablesOf(WireDialects.From(configuration)).Kind;

    /// <summary>
    /// Sunwin's: every zone request of the host's games (<see cref="ZoneCommands.ForHost"/>), the paths of house rooms only, each
    /// with its own requests (docs/HOP-DONG-PHONG-NHA.md §4) — never one of the wire's other paths — and the card tables and house
    /// rooms the host holds. The C5 live pages' game socket as Sunwin's pages speak it (<see cref="SunwinC5Dialect"/>). Bắn Cá as its fish
    /// bundle plays it: Thiềm Thừ (<see cref="SunwinBanCaDialect"/>). Volta 313's page as Sunwin's speaks it: its agent ticket, a 503 for an
    /// answer not given now (<see cref="VoltaClassicSunwinWire"/>). The cc30 door by the lobby's access token, renewed (<see cref="SunwinCc30Dialect"/>).
    /// </summary>
    private static IServiceCollection AddSunwin(IServiceCollection services) =>
        services
            .AddSingleton<ISocketDialect>(SunwinSocketDialect.Instance)
            .AddSingleton(SunwinSlots)
            .AddSingleton(SunwinTables)
            .AddSingleton<ILobbyJackpotRows>(NoLobbyJackpotRows.Instance)
            .AddSingleton<ITaiXiuWire>(TaiXiuClassicSunwinWire.Instance)
            .AddSingleton<IC5Dialect, SunwinC5Dialect>()
            .AddSingleton<IBanCaDialect, SunwinBanCaDialect>()
            .AddSingleton<ICc30Dialect, SunwinCc30Dialect>()
            .AddSingleton<IVoltaClassicWire, VoltaClassicSunwinWire>()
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
    /// its wire (step 4), Trên Dưới as Sunwin's (step 5) and Tài Xỉu MD5 (2100, these clients' alone: <see cref="TaiXiuMd5Hosting"/>, composed
    /// with the portal's games, <see cref="AddPortalGames"/>) —
    /// any other is dropped, as one no game serves. The
    /// lobby's 10000 tells Trên Dưới's and Tài Xỉu's jackpots beside the slots' (step 6).
    /// The Live socket's two games (docs/cong/go88/HOP-DONG-LIVE.md): Tài Xỉu Live's gen-B version with its narrator, chat room and commands
    /// (Live L4b), and Xóc Đĩa Live's (L4c), one narrator and one set of commands each (LiveGenerationBHosting), served HERE and not through
    /// LiveGameCatalog, whose Dual gateway is Sunwin's alone. The admin's game bans still gate every new command. The C5 live tables' game
    /// socket as the clients' C5 bundles speak it (<see cref="SimmsJsonC5Dialect"/>, docs/cong/THIET-KE-C5-DOI-B.md §5). Bắn Cá as
    /// their fish bundle plays it: Hải Thần (<see cref="SimmsJsonBanCaDialect"/>, docs/cong/go88/HOP-DONG-BAN-CA.md). Volta 313's page as
    /// their Volta bundle speaks it: the lobby's socket signature, a 500 for an answer not given now (<see cref="VoltaClassicSimmsJsonWire"/>,
    /// docs/cong/THIET-KE-VOLTA-DOI-B.md §5), and its chat on the minigame socket (<see cref="VoltaClassicSimmsJsonChat"/>, §7 V5). The cc30
    /// door as their Ktek bundles use it: the lobby's socket signature, never renewed (<see cref="SimmsJsonCc30Dialect"/>,
    /// docs/cong/THIET-KE-XI-DACH-DOI-B.md §8.2).
    /// <para>On a host that holds card tables (<c>Tables:Slot</c>; docs/cong/go88/THIET-KE-BAN-CHOI.md): the card socket is its
    /// slot's path, the tables' lobby is served under the wire's gids (<see cref="SimmsJsonTables"/>), and the rooms are reached — the
    /// card tables' and the house rooms' of the wire's house games (<see cref="SimmsJsonHouses"/>; Xóc Đĩa 2009,
    /// docs/cong/go88/HOP-DONG-XOC-DIA.md; Bầu Cua 2012, docs/cong/go88/HOP-DONG-BAU-CUA.md), on that socket: no path of house rooms only, and none on a host without its card socket.</para>
    /// </summary>
    private static IServiceCollection AddSimmsJson(IServiceCollection services, IConfiguration configuration)
    {
        var cardSlot = Tables.TableHostOptions.FromConfiguration(configuration).Slot;
        var dialect = cardSlot is null ? SimmsJsonSocketDialect.Instance : new SimmsJsonSocketDialect(cardSlot, SimmsJsonTables);
        return services
            .AddSingleton<ISocketDialect>(dialect)
            .AddSingleton(SimmsJsonSlots)
            .AddSingleton(SimmsJsonTables)
            .AddSingleton<ILobbyJackpotRows>(provider => new SimmsJsonLobbyJackpotRows(
                new TrenDuoiHistoryStore(provider.GetRequiredService<NpgsqlDataSource>()),
                new TaiXiuClassicJackpotHistoryStore(provider.GetRequiredService<NpgsqlDataSource>()),
                JackpotSwitch.Read(provider.GetRequiredService<IConfiguration>(), TaiXiuClassicGame.GameId).On,
                // MD5's road on its tile, on a portal that serves the game (AddPortalGames, the same table).
                provider.GetRequiredService<PortalGames>().Serves(TaiXiuMd5Game.GameId)
                    ? new TaiXiuLobbyResults(provider.GetRequiredService<NpgsqlDataSource>(), TaiXiuMd5Game.GameId)
                    : null,
                // 324's tile clock: the read Sunwin's Live icons make (docs/cong/THIET-KE-C5-DOI-B.md §2.12).
                new LiveJackpotIcons(provider.GetRequiredService<NpgsqlDataSource>()),
                // Aviator Classic's row while its jackpot runs; its switch is read with its pool (docs/cong/go88/HOP-DONG-AVIATOR.md §8).
                provider.GetRequiredService<AviatorClassicJackpot>().On
                    ? provider.GetRequiredKeyedService<AviatorHistoryStore>(ClassicRules.GameId)
                    : null,
                // Bát Môn's row while its jackpot runs, on a portal that serves the game (docs/cong/go88/HOP-DONG-BAT-MON.md §11).
                provider.GetRequiredService<PortalGames>().Serves(BatMonGame.GameId)
                    && JackpotSwitch.Read(provider.GetRequiredService<IConfiguration>(), BatMonGame.GameId).On
                    ? provider.GetRequiredService<IBatMonRoundStore>()
                    : null,
                // Cò Quay Nga's row while its jackpot runs, on a portal that serves the game (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §11).
                provider.GetRequiredService<PortalGames>().Serves(RussianRouletteGame.GameId)
                    && JackpotSwitch.Read(provider.GetRequiredService<IConfiguration>(), RussianRouletteGame.GameId).On
                    ? provider.GetRequiredService<IRussianRouletteRoundStore>()
                    : null,
                // Xóc Đĩa 2009's tile, the Phoenix room's road (the wire's house game: SimmsJsonHouses; its switch read in the statement).
                new XocDiaLobbyResults(
                    provider.GetRequiredService<NpgsqlDataSource>(), (short)XocDiaVariants.SevenGatesGameId, SimmsJsonLobbyJackpotRows.XocDiaRoadTable),
                // Bầu Cua 2012's row while its jackpot runs; its switch is read with its pool (docs/cong/go88/HOP-DONG-BAU-CUA.md §9.1).
                JackpotSwitch.Read(provider.GetRequiredService<IConfiguration>(), BauCuaFourReelsOptions.GameId).On
                    ? provider.GetRequiredKeyedService<BauCuaHistoryStore>(BauCuaFourReelsOptions.GameId)
                    : null,
                // Hắc Hồng's row while its jackpot runs, on a portal that serves the game (docs/cong/go88/HOP-DONG-HAC-HONG.md §11).
                provider.GetRequiredService<PortalGames>().Serves(HacHongGame.GameId)
                    && JackpotSwitch.Read(provider.GetRequiredService<IConfiguration>(), HacHongGame.GameId).On
                    ? provider.GetRequiredService<IHacHongRoundStore>()
                    : null,
                // Tam Hoa's the same (docs/cong/go88/HOP-DONG-TAM-HOA.md §11).
                provider.GetRequiredService<PortalGames>().Serves(TamHoaGame.GameId)
                    && JackpotSwitch.Read(provider.GetRequiredService<IConfiguration>(), TamHoaGame.GameId).On
                    ? provider.GetRequiredService<ITamHoaRoundStore>()
                    : null,
                // ... and "Hũ Phụng" on that tile while it runs (docs/cong/go88/HOP-DONG-XOC-DIA.md §2.3).
                JackpotSwitch.Read(provider.GetRequiredService<IConfiguration>(), XocDiaSevenGatesJackpotRoom.GameId).On,
                // Tài Xỉu Live's and Xóc Đĩa Live's rows, as their narrators told them (docs/cong/go88/HOP-DONG-LIVE.md §4).
                [.. provider.GetServices<ILiveGenerationBLobbyRow>()],
                // The cc30 slots' tiles, on a portal that serves any version of the family; a version's switch is read with its pools.
                Cc30Slots.All.Any(slot => provider.GetRequiredService<PortalGames>().Serves(slot.GameId))
                    ? provider.GetRequiredService<Cc30SlotPoolReader>()
                    : null,
                // Bầu Cua Mini's tile, on a portal that serves the game and while its jackpot runs; its game switch is read with its pool
                // (docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §6).
                provider.GetRequiredService<PortalGames>().Serves(BauCuaMiniGame.GameId)
                    && JackpotSwitch.Read(provider.GetRequiredService<IConfiguration>(), BauCuaMiniGame.GameId).On
                    ? provider.GetRequiredKeyedService<BauCuaHistoryStore>(BauCuaMiniOptions.GameId)
                    : null,
                // Plinko's three rows, on a portal that serves the game; its switch is read with its pools (docs/cong/go88/HOP-DONG-PLINKO.md §13.2).
                provider.GetRequiredService<PortalGames>().Serves(PlinkoGame.GameId) ? provider.GetRequiredService<PlinkoPoolReader>() : null,
                // Bắn Cá's tile: the wire's own fish game, its switch read in the statement (docs/cong/go88/HOP-DONG-BAN-CA.md §2.2).
                new BanCaJackpotReader(provider.GetRequiredService<NpgsqlDataSource>())))
            .AddSingleton<ITaiXiuWire>(TaiXiuClassicSimmsJsonWire.Instance)
            // Tài Xỉu 100's winners of a settled round, for the lobby's ticker this wire tells (TaiXiuBigWins): its narrator takes them.
            .AddSingleton<ITaiXiuRoundWinners>(provider => new TaiXiuRoundWinners(
                provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<TaiXiuOptions>().GameId))
            .AddSingleton<IC5Dialect, SimmsJsonC5Dialect>()
            .AddSingleton<IBanCaDialect, SimmsJsonBanCaDialect>()
            .AddSingleton<ICc30Dialect, SimmsJsonCc30Dialect>()
            .AddSingleton<IC6Dialect, SimmsJsonC6Dialect>()
            .AddSingleton<IVoltaClassicWire, VoltaClassicSimmsJsonWire>()
            .AddSingleton<VoltaClassicSimmsJsonChat>()
            .AddLiveGenerationB<TaiXiuLiveBigSmallGame>()
            .AddLiveGenerationB<XocDiaLiveSevenGatesGame>()
            .AddAviatorClassicWire()
            .AddSingleton(provider => ZoneCommands.ForGenerationB(
                provider.GetRequiredService<BalanceReader>(),
                provider.GetRequiredService<RealtimeMetrics>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<SlotCommands>(),
                provider.GetRequiredService<TaiXiuClassicCommands>(),
                provider.GetRequiredService<TrenDuoiCommands>(),
                provider.GetRequiredService<LiveGenerationBCommands<TaiXiuLiveBigSmallGame>>(),
                provider.GetRequiredService<LiveGenerationBCommands<XocDiaLiveSevenGatesGame>>(),
                provider.GetRequiredService<TaiXiuMd5Commands>(),
                provider.GetRequiredService<VoltaClassicSimmsJsonChat>(),
                provider.GetRequiredService<BauCuaBonusCommands>(),
                provider.GetRequiredService<AviatorClassicCommands>(),
                provider.GetService<LobbyTables>(),
                Houses(provider),
                provider.GetService<KenoTwentyOfEightyChat>(),
                provider.GetService<LoDeClassicChat>(),
                provider.GetService<BatMonCommands>(),
                provider.GetService<TamHoaCommands>(),
                provider.GetService<HacHongCommands>(),
                provider.GetService<RussianRouletteCommands>(),
                provider.GetService<LongTuCommands>(),
                provider.GetService<LoDeMd5Chat>(),
                provider.GetService<NumberGameChat>(),
                provider.GetService<PlinkoCommands>(),
                provider.GetService<DaoVangCommands>()))
            .AddKeyedSingleton(SimmsJsonHousesKey, (provider, _) => provider.GetRequiredService<HouseRooms>().ForWire(SimmsJsonHouses, SimmsJsonTables))
            .AddSingleton(HouseSocketPaths.None)
            .AddSingleton(provider => new SocketServices(
                dialect,
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<BalanceReader>(),
                provider.GetRequiredService<ZoneCommands>(),
                provider.GetRequiredService<RetryJitter>(),
                provider.GetRequiredService<RealtimeMetrics>(),
                provider.GetRequiredService<LobbyDirectory>(),
                provider.GetRequiredService<TickerBoard>(),
                provider.GetRequiredService<PlayerBudgets>(),
                provider.GetRequiredService<BadgeQueue>(),
                rooms: provider.GetService<RoomServices>(),
                houses: Houses(provider),
                housePaths: HouseSocketPaths.None,
                restrictions: provider.GetRequiredService<PlayerRestrictions>()));

        // The house rooms ride the card socket: a host without one reaches none.
        HouseRooms? Houses(IServiceProvider provider) => cardSlot is null ? null : provider.GetRequiredKeyedService<HouseRooms>(SimmsJsonHousesKey);
    }
}
