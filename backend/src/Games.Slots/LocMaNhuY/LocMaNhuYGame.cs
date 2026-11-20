using System.Text.Json;
using Games.Slots.Cc30;

namespace Games.Slots.LocMaNhuY;

/// <summary>Where a Lộc Mã Như Ý session stands: what it waits for.</summary>
public enum LocMaNhuYPhase : short
{
    Finished = 0,

    /// <summary>A free game: waiting for a free spin (<c>fg</c>).</summary>
    FreeGame = 2,
}

/// <summary>
/// A board of Lộc Mã Như Ý: the grid as its last spin left it (its Horses whole reels of K1 / K2) and that spin's two bonus cells, whose
/// Drum or Firework moves the Horses on the next spin. What a player carries of a bet level from one paid spin to the next
/// (<c>game.cc30_slot_carry</c>; docs/THIET-KE-LOC-MA-NHU-Y.md §2), and what a free game plays on.
/// </summary>
/// <param name="Matrix">The 15 cells; none for a level never played.</param>
public sealed record LocMaNhuYBoard(IReadOnlyList<LocMaNhuYSymbol> Matrix, LocMaNhuYBonus Left, LocMaNhuYBonus Right)
{
    /// <summary>A level the player never played, and a free game before its first spin: no grid, no Horse.</summary>
    public static LocMaNhuYBoard Starting { get; } = new([], LocMaNhuYBonus.Empty, LocMaNhuYBonus.Empty);

    /// <summary>Whether a Horse stands on the board.</summary>
    public bool HasHorses => LocMaNhuYSymbols.HorsesOf(Matrix).Any(horse => horse is not null);
}

/// <summary>What the Horses that left a step's grid dropped (<c>hpT</c>, IMG 1): one high-paying symbol on cells of no Horse, ascending.</summary>
public sealed record LocMaNhuYDrop(LocMaNhuYSymbol Symbol, IReadOnlyList<int> Cells);

/// <summary>One spin of the grid, paid or free, as it played.</summary>
/// <param name="Matrix">The grid as it stopped (<c>mx</c>): the Horses that walked, the drop, and a new Horse over reel 5.</param>
/// <param name="Before">The grid before a new Horse covered reel 5 (<c>mx0</c>); null when none came (TD: mx0 exactly then).</param>
/// <param name="Gone">The Horses that left the grid, reel 1 first.</param>
/// <param name="Drop">What they dropped; null when none left. A step that pops the GRAND tells it and lays none of it (TD[15]).</param>
/// <param name="LineCoins">What the lines paid, in line bets, their multipliers in.</param>
/// <param name="Prize">The Firework's hot prize (<c>iCa</c>): the multiplier of each Horse on the grid, reel 1 first; empty for none.</param>
public sealed record LocMaNhuYPlay(
    IReadOnlyList<LocMaNhuYSymbol> Matrix,
    IReadOnlyList<LocMaNhuYSymbol>? Before,
    LocMaNhuYBonus Left,
    LocMaNhuYBonus Right,
    IReadOnlyList<LocMaNhuYSymbol> Gone,
    LocMaNhuYDrop? Drop,
    long LineCoins,
    IReadOnlyList<int> Prize)
{
    /// <summary>The hot prize in total bets: each Horse's multiplier once (Q4).</summary>
    public int PrizeTimes => Prize.Sum();

    /// <summary>The board the spin leaves.</summary>
    public LocMaNhuYBoard Board => new(Matrix, Left, Right);

    /// <summary>The Scatters of the two bonus cells.</summary>
    public int Scatters => (Left == LocMaNhuYBonus.Scatter ? 1 : 0) + (Right == LocMaNhuYBonus.Scatter ? 1 : 0);
}

/// <summary>A free game between its spins.</summary>
/// <param name="Left">Free spins left (<c>fRe</c>).</param>
/// <param name="Total">Free spins the game has had in all (<c>fta</c>): its 8, and every one a leaving Horse or a Scatter added.</param>
/// <param name="Played">Free spins played.</param>
/// <param name="Points">The Horses that left the grid so far (<c>jPr</c>, 0 to 8): the eighth pops the GRAND (IMG 4).</param>
/// <param name="Board">The free game's own board: it starts with no Horse (Q5).</param>
/// <param name="JackpotOrdered">An order's GRAND: every spin brings a Horse and a Drum until the eighth leaves.</param>
public sealed record LocMaNhuYFree(int Left, int Total, int Played, int Points, LocMaNhuYBoard Board, bool JackpotOrdered);

