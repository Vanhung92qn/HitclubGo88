using Games.Slots.Aztec;
using Games.Slots.AnKheTraVang;
using Games.Slots.Cleopatra;
using Games.Slots.CungHyPhatTai;
using Games.Slots.KhungLong;
using Games.Slots.LinhChau;
using Games.Slots.NgoKhong;
using Games.Slots.NguLong;
using Games.Slots.GuardianLions;
using Games.Slots.PitchRhythm;
using Games.Slots.SacXuanChoTet;
using Games.Slots.ThoNgo;
using Games.Slots.SonTinhThuyTinh;
using Games.Slots.TuLinh;
using Games.Slots.Witcher;
using Games.LoDe.Md5;
using Games.NumberGame;
using Games.Keno.TwentyOfEighty;
using Games.TaiXiu.Md5;
using Games.XiDach;
using Microsoft.Extensions.Configuration;
using Platform.Core.Cluster;
using Games.BauCua.Bonus;
using Games.BauCua.Mini;
using Games.Baccarat;
using Games.BatMon;
using Games.HacHong;
using Games.RussianRoulette;
using Games.TamHoa;
using Games.LongTu;
using Games.Plinko;
using Games.DaoVang;
using Games.RongHo.Ktek;
using Games.Sicbo;

namespace Platform.Infrastructure.Hosting;

/// <summary>
/// The wire a portal's client speaks (docs/cong/KE-HOACH-HITCLUB-GO88.md §3.1): its envelope and codecs, its socket and REST logins, its
/// frames. Chosen ONCE, where a host is composed (<see cref="WireDialects.From"/>), from the portal it serves: nothing else asks which one
/// it is — the hosts see only the dialect's interfaces (Platform.Architecture.Tests' PortalNamesTests).
/// </summary>
public enum WireDialect
{
    /// <summary>The Sunwin client, generation A: MessagePack (its default) and JSON (docs/cong/sunwin/README.md).</summary>
    Sunwin,

    /// <summary>
    /// The generation-B "Simms" clients, JSON only (docs/cong/go88/HOP-DONG-DANG-NHAP.md): Hitclub and Go88 share it (docs/cong/README.md §3).
    /// </summary>
    SimmsJson,
}

/// <summary>Which dialect each portal speaks: the portals' one table of it, in the portals' layer (CLAUDE.md §9).</summary>
public static class WireDialects
{
    /// <exception cref="InvalidOperationException">
    /// The portal is in no row of the table: its client's wire was never measured, so no dialect is assumed — the host does not start
    /// (CLAUDE.md rule 16). A new portal is a new row, in the commit that writes its wire.
    /// </exception>
    public static WireDialect Of(Portal portal)
    {
        ArgumentNullException.ThrowIfNull(portal);
        return portal.Name switch
        {
            Portal.Original => WireDialect.Sunwin,
            "hitclub" or "go88" => WireDialect.SimmsJson,
            _ => throw new InvalidOperationException(
                $"{Portal.ConfigurationKey} '{portal}' speaks no known wire: no dialect is set for this portal (WireDialects.Of). Refusing to start."),
        };
    }

    /// <inheritdoc cref="Of"/>
    public static WireDialect From(IConfiguration configuration) => Of(Portal.From(configuration));

