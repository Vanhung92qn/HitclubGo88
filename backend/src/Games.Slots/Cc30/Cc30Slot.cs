namespace Games.Slots.Cc30;

/// <summary>
/// The commands that move a play session (docs/HOP-DONG-SLOT-CC30.md §2.1), by what the client sends: a paid spin opens a
/// session, every later step of it is one of the others. The client numbers the session's frames 1, 2, 3… (<c>v</c>).
/// </summary>
public enum PlayCommand : short
{
    /// <summary><c>ng</c>: the paid spin that opens a session.</summary>
    NormalSpin = 1,

    /// <summary><c>fo</c>: the player's choice among the free options.</summary>
    FreeSpinOption = 2,

    /// <summary><c>fg</c>: a free spin, of whatever free game the session plays.</summary>
    FreeSpin = 3,

    /// <summary><c>mg</c>: one pick of a mini game.</summary>
    MiniGame = 4,

    /// <summary>
    /// <c>rg</c>: a respin. What it does is the version's. Like <see cref="FreeSpin"/>, it may pay and may pop, and never feeds a pool
    /// nor charges the wallet.
    /// </summary>
    Respin = 5,

    /// <summary>
    /// <c>gg</c>: one round of a gamble on what the player's last session paid. Unlike every other command here it OPENS a
    /// session — its own, of one step, finished the moment it is answered — so it is the second command a step may carry at
    /// version 1. It charges the wallet the stake and may pay twice it; it never feeds a pool and never pops one
    /// (docs/cong/go88/THIET-KE-SLOT-BI-MAT-CLEOPATRA.md §8, lead 2026-12-27).
    /// </summary>
    GambleSpin = 6,
}

/// <summary>An operator's order for a player's next paid spin of a version (docs/TINH-NANG-CHO-PHEP.md); the version reads its kind.</summary>
/// <param name="Kind">One of the version's order kinds.</param>
/// <param name="Tier">The jackpot an order names, for a kind that names one.</param>
public sealed record Cc30SlotOrder(short Kind, JackpotTier? Tier);

/// <summary>
/// A grid one step of a play session showed, as an operator's page draws it (docs/cong/go88/THEM-SLOT-KTEK.md §6). Only numbers
/// leave here: the page draws them with the art it declares for the version, so no version's own JSON ever reaches a browser.
/// </summary>
/// <param name="Reels">How many reels the grid shows.</param>
/// <param name="Rows">
/// How many rows the TALLEST reel shows. A version whose reels are not all the same height (Ngũ Long 9987's free game is
/// [3, 4, 4, 4, 3]; 9906 is [2, 3, 4, 4, 3, 2] over six reels) says the tallest here and fills the cells that are not there with
/// <see cref="Cc30SlotGrid.NoCell"/>, so the grid stays a rectangle and one index means one cell everywhere.
/// </param>
/// <param name="Cells">
/// The cells by reel, <paramref name="Rows"/> a reel, in the version's own symbol codes: cell (reel, row) is
/// <c>Cells[(reel * Rows) + row]</c>, row 0 at the top. <see cref="Cc30SlotGrid.NoCell"/> for a cell the reel does not have.
/// </param>
/// <param name="Lit">The cells a win covers, ascending, each once. Never a cell that is not there.</param>
/// <param name="Marks">
/// The cells carrying the version's sub-symbol (the Witcher's twin swords, which pop the jackpot), ascending; empty for a version
/// that shows none. Never a cell that is not there.
/// </param>
/// <param name="Free">Whether this grid is a free spin's rather than the paid spin's.</param>
/// <param name="Gilt">
/// Of the cells in <paramref name="Marks"/>, the ones the version marks a SECOND way — Kho Báu Aztec's gold boxes, which turn
/// into a Wild when they win, against its silver ones, which only turn gold (docs/cong/go88/THIET-KE-SLOT-AZTEC.md §3). Null or
/// empty for every version that marks its cells one way only, which is all the rest; a page that knows nothing of it draws the
/// marks as it always did.
/// </param>
public sealed record Cc30SlotGrid(
    int Reels,
    int Rows,
    IReadOnlyList<short> Cells,
    IReadOnlyList<int> Lit,
    IReadOnlyList<int> Marks,
    bool Free,
    IReadOnlyList<int>? Gilt = null)
{
    /// <summary>
    /// 🔴 The code of a cell a reel does not have, for a version whose reels are not all the same height. A page draws nothing
    /// there and centres what the reel does hold; no symbol of any version may take this code.
    /// </summary>
    public const short NoCell = 0;
}

/// <summary>What a paid spin meets, read in its transaction (docs/THIET-KE-SLOT-CC30.md §9): an order first, then the auto-lose.</summary>
/// <param name="Order">The order this spin consumes; null when none waits, or the one waiting does not fit this spin's bet.</param>
/// <param name="AutoLoseBp">The game's auto-lose, in parts of ten thousand of its paid spins.</param>
public sealed record Cc30SlotLevers(Cc30SlotOrder? Order, int AutoLoseBp)
{
    public static readonly Cc30SlotLevers None = new(null, 0);
}