/// <summary>A Lộc Mã Như Ý play session between its steps.</summary>
/// <param name="BetLevel">The session's bet level.</param>
/// <param name="Paid">The board the paid spin left: the level's, which the free game leaves as it is (Q5).</param>
/// <param name="Free">The free game in play, or the one the step finished; null for a session that opened none.</param>
public sealed record LocMaNhuYSession(int BetLevel, LocMaNhuYPhase Phase, LocMaNhuYBoard Paid, LocMaNhuYFree? Free);

/// <summary>What one step of a session shows: the frame is built from this alone, the first time and on a resend alike.</summary>
/// <param name="FreeSpinsWon">Spins the step won (<c>fg</c>): 8 at the paid spin of two Scatters; each leaving Horse's and Scatter's in the free game.</param>
/// <param name="Jackpot">The step popped the level's GRAND: the eighth Horse left the grid.</param>
/// <param name="After">The session after the step.</param>
public sealed record LocMaNhuYShown(PlayCommand Command, LocMaNhuYPlay Play, int FreeSpinsWon, bool Jackpot, LocMaNhuYSession After)
{
    /// <summary>What the step paid into the wallet, in line bets, its pool left out (<c>wa</c>: the lines and the hot prize).</summary>
    public long WonCoins => checked(Play.LineCoins + ((long)Play.PrizeTimes * LocMaNhuYSymbols.LineCount));
}

/// <summary>The kinds of an operator's order for a Lộc Mã Như Ý paid spin (docs/THIET-KE-LOC-MA-NHU-Y.md §1 Q9).</summary>
public static class LocMaNhuYOrders
{
    /// <summary>Two Scatters: the free game. With the GRAND tier, "Mã Đáo Thành Công": its spins bring Horses until the eighth leaves.</summary>
    public const short FreeGame = 1;

    /// <summary>"Không trúng gì": two empty bonus cells and the grid that pays least (the Horses still walk).</summary>
    public const short Nothing = 2;
}

/// <summary>
/// Lộc Mã Như Ý (gid 333; bundle cc30-gallop-of-prosperity-9756, service "9756"): five reels of three and twenty lines, two bonus cells
/// over reels 1 and 5. A Horse over reel 5 covers it as a Wild and walks a reel left every spin — the Jade one gaining a multiplier, the Drum
/// walking them two, the Firework paying a hot prize for each and holding them — until it leaves the grid and drops high-paying symbols. The
/// Horses stay on a bet level's board from one paid spin to the next. Two Scatters open eight free spins on a board of their own, where a
/// leaving Horse adds spins and a point; eight points pop the level's GRAND. Wire: docs/HOP-DONG-LOC-MA-NHU-Y.md; rules as approved:
/// docs/THIET-KE-LOC-MA-NHU-Y.md §2.
/// </summary>
public sealed class LocMaNhuYGame : ICc30Slot
{
    public const short Gid = 333;

    /// <summary>The free game's spins (IMG 3; TD[0] fg 8).</summary>
    public const int FreeSpins = 8;

    /// <summary>The points of the bar: the eighth pops the GRAND (IMG 4; JackpotProgressModule9756.ts:77 "/8").</summary>
    public const int JackpotPoints = 8;

    /// <summary>The grids "Không trúng gì" and the auto-lose draw at most, keeping the one that pays least (Q9).</summary>
    public const int BlankDraws = 64;

    /// <summary>
    /// The ten bets (Q2): a coin of 50 … 50,000, twenty coins a spin — totals of 1,000 … 1,000,000 (TD: bId "70" a spin of 100,000), keyed
    /// 1 to 9 and "a" by <c>mb</c>; one extra level, keyed 0 (CC/r091/GameConfig.ts:30). A coin is a line bet.
    /// </summary>
    public static readonly BetLadder Ladder = new([50, 100, 250, 500, 1_000, 2_500, 5_000, 10_000, 25_000, 50_000], [LocMaNhuYSymbols.LineCount], firstExtraKey: 0);

