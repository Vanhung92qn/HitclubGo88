using System.Text.Json;
using Games.Slots.Cc30;

namespace Games.Slots.Frankenstein;

/// <summary>Where a Frankenstein session stands: what it waits for.</summary>
public enum FrankensteinPhase : short
{
    Finished = 0,

    /// <summary>A free game: waiting for a free spin (<c>fg</c>).</summary>
    FreeGame = 2,

    /// <summary>A free spin's Mini pins held: waiting for a respin (<c>rg</c>).</summary>
    Respin = 8,
}

/// <summary>A free game between its steps (FK1, FK4).</summary>
/// <param name="Left">Free spins left to play (<c>fRe</c>): a respin spends none.</param>
/// <param name="Total">Free spins the game has (<c>fta</c>): its 10, no retrigger.</param>
/// <param name="Played">Free spins played.</param>
/// <param name="WonCoins">What the game paid so far, in line bets, its pools left out (<c>fa</c>).</param>
/// <param name="SpinCoins">What the free spin in play paid so far with its respins, in line bets, its pool left out (<c>cfa</c>).</param>
/// <param name="JackpotAt">The free spin whose respins an order's GRAND fills the grid at, from 1; null for a game as drawn.</param>
public sealed record FrankensteinFree(int Left, int Total, int Played, long WonCoins, long SpinCoins, int? JackpotAt);

/// <summary>A Frankenstein play session between its steps.</summary>
/// <param name="BetLevel">The session's bet level.</param>
/// <param name="Matrix">The last step's grid: the Mini pins a respin holds, and what a join that resumes the session shows.</param>
/// <param name="Megas">The Mega pins of <see cref="Matrix"/>: the paid spin's; none on a free spin's grid.</param>
/// <param name="Free">The free game in play, or the one the step finished; null for a session that opened none.</param>
/// <param name="Respins">The respins the session was given in all (<c>rta</c>): every frame after the first carries it.</param>
/// <param name="Chain">The respins of the chain in play played so far: 0 while its free spin waits for the first.</param>
/// <param name="JackpotChain">The chain in play is an order's: each respin brings a pin, to a grid of pins.</param>
public sealed record FrankensteinSession(
    int BetLevel, FrankensteinPhase Phase, IReadOnlyList<FrankensteinSymbol> Matrix, IReadOnlyList<FrankensteinMega> Megas, FrankensteinFree? Free, int Respins, int Chain, bool JackpotChain);

/// <summary>What one step of a Frankenstein session shows: the frame is built from this alone, the first time and on a resend alike.</summary>
/// <param name="Matrix">The step's grid (<c>mx</c>).</param>
/// <param name="Megas">Its Mega pins (<c>fBi</c>, <c>hBi</c>).</param>
/// <param name="Respun">The cells a respin drew again (<c>nIr</c>: the <c>rSi</c> of the step before); none for a spin.</param>
/// <param name="LineCoins">What the step's lines paid, in line bets: none on a respin (FK2).</param>
/// <param name="CashCoins">The instant cash the step paid, in line bets (<c>icAmt</c>).</param>
/// <param name="Jackpot">The step popped the level's GRAND: a grid of pins.</param>
/// <param name="FreeSpinsWon">The free spins the step won: 10 at the paid spin of a whole Mega pin.</param>
/// <param name="After">The session after the step.</param>
public sealed record FrankensteinShown(
    PlayCommand Command,
    IReadOnlyList<FrankensteinSymbol> Matrix,
    IReadOnlyList<FrankensteinMega> Megas,
    IReadOnlyList<int> Respun,
    long LineCoins,
    long CashCoins,
    bool Jackpot,
    int FreeSpinsWon,
    FrankensteinSession After)
{
    /// <summary>What the step paid into the wallet, in line bets, its pool left out (<c>wa</c>: the lines and the instant cash).</summary>
    public long WonCoins => checked(LineCoins + CashCoins);
}

/// <summary>The kinds of an operator's order for a Frankenstein paid spin (docs/THIET-KE-SLOT-CC30-RESPIN.md §3.3 FK6).</summary>
public static class FrankensteinOrders
{
    /// <summary>
    /// A whole Mega pin: the free game. With the GRAND tier, one of its ten free spins, drawn, holds five to eight Mini pins and its
    /// respins bring a pin each until the grid is all pins.
    /// </summary>
    public const short FreeGame = 1;

