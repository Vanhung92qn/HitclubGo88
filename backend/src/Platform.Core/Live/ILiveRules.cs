namespace Platform.Core.Live;

/// <summary>
/// The pure rules of one live game version (docs/THIET-KE-LIVE.md §5.12): the gates its players bet on, what a bet on each returns
/// under the Dealer's result as <c>game.live_round</c> stores it, and the limits of a bet. No I/O, no clock, no randomness — the
/// result comes from the Dealer. A game lane implements it in its family's version folder (305 <c>Games.TaiXiu/Live</c>, 327
/// <c>Games.TaiXiu/C5Jackpot</c>, 306 <c>Games.XocDia/Live</c>, 321 <c>Games.XocDia/C5Live</c>, 329 <c>Games.XocDia/C5Jackpot</c>,
/// 323 <c>Games.BauCua/Live</c>, 322 <c>Games.Sicbo/Live</c>, 320 <c>Games.RongHo/Live</c>, 324 <c>Games.Baccarat/Live</c>) and
/// names it in the catalog the money layer reads. It lives in Platform.Core because a rule project may reference Platform.Core
/// alone (Platform.Architecture.Tests).
/// </summary>
public interface ILiveRules
{
    /// <summary>The client's gid this version is played under (one of the nine).</summary>
    short GameId { get; }

    /// <summary>
    /// The gates a bet may name, as the money layer stores them (<c>game.live_bet.gate</c>, 1..999): the lane maps its wire names
    /// (<c>BIG</c>, <c>chicken</c>, <c>banker</c>…) to these and back.
    /// </summary>
    IReadOnlyList<short> Gates { get; }

    /// <summary>The limits of one player's bets in one round.</summary>
    LiveStakeLimits Limits { get; }

    /// <summary>
    /// Groups of gates a player may not mix in one round (e.g. both sides of an even bet); empty when there is none. A player who
    /// holds one gate of a group is refused any other gate of it.
    /// </summary>
    IReadOnlyList<IReadOnlyList<short>> ExclusiveGates { get; }

    /// <summary>
    /// What one bet on each gate returns under the Dealer's <paramref name="resultRaw"/>, in basis points of its stake, the stake
    /// included: 0 lost, 10 000 the stake back, 19 500 a win of 0.95 to 1. Every gate of <see cref="Gates"/> has its value. Null
    /// when <paramref name="resultRaw"/> is not a result of this game: the round is then refunded, never paid on a guess.
    /// </summary>
    IReadOnlyDictionary<short, int>? Returns(string resultRaw);

    /// <summary>The rake on the WIN part of a winning bet, in basis points (0: none — the owner's choice of 2026-11-12).</summary>
    int RakeBp { get; }

    /// <summary>A gate's name for the player's profile history (Vietnamese, as the game says it).</summary>
    string GateWords(short gate);

    /// <summary>The Dealer's result for the profile history (Vietnamese, as the game shows it).</summary>
    string ResultWords(string resultRaw);
}

/// <summary>
/// The jackpot rule of a live game whose Dealer's table has one (Sunwin's Tài Xỉu Live 305 and Xóc Đĩa Live 306, and the C5 jackpot tables
/// Baccarat 324, Tài Xỉu JP 327 and Xóc Đĩa JP 329; docs/THIET-KE-LIVE.md §5.14): the gates of OUR table a pop is shared on, and where the
/// pool is read from. The lane's rules implement it beside <see cref="ILiveRules"/>; a game whose rules do not has no jackpot. Pure.
/// </summary>
public interface ILiveJackpotRules
{
    /// <summary>
    /// The gates the jackpot pops on under the Dealer's <paramref name="resultRaw"/> and its jackpot result <paramref name="jackpotRaw"/>
    /// (Sunwin's jackpotResultRaw: "3,4" for Tài Xỉu, "5,3,2,1" for Xóc Đĩa; a C5 table's slot: "6,6" for Tài Xỉu JP, or a placeholder for a
    /// slotless table like Baccarat), each a gate of <see cref="ILiveRules.Gates"/>; empty when it does not pop. Null when either string is
    /// not one of this game's: nothing is shared on a guess.
    /// </summary>
    IReadOnlyList<short>? PoppedGates(string resultRaw, string jackpotRaw);