    /// <summary>
    /// The GRAND of each bet (Q3): a seed of 500 total bets (DEFAULT_TRIAL_JACKPOT, LM:r001/GameConfig9756.ts:96-108: 5e5 … 5e8), fed 1% of
    /// every paid spin (TD trialJpl 7_GRAND 50,001,000: 50,000,000 and the 1,000 of a spin of 100,000).
    /// </summary>
    public static readonly JackpotLadder Pools = new([(JackpotTier.Grand, 500 * LocMaNhuYSymbols.LineCount, 100)]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private readonly LocMaNhuYOdds _odds;

    public LocMaNhuYGame()
        : this(LocMaNhuYOdds.Approved)
    {
    }

    /// <summary>A game by other odds: the tests' reckoning of the return.</summary>
    public LocMaNhuYGame(LocMaNhuYOdds odds)
    {
        ArgumentNullException.ThrowIfNull(odds);
        _odds = odds;
    }

    public string ServiceId => "9756";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>Trial play starts every level with no Horse, as the client shows it (clearSaveMatrixTrial, UIManagerModule9756.ts:25).</summary>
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
            LocMaNhuYOrders.FreeGame => order.Tier is null or JackpotTier.Grand,
            LocMaNhuYOrders.Nothing => order.Tier is null,
            _ => false,
        };
    }

    /// <summary>The paid spin of a bet level, on the board the level carries: an order first, then the auto-lose, then the plain draw.</summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(carries);
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Lộc Mã Như Ý.", nameof(bet));
        }

        var board = CarryOf(carries, bet.BetLevel);
        var source = OutcomeSource.Drawn;
        var laid = LocMaNhuYLaid.None;
        var jackpot = false;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            source = OutcomeSource.Forced;
            laid = order.Kind == LocMaNhuYOrders.FreeGame ? LocMaNhuYLaid.TwoScatters : LocMaNhuYLaid.Blank;
            jackpot = order.Kind == LocMaNhuYOrders.FreeGame && order.Tier == JackpotTier.Grand;
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            laid = LocMaNhuYLaid.Blank;
            source = OutcomeSource.AutoLose;
        }

        var play = LocMaNhuYDraw.Play(board, laid, _odds.PaidReel, _odds.PaidLeft, _odds.PaidRight, null, _odds, random);
        return PaidSpin(bet, board, play, source, jackpot);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        if (argument != 0 || command != PlayCommand.FreeSpin || session.Phase != LocMaNhuYPhase.FreeGame)
        {
            return null;
        }

        var bet = Ladder.At(session.BetLevel, Ladder.FirstExtraKey) ?? throw new InvalidOperationException("A session of no bet of Lộc Mã Như Ý.");
        var free = session.Free ?? throw new InvalidOperationException("A free game's session with no free game.");

        // The first free spin always brings a Horse (IMG 3); an ordered GRAND's every spin a Bronze Horse and a Drum (§2: Bronze, for a
        // Jade's multipliers would stack on a board of Horses; the Drum, two reels a spin, keeps three reels of Horses at most).
        var laid = free.JackpotOrdered ? LocMaNhuYLaid.Ordered : free.Played == 0 ? LocMaNhuYLaid.Horse : LocMaNhuYLaid.None;
        var play = LocMaNhuYDraw.Play(free.Board, laid, _odds.FreeReel, _odds.FreeLeft, _odds.FreeRight, free.Points, _odds, random);
        return FreeSpun(bet, session, play);
    }

    /// <summary>
    /// The paid spin of a board (§2): its lines and hot prize, the board it leaves — the level's carry — and the free game of two Scatters.
    /// Public for the tests of the recorded session.
    /// </summary>
    /// <param name="jackpot">The free game it opens is an order's GRAND.</param>
    public static Cc30SlotStep PaidSpin(CoinBet bet, LocMaNhuYBoard board, LocMaNhuYPlay play, OutcomeSource source, bool jackpot)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(play);
        var opens = play.Scatters == 2;
        var free = opens ? new LocMaNhuYFree(FreeSpins, FreeSpins, 0, 0, LocMaNhuYBoard.Starting, jackpot) : null;
        var after = new LocMaNhuYSession(bet.BetLevel, opens ? LocMaNhuYPhase.FreeGame : LocMaNhuYPhase.Finished, play.Board, free);
        var shown = new LocMaNhuYShown(PlayCommand.NormalSpin, play, opens ? FreeSpins : 0, false, after);
        return Step(bet, shown, source, Write(play.Board));
    }

    /// <summary>
    /// A free spin (§2): its lines and hot prize; each leaving Horse adds its spins and a point, each Scatter a spin; the eighth point pops
    /// the GRAND, which the step pays alone, and ends the game (TD[15]). The level's board stays as the paid spin left it (Q5). Public for the
    /// tests of the recorded session.
    /// </summary>
    public static Cc30SlotStep FreeSpun(CoinBet bet, LocMaNhuYSession session, LocMaNhuYPlay play)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(play);
        var free = session.Free ?? throw new InvalidOperationException("A free spin of a session with no free game.");
        var won = play.Gone.Sum(LocMaNhuYSymbols.SpinsOf) + play.Scatters;
        var points = Math.Min(JackpotPoints, free.Points + play.Gone.Count);
        var jackpot = free.Points < JackpotPoints && points == JackpotPoints;
        var played = free with
        {
            Left = jackpot ? 0 : free.Left - 1 + won,
            Total = free.Total + won,
            Played = free.Played + 1,
            Points = points,
            Board = play.Board,
        };
        var after = session with { Phase = played.Left > 0 ? LocMaNhuYPhase.FreeGame : LocMaNhuYPhase.Finished, Free = played };
        var shown = new LocMaNhuYShown(PlayCommand.FreeSpin, play, won, jackpot, after);
        return Step(bet, shown, OutcomeSource.Drawn, null);
    }

    /// <summary>
    /// A spin settled on its grid (§2), the draws made: the board's Horses walked by its last left cell, the grid as drawn with them and the
    /// drop laid, the two new bonus cells. A new Horse covers reel 5; the lines pay, times their Jade multipliers; the Firework pays its hot
    /// prize. A step that pops the GRAND (its points before, and the Horses leaving) lays no drop and pays nothing but its pool (TD[15]).
    /// Public for the tests of the recorded session, which settle the grids it recorded.
    /// </summary>
    /// <param name="grid">The 15 cells before a new Horse: the walked Horses' reels as they stand, the drop in (unless the step pops).</param>
    /// <param name="points">The free game's points before the step; null for a paid spin.</param>
    public static LocMaNhuYPlay Settle(LocMaNhuYBoard board, IReadOnlyList<LocMaNhuYSymbol> grid, LocMaNhuYDrop? drop, LocMaNhuYBonus left, LocMaNhuYBonus right, int? points)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(grid);
        var (stays, gone) = LocMaNhuYDraw.Walk(board);
        if (grid.Count != LocMaNhuYSymbols.Cells)
        {
            throw new ArgumentException("A grid of 15 cells.", nameof(grid));
        }

        for (var column = 0; column < LocMaNhuYSymbols.Columns; column++)
        {
            for (var row = 0; row < LocMaNhuYSymbols.Rows; row++)
            {
                var cell = grid[(column * LocMaNhuYSymbols.Rows) + row];
                if (stays[column] is { } horse ? cell != horse : LocMaNhuYSymbols.IsHorse(cell))
                {
                    throw new ArgumentException($"Reel {column + 1} is not as the Horses walked.", nameof(grid));
                }
            }
        }

        if ((drop is null) != (gone.Count == 0))
        {
            throw new ArgumentException("A step drops what its leaving Horses drop, and only then.", nameof(drop));
        }

        var pops = points is { } before && before < JackpotPoints && before + gone.Count >= JackpotPoints;
        if (drop is not null && !pops && drop.Cells.Any(cell => grid[cell] != drop.Symbol))
        {
            throw new ArgumentException("The drop's cells hold its symbol.", nameof(grid));
        }

        if (LocMaNhuYSymbols.HorseOf(right) is not null && stays[LocMaNhuYSymbols.EntryColumn] is not null)
        {
            throw new ArgumentException("No Horse comes onto reel 5 while a Horse stands on it (Q6).", nameof(right));
        }

        var matrix = grid.ToArray();
        IReadOnlyList<LocMaNhuYSymbol>? before0 = null;
        if (LocMaNhuYSymbols.HorseOf(right) is { } entering)
        {
            before0 = grid.ToArray();
            for (var row = 0; row < LocMaNhuYSymbols.Rows; row++)
            {
                matrix[(LocMaNhuYSymbols.EntryColumn * LocMaNhuYSymbols.Rows) + row] = entering;
            }
        }

        var lines = pops ? 0 : LocMaNhuYSymbols.LinesOf(matrix).Sum(line => line.Value);
        IReadOnlyList<int> prize = !pops && left == LocMaNhuYBonus.Firework ? [.. LocMaNhuYSymbols.MultipliersOf(matrix).Where(multiplier => multiplier > 0)] : [];
        return new LocMaNhuYPlay(matrix, before0, left, right, gone, drop, lines, prize);
    }

    /// <summary>What a player carries of a bet level: the level as it starts when they carry nothing of it.</summary>
    public static LocMaNhuYBoard CarryOf(Cc30SlotCarries carries, int betLevel)
    {
        ArgumentNullException.ThrowIfNull(carries);
        return carries.Of(betLevel) is { } carry
            ? JsonSerializer.Deserialize<LocMaNhuYBoard>(carry, Json) ?? throw new InvalidOperationException($"Bet level {betLevel} carries nothing readable.")
            : LocMaNhuYBoard.Starting;
    }

    /// <summary>A board as a step's <see cref="Cc30SlotStep.Carry"/> holds it.</summary>
    public static string Write(LocMaNhuYBoard board) => JsonSerializer.Serialize(board, Json);

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static LocMaNhuYSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<LocMaNhuYSession>(state, Json) ?? throw new InvalidOperationException("A Lộc Mã Như Ý session that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static LocMaNhuYShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<LocMaNhuYShown>(shown, Json) ?? throw new InvalidOperationException("A Lộc Mã Như Ý step that shows nothing.");
    }

    private static Cc30SlotStep Step(CoinBet bet, LocMaNhuYShown shown, OutcomeSource source, string? carry) =>
        new(
            bet.Pay(shown.WonCoins),
            shown.Jackpot ? new JackpotPop(JackpotTier.Grand, 0) : null,
            shown.After.Phase == LocMaNhuYPhase.FreeGame ? PlayCommand.FreeSpin : null,
            JsonSerializer.Serialize(shown.After, Json),
            JsonSerializer.Serialize(shown, Json),
            source,
            carry);
}