    /// <summary>A spin that pays nothing and takes nothing.</summary>
    public const short Nothing = 2;

    /// <summary>The instant cash of 6 pins: kind 6, 7 … 14 lays that many Mini pins on the paid spin, no Mega pin, no other pin.</summary>
    public const short LeastCash = FrankensteinSymbols.LeastCashPins;

    public const short MostCash = FrankensteinSymbols.JackpotPins - 1;

    /// <summary>Whether a kind lays the instant cash.</summary>
    public static bool IsCash(short kind) => kind is >= LeastCash and <= MostCash;
}

/// <summary>
/// Frankenstein (gid 433; bundle cc30-frankenstein-9765, service "9765"): five reels of three and twenty lines; a step that shows six
/// cells of energy pins or more pays its instant cash, fifteen pop the level's GRAND; a whole Mega pin opens ten free spins, where five
/// Mini pins hold the grid for respins ("Tiếp Năng Lượng") while each one brings a new pin, and the last pays the pins it ends on.
/// Wire: docs/HOP-DONG-SLOT-CC30-RESPIN.md §3; rules as approved: docs/THIET-KE-SLOT-CC30-RESPIN.md §3.3, §8.
/// </summary>
public sealed class FrankensteinGame : ICc30Slot
{
    public const short Gid = 433;

    /// <summary>The free game's spins (FRIMG Info_3; TD[0] fg 10).</summary>
    public const int FreeSpins = 10;

    /// <summary>
    /// The ten bets (FRIMG Info_6): a coin of 50 … 50,000, twenty coins a spin — totals of 1,000 … 1,000,000, keyed 1 to 9 and "a"
    /// by <c>mb</c>; one extra level, keyed 0 (the client's DEFAULT_EXTRA_BET, CC/r091/GameConfig.ts:30). A coin is a line bet.
    /// </summary>
    public static readonly BetLadder Ladder = new([50, 100, 250, 500, 1_000, 2_500, 5_000, 10_000, 25_000, 50_000], [FrankensteinSymbols.LineCount], firstExtraKey: 0);

    /// <summary>
    /// The GRAND of each bet: a seed of 750 total bets (DEFAULT_TRIAL_JACKPOT, FR:r001/GameConfig97652.ts:31-40), fed 1% of every paid
    /// spin's bet (TD[0] trialJpl: 7,500,000 to 7,500,100 at a spin of 10,000). R3.
    /// </summary>
    public static readonly JackpotLadder Pools = new([(JackpotTier.Grand, 750 * FrankensteinSymbols.LineCount, 100)]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private readonly FrankensteinOdds _odds;

    public FrankensteinGame()
        : this(FrankensteinOdds.Approved)
    {
    }

    /// <summary>A game by other odds: the tests' reckoning of the return.</summary>
    public FrankensteinGame(FrankensteinOdds odds)
    {
        ArgumentNullException.ThrowIfNull(odds);
        _odds = odds;
    }

    public string ServiceId => "9765";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>Frankenstein carries nothing from one session to the next.</summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            return false;
        }