/// <summary>One step of a play session: what the store books and keeps, and what the version's frame tells.</summary>
/// <param name="Won">What the house pays into the wallet in this step, without the pool of a pop.</param>
/// <param name="Pop">The jackpot this step pops, with what the house adds on top of its pool; null for none.</param>
/// <param name="Next">The command the session waits for now; null when this step finished it.</param>
/// <param name="State">The session as the version needs it for its next step: the version's own JSON, kept by the store as it is.</param>
/// <param name="Shown">What the step shows: the version's own JSON, from which its frame is built, the first time and on a resend alike.</param>
/// <param name="Source">Where a paid spin's outcome came from; <see cref="OutcomeSource.Drawn"/> for a later step.</param>
/// <param name="Carry">
/// What the player carries of the session's bet level after this step (<see cref="Cc30SlotCarries"/>), the version's own JSON the
/// store keeps in the step's own transaction; null when the step leaves it as it was, and always for a version that carries nothing.
/// </param>
/// <param name="OrderWaits">
/// A paid spin that was given an order and did not finish it: the order stays waiting, for the player's next paid spin it fits.
/// </param>
public sealed record Cc30SlotStep(
    long Won, JackpotPop? Pop, PlayCommand? Next, string State, string Shown, OutcomeSource Source, string? Carry = null, bool OrderWaits = false);

/// <summary>
/// What a player carries of a version from one session to the next, by bet level (docs/THIET-KE-SLOT-CC30.md): the version's own
/// JSON, as a step's <see cref="Cc30SlotStep.Carry"/> left it; a level the player never played has none, and the version knows what
/// that level starts from. Na Tra carries nothing.
/// </summary>
public sealed class Cc30SlotCarries
{
    private readonly Dictionary<int, string> _byBetLevel;

    public Cc30SlotCarries(IReadOnlyDictionary<int, string> byBetLevel)
    {
        ArgumentNullException.ThrowIfNull(byBetLevel);
        _byBetLevel = new Dictionary<int, string>(byBetLevel);
    }

    /// <summary>A player who carries nothing of the version: every level as it starts.</summary>
    public static Cc30SlotCarries None { get; } = new(new Dictionary<int, string>());

    /// <summary>The bet levels the player carries something of.</summary>
    public IEnumerable<int> BetLevels => _byBetLevel.Keys.Order();

    /// <summary>What the player carries of this bet level; null for a level they carry nothing of.</summary>
    public string? Of(int betLevel) => _byBetLevel.TryGetValue(betLevel, out var carry) ? carry : null;
}

/// <summary>
/// One version of the cc30 slot family as the session store sees it: its service, bets and jackpots, and the steps of its
/// play sessions. Nothing here knows an account, a socket or a clock (CLAUDE.md §8); every version is data and a reading of it.
/// </summary>
public interface ICc30Slot
{
    /// <summary>The client's <c>GAME_ID</c>, which is the cc30 service the frames carry (<c>sId</c>).</summary>
    string ServiceId { get; }

    /// <summary>The client's gid of this version. The family's own code never names one.</summary>
    short GameId { get; }

    BetLadder Bets { get; }

    JackpotLadder Jackpots { get; }

    /// <summary>
    /// What a player carries as trial play begins: what the client shows as it enters trial play, so that its first trial spin starts
    /// from what it shows. Nothing for a version that carries nothing.
    /// </summary>
    Cc30SlotCarries TrialCarries { get; }

    /// <summary>
    /// The bet whose pools a paid spin of <paramref name="bet"/> plays for: its <see cref="CoinBet.BetLevel"/> is the pool row the spin
    /// moves (<c>game.cc30_slot_pool.bet_level</c>, and the session's <c>pool_level</c>), and its <see cref="CoinBet.Coin"/> prices their
    /// seeds (<see cref="JackpotLadder.Seed"/>). The family keeps a pool at every bet level, so the default is the bet itself. Two kinds of
    /// version answer otherwise:
    /// <list type="bullet">
    /// <item>one whose client reads ONE jackpot key — and whose jackpot channel is shared by every level, so a key cannot carry a number of
    /// one of them — answers the same bet always, and has that one pool (the Witcher: docs/cong/go88/HOP-DONG-WITCHER.md §7);</item>
    /// <item>one whose client keys its pools by something other than the bet level answers a bet of that key: Ngũ Long's are keyed by the
    /// EXTRA level, and its answer carries that level with the coins that level stakes, so the seeds climb with it.</item>
    /// </list>
    /// What a spin FEEDS the pool is always a share of what it really staked, never of this.
    /// </summary>
    CoinBet PoolBet(CoinBet bet) => bet;

    /// <summary>
    /// The orders an operator may give this version, in the order a page should offer them: every one of them fits at least one of
    /// the version's bets (<see cref="Fits"/>), so none can wait for a spin that never comes. A version declares its own; the family
    /// has no list of its own, because a kind means whatever the version reads it as.
    /// </summary>
    IReadOnlyList<Cc30SlotOrder> Orders { get; }

    /// <summary>Whether an order can be laid on a paid spin of this bet. One that cannot waits for a spin it fits.</summary>
    bool Fits(Cc30SlotOrder order, CoinBet bet);