/// <summary>What an order, the auto-lose or the free game's first spin lays on a spin before the rest is drawn.</summary>
/// <param name="Left">The left bonus cell; null to draw it.</param>
/// <param name="Right">The right bonus cell; null to draw it.</param>
/// <param name="WantsHorse">The right cell is a Horse, drawn among the table's Horses (while reel 5 is free).</param>
/// <param name="Bronze">The Horse is the Bronze one.</param>
/// <param name="PaysLeast">The grid that pays least of <see cref="LocMaNhuYGame.BlankDraws"/>, the first that pays nothing.</param>
internal sealed record LocMaNhuYLaid(LocMaNhuYBonus? Left, LocMaNhuYBonus? Right, bool WantsHorse, bool Bronze, bool PaysLeast)
{
    public static LocMaNhuYLaid None { get; } = new(null, null, false, false, false);

    public static LocMaNhuYLaid Blank { get; } = new(LocMaNhuYBonus.Empty, LocMaNhuYBonus.Empty, false, false, true);

    public static LocMaNhuYLaid TwoScatters { get; } = new(LocMaNhuYBonus.Scatter, LocMaNhuYBonus.Scatter, false, false, false);

    public static LocMaNhuYLaid Horse { get; } = new(null, null, true, false, false);

    public static LocMaNhuYLaid Ordered { get; } = new(LocMaNhuYBonus.Drum, null, true, true, false);
}

