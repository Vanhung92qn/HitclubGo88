namespace Games.Slots;

/// <summary>One line that paid. <paramref name="Amount"/> excludes the jackpot, which is what the pool holds when the spin commits.</summary>
/// <param name="Line">The line's id as the client names it (<c>lid</c>).</param>
/// <param name="Jackpot">The line that pops the jackpot: it pays nothing else.</param>
public readonly record struct LineWin(int Line, long Amount, bool Jackpot);

/// <summary>What a spin's symbols pay.</summary>
/// <param name="Lines">The lines that paid, by ascending id.</param>
/// <param name="Won">What the lines pay, without the jackpot.</param>
/// <param name="Jackpot">The spin pops the jackpot: at most one line of a spin does.</param>
public sealed record SpinOutcome(IReadOnlyList<LineWin> Lines, long Won, bool Jackpot)
{
    /// <summary>The free spins these symbols award (a big slot's scatters); none for a version without (docs/THIET-KE-SLOT-LON.md Q7).</summary>
    public int FreeSpins { get; init; }

    /// <summary>
    /// What the chain of free spins these symbols award multiplies its pay by (docs/THIET-KE-SLOT-LON.md HT6, HT9), else 1. Only a version
    /// with a chain of its own (<see cref="ISlotMachine.Chain"/>) awards one above 1.
    /// </summary>
    public int FreeSpinMultiplier { get; init; } = 1;

    /// <summary>The bonus symbols on the grid when they open the version's bonus round; zero when they do not (Q9).</summary>
    public int BonusSymbols { get; init; }

    /// <summary>Whether the spin opens the version's bonus round.</summary>
    public bool OpensBonus => BonusSymbols > 0;

    /// <summary>Pays nothing and opens nothing: no line, no pop, no free spin, no bonus round. What an auto-lose draws until.</summary>
    public bool IsBlank => Won == 0 && !Jackpot && FreeSpins == 0 && BonusSymbols == 0;

    /// <summary>
    /// The line that takes the jackpot in place of its pay when the jackpot pays more: Thần Tài WildPops' line of five Wilds where no line pops
    /// (docs/cong/SO-LUAT-NHOM-A.md §22). One of <see cref="Lines"/>, counted in <see cref="Won"/> at its pay; null when no line may, and always
    /// null on a spin that pops. What the jackpot pays is known only where the spin settles: <see cref="AgainstPool"/>.
    /// </summary>
    public LineWin? PoolOrPay { get; init; }

    /// <summary>
    /// The spin as it settles against what a pop would pay now, read with the pool in the spin's transaction (the pool at its seed at the
    /// least, with this spin's contribution): the <see cref="PoolOrPay"/> line pops when that is more than its pay, else the spin stands.
    /// Equal, the line keeps its pay. Pure.
    /// </summary>
    public SpinOutcome AgainstPool(long poolPays)
    {
        if (PoolOrPay is not { } line)
        {
            return this;
        }

        if (Jackpot || line.Jackpot || !Lines.Contains(line))
        {
            // A spin pops once (Q3), and the line is one it pays: anything else is a broken reading, never settled (CLAUDE.md rule 16).
            throw new InvalidOperationException($"Line {line.Line} cannot take the jackpot in place of its pay: the spin pops already or does not pay it.");
        }

        if (poolPays <= line.Amount)
        {
            return this;
        }

        return this with
        {
            Lines = [.. Lines.Select(win => win == line ? new LineWin(line.Line, 0, Jackpot: true) : win)],
            Won = checked(Won - line.Amount),
            Jackpot = true,
            PoolOrPay = null,
        };
    }
}

/// <summary>
/// One version of the family as the store and the wire see it: its stakes, its lines, how it draws and how it reads what it
/// drew. A version is data and a reading of that data; nothing here knows a round, an account or a socket.
/// </summary>
public interface ISlotMachine
{
    /// <summary>The client's gid of this version. The family's own code never names one.</summary>
    short GameId { get; }

    /// <summary>The stakes a player may pick (the client's <c>chip_values</c>), ascending.</summary>
    IReadOnlyList<long> Stakes { get; }

    /// <summary>Each line's row on each reel, indexed by its id. One line of no rows for a version without lines (Mini Poker).</summary>
    IReadOnlyList<IReadOnlyList<int>> Lines { get; }

    /// <summary>What a spin of this stake on these lines costs; null for a stake or lines this version does not take.</summary>
    long? TotalBet(long stake, IReadOnlyList<int> lines);

    /// <summary>A fresh draw of every symbol.</summary>
    IReadOnlyList<short> Draw(IRandomSource random);