        return order.Kind switch
        {
            FrankensteinOrders.FreeGame => order.Tier is null or JackpotTier.Grand,
            FrankensteinOrders.Nothing => order.Tier is null,
            var kind when FrankensteinOrders.IsCash(kind) => order.Tier is null,
            _ => false,
        };
    }

    /// <summary>The paid spin: an order first, then the auto-lose, then the plain draw.</summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(carries);
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Frankenstein.", nameof(bet));
        }

        var source = OutcomeSource.Drawn;
        var laid = FrankensteinLaid.None;
        var jackpot = false;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            source = OutcomeSource.Forced;
            laid = order.Kind switch
            {
                FrankensteinOrders.FreeGame => FrankensteinLaid.Mega(FrankensteinMega.WholePlaces[random.NextBelow(FrankensteinMega.WholePlaces.Count)]),
                FrankensteinOrders.Nothing => FrankensteinLaid.Blank,
                _ => FrankensteinLaid.Pins(order.Kind),
            };
            jackpot = order.Kind == FrankensteinOrders.FreeGame && order.Tier == JackpotTier.Grand;
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            laid = FrankensteinLaid.Blank;
            source = OutcomeSource.AutoLose;
        }

        var (matrix, megas) = FrankensteinDraw.Paid(laid, _odds, random);
        return PaidSpin(bet, matrix, megas, source, jackpot ? 1 + random.NextBelow(FreeSpins) : null);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        if (argument != 0)
        {
            return null;
        }

        var bet = Ladder.At(session.BetLevel, Ladder.FirstExtraKey) ?? throw new InvalidOperationException("A session of no bet of Frankenstein.");
        return (session.Phase, command) switch
        {
            (FrankensteinPhase.FreeGame, PlayCommand.FreeSpin) => FreeSpin(bet, session, random),
            (FrankensteinPhase.Respin, PlayCommand.Respin) => Respun(bet, session, FrankensteinDraw.Respin(session.Matrix, session.JackpotChain, _odds, random)),
            _ => null,
        };
    }

    /// <summary>
    /// The paid spin of a grid (FK3): its lines, the instant cash of its pins (6 to 14), the GRAND of 15, and the free game of a whole
    /// Mega pin — all in the one step that shows them. Public for the tests of the recorded session.
    /// </summary>
    /// <param name="jackpotAt">The free spin of the free game an order's GRAND fills the grid at; null for none.</param>
    public static Cc30SlotStep PaidSpin(CoinBet bet, IReadOnlyList<FrankensteinSymbol> matrix, IReadOnlyList<FrankensteinMega> megas, OutcomeSource source, int? jackpotAt)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(megas);
        var lines = Coins(FrankensteinSymbols.LinesOf(matrix));
        var pins = FrankensteinSymbols.PinsOf(matrix);
        var cash = CashCoins(pins);
        var opens = megas.Any(mega => mega.Full);
        var free = opens ? new FrankensteinFree(FreeSpins, FreeSpins, 0, 0, 0, jackpotAt) : null;
        var after = new FrankensteinSession(bet.BetLevel, opens ? FrankensteinPhase.FreeGame : FrankensteinPhase.Finished, matrix, megas, free, 0, 0, false);
        var shown = new FrankensteinShown(PlayCommand.NormalSpin, matrix, megas, [], lines, cash, pins == FrankensteinSymbols.JackpotPins, opens ? FreeSpins : 0, after);
        return Step(bet, shown, source);
    }

    /// <summary>
    /// A free spin of a grid (FK1, FK4): its lines; five Mini pins or more hold the grid for a respin, which spends no free spin — a
    /// grid of them pops the GRAND at once, with nothing left to respin. Public for the tests of the recorded session.
    /// </summary>
    public static Cc30SlotStep FreeSpun(CoinBet bet, FrankensteinSession session, IReadOnlyList<FrankensteinSymbol> matrix, bool jackpotChain)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(matrix);
        var free = session.Free ?? throw new InvalidOperationException("A free spin of a session with no free game.");
        var lines = Coins(FrankensteinSymbols.LinesOf(matrix));
        var pins = FrankensteinSymbols.MiniPinsOf(matrix);
        var jackpot = pins == FrankensteinSymbols.JackpotPins;
        var holds = pins >= FrankensteinSymbols.RespinPins && !jackpot;
        var played = free with { Left = free.Left - 1, Played = free.Played + 1, WonCoins = checked(free.WonCoins + lines), SpinCoins = lines };
        var after = new FrankensteinSession(
            session.BetLevel,
            holds ? FrankensteinPhase.Respin : played.Left > 0 ? FrankensteinPhase.FreeGame : FrankensteinPhase.Finished,
            matrix,
            [],
            played,
            holds ? session.Respins + 1 : session.Respins,
            0,
            holds && jackpotChain);
        var shown = new FrankensteinShown(PlayCommand.FreeSpin, matrix, [], [], lines, 0, jackpot, 0, after);
        return Step(bet, shown, OutcomeSource.Drawn);
    }

    /// <summary>
    /// A respin of a grid (FK1, FK2): the cells it drew again are every one of the grid before that held no Mini pin. A new pin holds
    /// the grid for another; none ends the chain, which pays the instant cash of the pins it ends on (6 or more), and a grid of pins
    /// pops the GRAND. The respin pays no line. Public for the tests of the recorded session.
    /// </summary>
    public static Cc30SlotStep Respun(CoinBet bet, FrankensteinSession session, IReadOnlyList<FrankensteinSymbol> matrix)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(matrix);
        var free = session.Free ?? throw new InvalidOperationException("A respin of a session with no free game.");
        var respun = FrankensteinSymbols.RespunOf(session.Matrix);
        if (matrix.Count != FrankensteinSymbols.Cells || Enumerable.Range(0, matrix.Count).Any(cell => !respun.Contains(cell) && matrix[cell] != session.Matrix[cell]))
        {
            throw new ArgumentException("A respin draws again only the cells that held no pin.", nameof(matrix));
        }

        var pins = FrankensteinSymbols.MiniPinsOf(matrix);
        var jackpot = pins == FrankensteinSymbols.JackpotPins;
        var again = !jackpot && pins > FrankensteinSymbols.MiniPinsOf(session.Matrix);
        var cash = again ? 0 : CashCoins(pins);
        var played = free with { WonCoins = checked(free.WonCoins + cash), SpinCoins = checked(free.SpinCoins + cash) };
        var after = again
            ? session with { Matrix = matrix, Free = played, Respins = session.Respins + 1, Chain = session.Chain + 1 }
            : session with
            {
                Phase = played.Left > 0 ? FrankensteinPhase.FreeGame : FrankensteinPhase.Finished,
                Matrix = matrix,
                Free = played,
                Chain = session.Chain + 1,
                JackpotChain = false,
            };
        var shown = new FrankensteinShown(PlayCommand.Respin, matrix, [], respun, 0, cash, jackpot, 0, after);
        return Step(bet, shown, OutcomeSource.Drawn);
    }

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static FrankensteinSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<FrankensteinSession>(state, Json) ?? throw new InvalidOperationException("A Frankenstein session that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static FrankensteinShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<FrankensteinShown>(shown, Json) ?? throw new InvalidOperationException("A Frankenstein step that shows nothing.");
    }

    /// <summary>The instant cash of so many pins, in line bets: its total bets of twenty line bets each.</summary>
    public static long CashCoins(int pins) => (long)FrankensteinSymbols.CashTimesOf(pins) * FrankensteinSymbols.LineCount;

    private Cc30SlotStep FreeSpin(CoinBet bet, FrankensteinSession session, IRandomSource random)
    {
        var free = session.Free!;
        var ordered = free.JackpotAt == free.Played + 1;
        return FreeSpun(bet, session, FrankensteinDraw.Free(ordered, _odds, random), ordered);
    }

    private static long Coins(IReadOnlyList<LinePay> lines) => lines.Sum(line => line.Value);

    private static Cc30SlotStep Step(CoinBet bet, FrankensteinShown shown, OutcomeSource source) =>
        new(
            bet.Pay(shown.WonCoins),
            shown.Jackpot ? new JackpotPop(JackpotTier.Grand, 0) : null,
            shown.After.Phase switch
            {
                FrankensteinPhase.Respin => PlayCommand.Respin,
                FrankensteinPhase.FreeGame => PlayCommand.FreeSpin,
                _ => null,
            },
            JsonSerializer.Serialize(shown.After, Json),
            JsonSerializer.Serialize(shown, Json),
            source);
}