/// <summary>Lộc Mã Như Ý's draws: the Horses' walk, a spin's grid, its drop and its bonus cells.</summary>
internal static class LocMaNhuYDraw
{
    /// <summary>
    /// The board's Horses after their walk (IMG 1, IMG 2): one reel left, two after a Drum, none after a Firework — by the left cell of the
    /// board's spin. A Horse past reel 1 leaves the grid. The reels they stand on now, and those that left, reel 1 first.
    /// </summary>
    public static (LocMaNhuYSymbol?[] Stays, IReadOnlyList<LocMaNhuYSymbol> Gone) Walk(LocMaNhuYBoard board)
    {
        var horses = LocMaNhuYSymbols.HorsesOf(board.Matrix);
        var step = board.Left switch
        {
            LocMaNhuYBonus.Firework => 0,
            LocMaNhuYBonus.Drum => 2,
            _ => 1,
        };
        var stays = new LocMaNhuYSymbol?[LocMaNhuYSymbols.Columns];
        var gone = new List<LocMaNhuYSymbol>();
        for (var column = 0; column < LocMaNhuYSymbols.Columns; column++)
        {
            if (horses[column] is { } horse)
            {
                if (column - step < 0)
                {
                    gone.Add(horse);
                }
                else
                {
                    stays[column - step] = horse;
                }
            }
        }

        return (stays, gone);
    }