    /// <summary>
    /// The grid a step of this version showed, read back from the <see cref="Cc30SlotStep.Shown"/> the version itself wrote: what an
    /// operator's page draws. Null for a step that shows no grid (a pick of a mini game, a choice among free options). Pure.
    /// </summary>
    /// <remarks>
    /// A grid is a rectangle of <see cref="Cc30SlotGrid.Reels"/> × <see cref="Cc30SlotGrid.Rows"/>, and the SHOWN grid's shape, not
    /// the version's usual one: a version whose free game is taller than its paid spin says each grid's own. Reels of different
    /// heights fill what is not there with <see cref="Cc30SlotGrid.NoCell"/>.
    /// </remarks>
    /// <param name="shown">A <see cref="Cc30SlotStep.Shown"/> of this version, whole or with what a player may not yet see cut out.</param>
    Cc30SlotGrid? ReadGrid(string shown);

    /// <summary>
    /// The paid spin that opens a session, by a player who carries this of the version: every level's, read in the spin's transaction
    /// (a frame may tell them all). An order in the levers must fit the bet (<see cref="Fits"/>); the step says whether it finished it
    /// (<see cref="Cc30SlotStep.OrderWaits"/>).
    /// </summary>
    Cc30SlotStep Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random);

    /// <summary>A later step of an open session; null when the session does not wait for this command, or the argument is not one it takes.</summary>
    /// <param name="state">The <see cref="Cc30SlotStep.State"/> of the session's last step.</param>
    /// <param name="argument">The command's argument: the option of <c>fo</c>, the cell of <c>mg</c>; 0 for a command without one.</param>
    Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random);
}

/// <summary>
/// A version whose client gambles what a finished session paid (<c>gg</c>, <see cref="PlayCommand.GambleSpin"/>): the round
/// stakes that payment and keeps twice it or nothing. Only a version that declares this is ever asked one; for every other, a
/// <c>gg</c> is a request the family does not serve.
/// <para>
/// A round is a session of its own, so the chain is read off the PREVIOUS session: how much it left and how many rounds it has
/// used. The store reads both under the player's main account lock, which is the only place that can hold one win to one round
/// (CLAUDE.md §3.1 rule 11).
/// </para>
/// </summary>
public interface ICc30SlotGamble
{
    /// <summary>
    /// What the next round of the chain may stake, read from the session it follows: what that session paid, where the version
    /// will take it. 0 for a session that leaves nothing to gamble - one still open, one that paid nothing, one whose rounds are
    /// used, or a payment the version will not double.
    /// </summary>
    /// <param name="state">The <see cref="Cc30SlotStep.State"/> of that session's last step.</param>
    /// <param name="won">Everything that session paid into the wallet.</param>
    long StakeOf(string state, long won);

    /// <summary>
    /// One round: the stake out of the wallet and twice it or nothing back, finished the moment it is answered
    /// (<see cref="Cc30SlotStep.Next"/> null, always). Null for a round the version does not offer - a hand it does not know, a
    /// stake it will not take, or a chain with no round left.
    /// </summary>
    /// <param name="bet">The bet of the session the stake came from: the round is booked at that level.</param>
    /// <param name="stake">What <see cref="StakeOf"/> said, which is what the store charges.</param>
    /// <param name="previous">The <see cref="Cc30SlotStep.State"/> of the session the round follows.</param>
    /// <param name="chosen">The choice the player made, as their client sends it.</param>
    Cc30SlotStep? Gamble(CoinBet bet, long stake, string previous, Cc30SlotLevers levers, int chosen, IRandomSource random);
}

/// <summary>Every version of the family this server runs. Another version joins here, and nowhere else in the family.</summary>
public static class Cc30Slots
{
    public static IReadOnlyList<ICc30Slot> All { get; } =
    [
        new Games.Slots.Witcher.WitcherGame(),
        new Games.Slots.NgoKhong.NgoKhongGame(),
        new Games.Slots.LinhChau.LinhChauGame(),
        new Games.Slots.AnKheTraVang.AnKheTraVangGame(),
        new Games.Slots.SonTinhThuyTinh.SonTinhThuyTinhGame(),
        new Games.Slots.NguLong.NguLongGame(),
        new Games.Slots.TuLinh.TuLinhGame(),
        new Games.Slots.CungHyPhatTai.CungHyPhatTaiGame(),
        new Games.Slots.PitchRhythm.PitchRhythmGame(),
        new Games.Slots.ThoNgo.ThoNgoGame(),
        new Games.Slots.Cleopatra.CleopatraGame(),
        new Games.Slots.KhungLong.KhungLongGame(),
        new Games.Slots.SacXuanChoTet.SacXuanChoTetGame(),
        new Games.Slots.GuardianLions.GuardianLionsGame(),
        new Games.Slots.Aztec.AztecGame(),
    ];

    /// <summary>The version of a gid; null for one this family does not run.</summary>
    public static ICc30Slot? Of(long gameId) => All.FirstOrDefault(slot => slot.GameId == gameId);
}