/// <summary>What an order or the auto-lose lays on a paid spin before the rest is drawn.</summary>
/// <param name="Block">The Mega pin the spin shows; null to draw one by the odds (or none, for <see cref="NoMega"/>).</param>
/// <param name="MiniPins">How many Mini pins the spin shows, on cells drawn, no other drawn; null to draw them by the odds.</param>
/// <param name="NoMega">The spin shows no Mega pin.</param>
/// <param name="Empty">The spin pays nothing and opens nothing: drawn again until no line pays, its pins stay under 6, and no whole Mega pin.</param>
internal sealed record FrankensteinLaid(FrankensteinMega? Block, int? MiniPins, bool NoMega, bool Empty)
{
    public static FrankensteinLaid None { get; } = new(null, null, false, false);

    public static FrankensteinLaid Blank { get; } = new(null, null, false, true);

    public static FrankensteinLaid Mega(FrankensteinMega block) => new(block, null, false, false);

    public static FrankensteinLaid Pins(int count) => new(null, count, true, false);
}

/// <summary>Frankenstein's draws: a paid spin's grid, a free spin's, and the cells a respin draws again.</summary>
internal static class FrankensteinDraw
{
    /// <summary>The most Mini pins an ordered GRAND's free spin starts its respins on, and the fewest (five, to respin at all).</summary>
    private const int OrderedPinsMost = 8;

    /// <summary>The most new pins a respin of an ordered GRAND brings.</summary>
    private const int OrderedNewPinsMost = 4;