    /// <summary>
    /// The games only some portals serve that a portal's hosts serve, by the wire its client speaks (<see cref="PortalGames"/>): the
    /// game host composes these and nothing else of theirs (SocketDialects), the admin pages these alone (portal-games). Sunwin's
    /// client has none; the generation-B clients' Tài Xỉu MD5 (2100, docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md), Lô Đề Siêu Tốc MD5 (2303,
    /// docs/cong/go88/HOP-DONG-LO-DE.md), Keno 2415 (docs/cong/go88/HOP-DONG-KENO.md), Xì Dách AutoDrawTo21 (2422, the Ktek bundle 7994,
    /// docs/cong/go88/HOP-DONG-XI-DACH.md), Bầu Cua Bonus (3012), Bát Môn (601, docs/cong/go88/HOP-DONG-BAT-MON.md), Tam Hoa (602,
    /// docs/cong/go88/HOP-DONG-TAM-HOA.md), Đào Vàng (607, docs/cong/go88/HOP-DONG-DAO-VANG.md), Plinko (608,
    /// docs/cong/go88/HOP-DONG-PLINKO.md), Number Game (609, docs/cong/go88/HOP-DONG-NUMBER-GAME.md), Hắc Hồng (610,
    /// docs/cong/go88/HOP-DONG-HAC-HONG.md), Cò Quay Nga (611, docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md), Long Tu (612,
    /// docs/cong/go88/HOP-DONG-LONG-TU.md), Sicbo Dragon (2407, the Ktek bundle ktek_rng_3998,
    /// docs/cong/go88/HOP-DONG-SICBO-DRAGON.md), Sicbo Super (3407, the Ktek bundle ktek_rng_3932,
    /// docs/cong/go88/HOP-DONG-SICBO-SUPER.md), Baccarat Classic (2420, the Ktek bundle ktek_rng_3997,
    /// docs/cong/go88/HOP-DONG-BACCARAT-3997.md), Bầu Cua Mini (4012, the Ktek bundle ktmn_5998,
    /// docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md), and the cc30 slots (Games.Slots.Cc30), one Ktek bundle each: The Witcher (620,
    /// docs/cong/go88/HOP-DONG-WITCHER.md), Hắc Thoại Ngộ Không (621, docs/cong/go88/HOP-DONG-NGO-KHONG.md), Linh Châu Ất Tỵ (623,
    /// docs/cong/go88/HOP-DONG-LINH-CHAU.md), Ăn Khế Trả Vàng (624,
    /// docs/cong/go88/HOP-DONG-AN-KHE-TRA-VANG.md), Sơn Tinh Thuỷ Tinh (625, docs/cong/go88/HOP-DONG-SON-TINH-THUY-TINH.md), Ngũ Long
    /// (627, docs/cong/go88/HOP-DONG-NGU-LONG.md), Kho Báu Tứ Linh (628, docs/cong/go88/HOP-DONG-KHO-BAU-TU-LINH.md), Cung Hỷ Phát Tài
    /// (629, docs/cong/go88/HOP-DONG-CUNG-HY-PHAT-TAI.md), Bí Mật Cleopatra
    /// (630, docs/cong/go88/HOP-DONG-BI-MAT-CLEOPATRA.md), Nhịp Điệu Sân Cỏ (631, docs/cong/go88/HOP-DONG-NHIP-DIEU-SAN-CO.md), Thỏ
    /// Ngố (632, docs/cong/go88/HOP-DONG-THO-NGO.md), Khủng Long (633, docs/cong/go88/HOP-DONG-KHUNG-LONG.md), Sắc Xuân Chợ Tết
    /// (622, docs/cong/go88/HOP-DONG-SAC-XUAN-CHO-TET.md) and Sư Tử Hộ Vệ (634, docs/cong/go88/HOP-DONG-SU-TU-HO-VE.md); Rồng Hổ
    /// Ktek (2507, the Ktek bundle ktek_rng_3919, docs/cong/go88/HOP-DONG-RONG-HO-3919.md); Kho Báu Aztec (635, the C6
    /// bundle c6_aztec, docs/cong/go88/HOP-DONG-AZTEC.md), whose money is the cc30 slot family's and whose wire is its own.
    /// A new one is a new id here, in the commit that composes it.
    /// </summary>
    public static PortalGames GamesOf(WireDialect dialect) => dialect switch
    {
        WireDialect.Sunwin => PortalGames.None,
        WireDialect.SimmsJson => new PortalGames([TaiXiuMd5Game.GameId, LoDeMd5Game.GameId, TwentyOfEightyGame.GameId, XiDachVariants.AutoDrawTo21GameId,
            BauCuaBonusGame.GameId, BatMonGame.GameId, TamHoaGame.GameId, DaoVangGame.GameId, PlinkoGame.GameId, NumberGameGame.GameId,
            HacHongGame.GameId, RussianRouletteGame.GameId, LongTuGame.GameId, WitcherGame.Gid, NgoKhongGame.Gid, LinhChauGame.Gid,
            SacXuanChoTetGame.Gid, AnKheTraVangGame.Gid, SonTinhThuyTinhGame.Gid, NguLongGame.Gid, TuLinhGame.Gid, CungHyPhatTaiGame.Gid,
            CleopatraGame.Gid, PitchRhythmGame.Gid, ThoNgoGame.Gid, KhungLongGame.Gid, GuardianLionsGame.Gid, BauCuaMiniGame.GameId, SicboVariants.DragonGameId,
            SicboVariants.SuperGameId, BaccaratVariants.ClassicGameId, RongHoKtekVariant.GameId, AztecGame.Gid]),
        _ => throw new InvalidOperationException($"No portal games are set for the wire {dialect}. Refusing to start."),
    };

    /// <summary>
    /// What a portal's balance publisher tells the lobbies, by the wire its client speaks (<see cref="BalancePushPolicy"/>): the
    /// generation-B clients are told every spin of a mini slot (docs/cong/go88/HOP-DONG-MINI-SLOT.md §6), Sunwin's none.
    /// </summary>
    public static BalancePushPolicy BalancePushOf(WireDialect dialect) => dialect switch
    {
        WireDialect.Sunwin => new BalancePushPolicy(PushesSlotSpins: false),
        WireDialect.SimmsJson => new BalancePushPolicy(PushesSlotSpins: true),
        _ => throw new InvalidOperationException($"No balance push policy is set for the wire {dialect}. Refusing to start."),
    };
}