    /// <summary>
    /// A fresh draw, told whether it is spending one of the player's free spins. By default the version's plain draw: a version
    /// draws its free spins as its paid ones unless its free spins carry something of their own that the draw alone must say —
    /// Mèo Tài Lộc's ×2 to ×4, which its draw keeps so the spin's row reads back at the multiplier it paid at
    /// (docs/cong/go88/HOP-DONG-SLOT-LON.md §6.8).
    /// </summary>
    IReadOnlyList<short> Draw(IRandomSource random, bool free) => Draw(random);

    /// <summary>A draw that pops the jackpot on one of <paramref name="lines"/>: what an operator's forced pop lays.</summary>
    IReadOnlyList<short> DrawJackpot(IRandomSource random, IReadOnlyList<int> lines);

    /// <summary>
    /// Whether these are symbols an operator may lay for a player's next spin. By default the symbols the version shows, for a
    /// version whose whole draw is the grid an operator lays. Mèo Tài Lộc's lays the opening grid alone
    /// (<see cref="Complete"/>).
    /// </summary>
    bool AcceptsOrder(IReadOnlyList<short> laid) => Accepts(laid);

    /// <summary>
    /// What an operator laid, made into a draw of this version: by default what was laid, which <see cref="Accepts"/> already
    /// takes. A version that draws more than an operator lays draws the rest here, and what comes back must be a draw
    /// <see cref="Accepts"/> takes — the chooser demands it of every forced spin.
    /// </summary>
    /// <param name="free">Whether the spin spends one of the player's free spins, as <see cref="Draw(IRandomSource, bool)"/>.</param>
    IReadOnlyList<short> Complete(IRandomSource random, IReadOnlyList<short> laid, bool free) => laid;

    /// <summary>Whether these are symbols this version can show: the right count, each one its place may hold.</summary>
    bool Accepts(IReadOnlyList<short> symbols);

    /// <summary>What these symbols pay at this stake on these lines. Pure: the same arguments always read the same.</summary>
    SpinOutcome Evaluate(IReadOnlyList<short> symbols, long stake, IReadOnlyList<int> lines);

    /// <summary>The "Loại" column of the ranking (<c>description</c>): always text, for the client calls toString() on it.</summary>
    string Describe(IReadOnlyList<short> symbols, bool jackpot);

    /// <summary>
    /// The "Loại" of a spin that may have opened a bonus round: the version's own words for it, where its ranking ranks the whole
    /// spin. By default the words of <see cref="Describe(IReadOnlyList{short}, bool)"/>.
    /// </summary>
    string Describe(IReadOnlyList<short> symbols, bool jackpot, bool bonus) => Describe(symbols, jackpot);

    /// <summary>
    /// These symbols in the order this version's history detail lays them (<c>fetchSlotMachineHistory</c>'s <c>symbols</c>):
    /// the detail fills its cells in its own order, which need not be the order of a spin's <c>sbs</c>.
    /// </summary>
    IReadOnlyList<short> HistorySymbols(IReadOnlyList<short> symbols);

    /// <summary>The bonus round a spin of this version may open; null for a version without one (the mini slots).</summary>
    ISlotBonus? Bonus => null;

    /// <summary>The X2 a win of this version may be gambled on; null for a version without one.</summary>
    Gamble? Gamble => null;

    /// <summary>Whether this version's scatters award free spins, kept for the player per stake (docs/THIET-KE-SLOT-LON.md Q7).</summary>
    bool HasFreeSpins => false;

    /// <summary>
    /// The chain this version's free spins play, with symbols, a pay table and sticky Wilds of its own (docs/THIET-KE-SLOT-LON.md HT7–HT9);
    /// null for a version whose free spins are drawn and read as its paid ones.
    /// </summary>
    IFreeSpinChain? Chain => null;

    /// <summary>
    /// Whether the jackpot bots spin this version (docs/THIET-KE-MINI-SLOT.md §12): every version, the big slots since their second
    /// batch (docs/THIET-KE-SLOT-LON.md §19, BS1). A bot's spin never pops and never awards free spins (<see cref="SpinLevers"/>).
    /// </summary>
    bool JackpotBots => true;
}

/// <summary>Every version of the family this server runs. Another version joins here, and nowhere else in the family.</summary>
public static class SlotMachines
{
    public static IReadOnlyList<ISlotMachine> All { get; } =
    [
        new MiniPoker.MiniPokerMachine(),
        new KimCuong.AnyTwo.KimCuongAnyTwoMachine(KimCuongAnyTwoGid),
        new ThanTai.WildPops.ThanTaiWildPopsMachine(ThanTaiWildPopsGid),
        new TayDuKy.TayDuKyMachine(TayDuKyGid),
        new MeoTaiLoc.MeoTaiLocMachine(MeoTaiLocGid),
    ];

    /// <summary>
    /// Kim Cương as the Hitclub and Go88 clients play it: the canonical id the lead registered (docs/cong/README.md §5). Their clients
    /// send 202, which their wire maps to this id; the Sunwin wire serves no such game.
    /// </summary>
    public const short KimCuongAnyTwoGid = 2202;