    /// <summary>
    /// Where a pop's pool — the whole amount shared among those on the popped gates by stake — is read from the round's mirror. Sunwin's own
    /// tables FIX the jackpot when the round opens (1955) and announce the same at its result (1956): the pool is the amount the round OPENED
    /// with (<c>jackpot_amount</c>), and open and result must agree (a disagreement is a contradiction upstream — nothing is paid). A C5
    /// table's jackpot is a progressive METER that ticks up through the betting and is frozen at the lock: the open meter is not the pool, so
    /// the pool is the amount at the RESULT (the 104 frame's <c>jackpotAmount</c>, recorded as <c>jackpot_amount_at_result</c>), and the open
    /// meter is not compared with it. The default is Sunwin's; a C5 table's rules say <see cref="LiveJackpotPoolSource.ResultAmount"/>.
    /// </summary>
    LiveJackpotPoolSource PoolSource => LiveJackpotPoolSource.OpenAmount;

    /// <summary>
    /// Whether the upstream's pop flag on this round (<c>is_jackpot</c>) marks something of its slot that is NOT a pop of the jackpot, so the
    /// rules naming no gate there is expected, not a pop missed. Xóc Đĩa JP 329 raises <c>isJackpot</c> when its slot's three reels show one
    /// NUMBER and the bowl wins the bonus gate (<c>"5,5,5,1_red"</c> on "1"; 7 rounds of the prod mirror 17–18/11, none in the upstream's pop
    /// history 117): the slot's multiplier on that gate, no tier — only three reels on one tier's key pop one. Read by the reconciliation's
    /// notice of the upstream and the rules apart, never by the money: a round pays on <see cref="PoppedGates"/> alone. Default: no such flag.
    /// </summary>
    bool FlagIsNotAPop(string resultRaw, string jackpotRaw) => false;
}

/// <summary>Where a pop's pool is read from the round's mirror (<see cref="ILiveJackpotRules.PoolSource"/>).</summary>
public enum LiveJackpotPoolSource
{
    /// <summary>
    /// The amount the round OPENED with (<c>game.live_round.jackpot_amount</c>), which must equal the amount at its result, else nothing is
    /// paid: Sunwin's Tài Xỉu Live 305 and Xóc Đĩa Live 306, whose jackpot is fixed per round.
    /// </summary>
    OpenAmount = 0,

    /// <summary>
    /// The amount at the round's RESULT (<c>game.live_round.jackpot_amount_at_result</c>), the progressive meter frozen at the lock; the open
    /// meter ticks and is not compared with it: a C5 jackpot table (Baccarat 324, Tài Xỉu JP 327, Xóc Đĩa JP 329).
    /// </summary>
    ResultAmount = 1,
}

/// <summary>
/// The limits of one player's bets in one round of a live game: each line of a request at least <see cref="LeastBet"/> and a whole
/// number of <see cref="StakeUnit"/>; the player's total on one gate at most <see cref="MostPerGate"/>, on the round at most
/// <see cref="MostPerRound"/>.
/// </summary>
public sealed record LiveStakeLimits(long LeastBet, long StakeUnit, long MostPerGate, long MostPerRound)
{
    /// <summary>Whether these limits can be played under at all (positive, ordered, within the JavaScript-safe range).</summary>
    public bool AreSound =>
        StakeUnit >= 1 && LeastBet >= StakeUnit && LeastBet % StakeUnit == 0
        && MostPerGate >= LeastBet && MostPerRound >= MostPerGate && MostPerRound <= Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount;
}