    public static (IReadOnlyList<FrankensteinSymbol> Matrix, IReadOnlyList<FrankensteinMega> Megas) Paid(FrankensteinLaid laid, FrankensteinOdds odds, IRandomSource random)
    {
        while (true)
        {
            FrankensteinMega? block = laid.Block;
            if (block is null && !laid.NoMega)
            {
                var chance = random.NextBelow(PayRates.Scale);
                block = chance < odds.WholeMegaBp
                    ? FrankensteinMega.WholePlaces[random.NextBelow(FrankensteinMega.WholePlaces.Count)]
                    : chance < odds.WholeMegaBp + odds.CutMegaBp ? FrankensteinMega.CutPlaces[random.NextBelow(FrankensteinMega.CutPlaces.Count)] : null;
            }

            var grid = new FrankensteinSymbol[FrankensteinSymbols.Cells];
            var covered = block?.Cells ?? [];
            foreach (var cell in covered)
            {
                grid[cell] = FrankensteinSymbol.MegaPin;
            }

            var open = Enumerable.Range(0, grid.Length).Where(cell => !covered.Contains(cell)).ToList();
            var pinned = laid.MiniPins is { } count ? Cells(open, count, random) : [];
            foreach (var cell in open)
            {
                grid[cell] = pinned.Contains(cell)
                    ? FrankensteinSymbol.MiniPin
                    : laid.MiniPins is null ? (FrankensteinSymbol)odds.NormalReel.Draw(random) : NoPin(odds.NormalReel, random);
            }

            IReadOnlyList<FrankensteinMega> megas = block is null ? [] : [block];
            if (!laid.Empty || (FrankensteinSymbols.LinesOf(grid).Count == 0 && FrankensteinSymbols.PinsOf(grid) < FrankensteinSymbols.LeastCashPins && block is not { Full: true }))
            {
                return (grid, megas);
            }
        }
    }

    /// <summary>A free spin's grid; an ordered GRAND's lays five to eight Mini pins and draws no other.</summary>
    public static IReadOnlyList<FrankensteinSymbol> Free(bool ordered, FrankensteinOdds odds, IRandomSource random)
    {
        var grid = new FrankensteinSymbol[FrankensteinSymbols.Cells];
        var pinned = ordered
            ? Cells([.. Enumerable.Range(0, grid.Length)], FrankensteinSymbols.RespinPins + random.NextBelow(OrderedPinsMost - FrankensteinSymbols.RespinPins + 1), random)
            : [];
        for (var cell = 0; cell < grid.Length; cell++)
        {
            grid[cell] = pinned.Contains(cell) ? FrankensteinSymbol.MiniPin : ordered ? NoPin(odds.FreeReel, random) : (FrankensteinSymbol)odds.FreeReel.Draw(random);
        }

        return grid;
    }

    /// <summary>
    /// A respin: the grid's Mini pins stay, every other cell is drawn again. An ordered GRAND's chain brings one to four pins each
    /// respin, never past the grid, and draws no other.
    /// </summary>
    public static IReadOnlyList<FrankensteinSymbol> Respin(IReadOnlyList<FrankensteinSymbol> held, bool ordered, FrankensteinOdds odds, IRandomSource random)
    {
        var grid = held.ToArray();
        var respun = FrankensteinSymbols.RespunOf(held).ToList();
        var pinned = ordered ? Cells(respun, Math.Min(respun.Count, 1 + random.NextBelow(OrderedNewPinsMost)), random) : [];
        foreach (var cell in respun)
        {
            grid[cell] = pinned.Contains(cell) ? FrankensteinSymbol.MiniPin : ordered ? NoPin(odds.RespinReel, random) : (FrankensteinSymbol)odds.RespinReel.Draw(random);
        }

        return grid;
    }

    // So many of the cells, drawn without repeats.
    private static HashSet<int> Cells(List<int> cells, int count, IRandomSource random)
    {
        var pool = cells.ToList();
        var taken = new HashSet<int>();
        for (var at = 0; at < count; at++)
        {
            var pick = random.NextBelow(pool.Count);
            taken.Add(pool[pick]);
            pool.RemoveAt(pick);
        }

        return taken;
    }

    // A cell of the reel that is no pin: drawn again on a pin, which is the reel's own draw given no pin.
    private static FrankensteinSymbol NoPin(WeightedSymbols reel, IRandomSource random)
    {
        while (true)
        {
            var symbol = (FrankensteinSymbol)reel.Draw(random);
            if (symbol != FrankensteinSymbol.MiniPin)
            {
                return symbol;
            }
        }
    }
}