    /// <summary>A spin of a board, by the reel and the two bonus tables given, what is laid on it first.</summary>
    /// <param name="points">The free game's points before the spin; null for a paid spin.</param>
    public static LocMaNhuYPlay Play(
        LocMaNhuYBoard board,
        LocMaNhuYLaid laid,
        WeightedSymbols reel,
        WeightedSymbols leftTable,
        WeightedSymbols rightTable,
        int? points,
        LocMaNhuYOdds odds,
        IRandomSource random)
    {
        var (stays, gone) = Walk(board);
        var pops = points is { } before && before < LocMaNhuYGame.JackpotPoints && before + gone.Count >= LocMaNhuYGame.JackpotPoints;
        LocMaNhuYPlay? least = null;
        for (var draw = 0; draw < (laid.PaysLeast ? LocMaNhuYGame.BlankDraws : 1); draw++)
        {
            var grid = new LocMaNhuYSymbol[LocMaNhuYSymbols.Cells];
            for (var cell = 0; cell < grid.Length; cell++)
            {
                grid[cell] = stays[cell / LocMaNhuYSymbols.Rows] ?? (LocMaNhuYSymbol)reel.Draw(random);
            }

            var drop = gone.Count > 0 ? Drop(stays, gone.Count, odds, random) : null;
            if (drop is not null && !pops)
            {
                foreach (var cell in drop.Cells)
                {
                    grid[cell] = drop.Symbol;
                }
            }

            var left = laid.Left ?? (LocMaNhuYBonus)leftTable.Draw(random);
            var free = stays[LocMaNhuYSymbols.EntryColumn] is null;
            var right = laid.Right ?? Draw(rightTable, random, cell =>
                LocMaNhuYSymbols.HorseOf(cell) is { } horse ? free && (!laid.Bronze || horse == LocMaNhuYSymbol.BronzeHorse) : !(laid.WantsHorse && free));
            var play = LocMaNhuYGame.Settle(board, grid, drop, left, right, points);
            if (!laid.PaysLeast)
            {
                return play;
            }

            if (least is null || play.LineCoins < least.LineCoins)
            {
                least = play;
            }

            if (least.LineCoins == 0)
            {
                break;
            }
        }

        return least!;
    }

    // One high-paying symbol on cells of no Horse: so many a leaving Horse, drawn without repeats, ascending.
    private static LocMaNhuYDrop Drop(LocMaNhuYSymbol?[] stays, int leaving, LocMaNhuYOdds odds, IRandomSource random)
    {
        var open = Enumerable.Range(0, LocMaNhuYSymbols.Cells).Where(cell => stays[cell / LocMaNhuYSymbols.Rows] is null).ToList();
        var count = 0;
        for (var horse = 0; horse < leaving; horse++)
        {
            count += odds.DropCount.Draw(random);
        }

        var symbol = (LocMaNhuYSymbol)odds.DropSymbol.Draw(random);
        var cells = new List<int>();
        var taking = Math.Min(count, open.Count);
        for (var at = 0; at < taking; at++)
        {
            var pick = random.NextBelow(open.Count);
            cells.Add(open[pick]);
            open.RemoveAt(pick);
        }

        cells.Sort();
        return new LocMaNhuYDrop(symbol, cells);
    }

    // A cell of the table that the rule allows: drawn again until it is.
    private static LocMaNhuYBonus Draw(WeightedSymbols table, IRandomSource random, Func<LocMaNhuYBonus, bool> allowed)
    {
        while (true)
        {
            var cell = (LocMaNhuYBonus)table.Draw(random);
            if (allowed(cell))
            {
                return cell;
            }
        }
    }
}
