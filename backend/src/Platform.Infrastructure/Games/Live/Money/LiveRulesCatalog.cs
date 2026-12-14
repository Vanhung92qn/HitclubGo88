using Platform.Core.Live;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>The rules of each live game the money layer settles and admits bets by (docs/THIET-KE-LIVE.md §5.12).</summary>
public interface ILiveRulesCatalog
{
    /// <summary>The rules of a live game, or null when its lane has not given them yet: that game opens no round of ours.</summary>
    ILiveRules? RulesOf(short gameId);
}

/// <summary>
/// The nine live games' rules, each added by its game lane — ONE line per game, the rules living in the family's version folder
/// (docs/HUONG-DAN-VIET-GAME-LIVE.md): e.g. <c>[305] = new global::Games.TaiXiu.Live.TaiXiuLiveRules(),</c> — <c>global::</c>, since
/// in this namespace <c>Games.TaiXiu</c> means Platform.Infrastructure.Games.TaiXiu (CS0234). A game not listed opens no
/// round: no rules, nothing to settle on, nothing taken.
/// </summary>
public sealed class LiveRulesCatalog : ILiveRulesCatalog
{
    private static readonly IReadOnlyDictionary<short, ILiveRules> All = new Dictionary<short, ILiveRules>
    {
        // The game lanes add their game here, in gid order.
        [320] = new global::Games.RongHo.Live.RongHoLiveRules(),
        [323] = new global::Games.BauCua.Live.BauCuaLiveRules(),
        [306] = new global::Games.XocDia.Live.XocDiaLiveRules(),
        [305] = new global::Games.TaiXiu.Live.TaiXiuLiveRules(),
        [321] = new global::Games.XocDia.C5Live.XocDiaC5LiveRules(),
        [322] = new global::Games.Sicbo.Live.SicboLiveRules(),
        [324] = new global::Games.Baccarat.Live.BaccaratLiveRules(),
        [327] = new global::Games.TaiXiu.C5Jackpot.TaiXiuC5JackpotRules(),
        [328] = new global::Games.Baccarat.LongBao.BaccaratLongBaoRules(),
        [329] = new global::Games.XocDia.C5Jackpot.XocDiaC5JackpotRules(),
        [313] = new global::Games.Volta.Classic.VoltaClassicRules(),
        [325] = new global::Games.Volta.Balance.VoltaBalanceRules(),
        [435] = new global::Games.Roulette.Live.RouletteLiveRules(),
        // The gen-B portals' versions (docs/cong/THIET-KE-LIVE-DOI-B.md, step L2b): played on the HITCLUB dealer tables, switches closed (V587).
        [2305] = new global::Games.TaiXiu.LiveBigSmall.TaiXiuLiveBigSmallRules(),
        [2306] = new global::Games.XocDia.LiveSevenGates.XocDiaLiveSevenGatesRules(),
    };

    public ILiveRules? RulesOf(short gameId) => All.GetValueOrDefault(gameId);
}