    /// <summary>
    /// Thần Tài as the Hitclub and Go88 clients play it (docs/cong/SO-LUAT-NHOM-A.md §22): the canonical id the lead registered (docs/cong/README.md
    /// §5). No wire serves it yet: the generation-B big slots are the dialect's to wire; the Sunwin wire serves no such game.
    /// </summary>
    public const short ThanTaiWildPopsGid = 2204;

    /// <summary>
    /// Tây Du Ký as the Hitclub and Go88 clients play it (docs/cong/go88/HOP-DONG-SLOT-LON.md §4): the canonical id the lead registered
    /// (docs/cong/README.md §5). Their clients send 218, which their wire maps to this id. It is not Sunwin's Avenger, whose gid is
    /// also 218 and whose free spins, Free pays and line order differ (Games.Slots/Avenger): its own version, its own id.
    /// </summary>
    public const short TayDuKyGid = 606;

    /// <summary>
    /// Mèo Tài Lộc as the Hitclub and Go88 clients play it (docs/cong/go88/HOP-DONG-SLOT-LON.md §6): the canonical id the lead
    /// registered for it (ticket 31, 2026-12-27). Their clients send 224, which their wire maps to this id; the Sunwin wire serves
    /// no such game.
    /// </summary>
    public const short MeoTaiLocGid = 605;

    /// <summary>The machine of a gid; null for one this family does not run.</summary>
    public static ISlotMachine? Of(long gameId) => All.FirstOrDefault(machine => machine.GameId == gameId);
}

/// <summary>Money of a pay rate: rates are whole parts in ten thousand (CLAUDE.md rule 8).</summary>
public static class PayRates
{
    public const int Scale = 10_000;

    /// <summary>
    /// <paramref name="stake"/> × <paramref name="rateBp"/> ÷ <see cref="Scale"/>, exact. Every rate of a table meets every
    /// stake of its version on a whole amount (the tables' tests hold them to it); one that does not is a broken table,
    /// never a rounding that would make money vanish.
    /// </summary>
    public static long Pay(long stake, long rateBp)
    {
        var amount = checked(stake * rateBp);
        if (amount % Scale != 0)
        {
            throw new InvalidOperationException($"The rate {rateBp} does not meet the stake {stake} on a whole amount.");
        }

        return amount / Scale;
    }
}

/// <summary>The rows, reels and lines of a version whose symbols lie on a grid: <c>symbols[row * reels + reel]</c>.</summary>
public static class LineGrid
{
    public const int Rows = 3;

    /// <summary>The symbol of a reel and a row, in the order the client lays them (KimCuong_SlotMachineCmp.ts:74, DragonBall_SlotMachineCmp.ts:58).</summary>
    public static short Cell(IReadOnlyList<short> symbols, int reels, int reel, int row)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        return symbols[row * reels + reel];
    }

    /// <summary>Lines the client may name: at least one, none twice, each a line of the version.</summary>
    public static bool AreLines(IReadOnlyList<int> lines, int count)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Count > 0 && lines.Count <= count && lines.All(line => line >= 0 && line < count) && lines.Distinct().Count() == lines.Count;
    }

    /// <summary>A fresh draw of every cell: each reel's table, for each of its rows.</summary>
    public static short[] Draw(IReadOnlyList<WeightedSymbols> reels, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(reels);
        ArgumentNullException.ThrowIfNull(random);
        var symbols = new short[Rows * reels.Count];
        for (var row = 0; row < Rows; row++)
        {
            for (var reel = 0; reel < reels.Count; reel++)
            {
                symbols[row * reels.Count + reel] = reels[reel].Draw(random);
            }
        }

        return symbols;
    }

    /// <summary>How many cells, anywhere on the grid, show the symbol: a scatter's or a bonus symbol's count (docs/THIET-KE-SLOT-LON.md §3).</summary>
    public static int Count(IReadOnlyList<short> symbols, short symbol)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        var count = 0;
        foreach (var cell in symbols)
        {
            count += cell == symbol ? 1 : 0;
        }

        return count;
    }

    /// <summary>Whether a grid has one symbol per cell, each one its reel holds.</summary>
    public static bool Accepts(IReadOnlyList<WeightedSymbols> reels, IReadOnlyList<short> symbols)
    {
        ArgumentNullException.ThrowIfNull(reels);
        ArgumentNullException.ThrowIfNull(symbols);
        if (symbols.Count != Rows * reels.Count)
        {
            return false;
        }

        for (var at = 0; at < symbols.Count; at++)
        {
            if (!reels[at % reels.Count].Holds(symbols[at]))
            {
                return false;
            }
        }

        return true;
    }
}
