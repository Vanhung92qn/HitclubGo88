using System.Text.Json;
using Games.Slots.Cc30;

namespace Games.Slots.Santa;

/// <summary>Where a Santa session stands between its steps.</summary>
public enum SantaPhase : short
{
    Finished = 0,

    /// <summary>The paid spin (or the bought one) and its tumbles.</summary>
    Paid = 1,

    /// <summary>The free game "Đêm Giáng Sinh": its spins and their tumbles.</summary>
    Free = 2,
}

/// <summary>The free game between its spins.</summary>
/// <param name="Left">Spins left after the spin in play (<c>fRe</c>).</param>
/// <param name="Total">Spins the game has had in all (<c>fta</c>): its 8, and 5 for each three Scatters in it.</param>
/// <param name="Played">Spins begun.</param>
/// <param name="Elf">The game's Elf multiplier (<c>eMF</c>): every Elf of the game added, a spin's win times it (0 is ×1).</param>
/// <param name="JackpotAt">The spin an order's GRAND pops at, from 1; null for a game as drawn.</param>
public sealed record SantaFree(int Left, int Total, int Played, int Elf, int? JackpotAt);

/// <summary>A Santa play session between its steps.</summary>
/// <param name="BetLevel">The session's bet level.</param>
/// <param name="ExtraLevel">0 a paid spin, 1 a bought free game.</param>
/// <param name="Next">What the session waits for: a tumble (<c>rg</c>), a free spin (<c>fg</c>); null once finished.</param>
/// <param name="Grid">The grid the last step left: what a tumble takes away from.</param>
/// <param name="SpinCoins">What the spin in play paid so far, in coins (its lines; <c>cna</c> / <c>cfa</c>).</param>
/// <param name="SpinElf">The paid spin's Elf multiplier (<c>eMN</c>): its own, carried into no free game.</param>
/// <param name="Tumbles">The tumbles of the spin in play: its soft cap counts them (C9).</param>
/// <param name="Removals">The steps of the session that took cells away (<c>rta</c>).</param>
/// <param name="Sleigh">The spin in play is a sleigh's: its gifts may hold the red-nosed reindeer.</param>
/// <param name="Free">The free game; null before it opens.</param>
/// <param name="Popped">The level's GRAND popped in this session.</param>
/// <param name="JackpotOrdered">An order's GRAND waits for the free game this session opens.</param>
/// <param name="PaidGrid">The grid the paid spin ended on, once it opened the free game: a resume shows it (<c>nMx</c>) under the free game's.</param>
public sealed record SantaSession(
    int BetLevel,
    int ExtraLevel,
    SantaPhase Phase,
    PlayCommand? Next,
    IReadOnlyList<SantaCell> Grid,
    long SpinCoins,
    int SpinElf,
    int Tumbles,
    int Removals,
    bool Sleigh,
    SantaFree? Free,
    bool Popped,
    bool JackpotOrdered,
    IReadOnlyList<SantaCell>? PaidGrid = null);

/// <summary>What one step of a Santa session shows: the frame is built from this alone, the first time and on a resend alike.</summary>
/// <param name="Before">The grid before Santa opened his gifts (<c>mx0N</c> / <c>mx0F</c>): at a spin's last step, null at the others.</param>
/// <param name="Grid">The grid as the step left it (<c>mx</c>): its gifts opened at a spin's last step.</param>
/// <param name="Lines">The step's way wins (<c>pl</c>).</param>
/// <param name="Taken">The cells of the wins, which the next step takes away (<c>tw</c>, <c>ctw</c>).</param>
/// <param name="Elves">The Elves the next step takes away (<c>eMPN</c> / <c>eMPF</c>), on a step with no win.</param>
/// <param name="Sleigh">The Santas the sleigh dropped (<c>sMP</c>), on a free spin's first step.</param>
/// <param name="SpinCoins">What the spin paid so far, in coins (<c>cna</c> / <c>cfa</c>): at its last step, lines and gifts times the Elves.</param>
/// <param name="WonCoins">What this step adds, in coins (<c>wa</c>).</param>
/// <param name="GiftCoins">What the gifts paid, their multipliers in, in coins (<c>iNA</c> / <c>iFA</c>).</param>
/// <param name="FreeSpinsWon">The free spins the step opened (<c>fg</c>, 8); 0 for none.</param>
/// <param name="Elf">The Elves' multiplier as the step leaves it (<c>eMN</c> the paid spin's, <c>eMF</c> the free game's); 0 is ×1.</param>
/// <param name="Jackpot">The step popped the level's GRAND (a red-nosed reindeer among the gifts).</param>
/// <param name="After">The session after the step.</param>
public sealed record SantaShown(
    PlayCommand Command,
    IReadOnlyList<SantaCell>? Before,
    IReadOnlyList<SantaCell> Grid,
    IReadOnlyList<SantaLine> Lines,
    IReadOnlyList<int> Taken,
    IReadOnlyList<int> Elves,
    IReadOnlyList<int> Sleigh,
    long SpinCoins,
    long WonCoins,
    long GiftCoins,
    int FreeSpinsWon,
    int Elf,
    bool Jackpot,
    SantaSession After)
{
    /// <summary>The step leaves cells to take away: the client sends <c>rg</c> (<c>rRe</c> 1).</summary>
    public bool Removes => Taken.Count > 0 || Elves.Count > 0;
}

/// <summary>The kinds of an operator's order for a Santa paid spin (docs/THIET-KE-SLOT-CC30-CASCADE.md SA13).</summary>
public static class SantaOrders
{
    /// <summary>Three Scatters: the free game opens; with the GRAND tier, a spin of it drawn among its first eight drops the sleigh and pops it.</summary>
    public const short FreeGame = 1;

    /// <summary>A paid spin with no win, no Elf, no Santa and fewer than three Scatters: the session ends at once.</summary>
    public const short Nothing = 2;
}

/// <summary>
/// Santa Hậu Đậu (gid 431, the client's SANTA; bundle cc30-the-xmas-bag-9780, service "9780"): five reels of four, 1024 ways, and every win taken
/// away and the reels refilled — each tumble a step of its own (<c>rg</c>). A grid with Elves takes them away first, their multipliers the
/// spin's (in the free game, the game's), its wins paid at the step after; a spin's last step opens Santa's gifts — every cell of his reel from the top down to him — and pays lines and
/// gifts times the Elves. Three Scatters open eight free spins (five more in it), where the sleigh may drop Santas and a red-nosed reindeer pops
/// the level's GRAND. The free game can be bought: a paid spin of the bet's extra level 1, its three Scatters laid. Wire:
/// docs/HOP-DONG-SLOT-CC30-CASCADE.md §3; rules as approved: docs/THIET-KE-SLOT-CC30-CASCADE.md §3.3, §8.
/// </summary>
public sealed class SantaGame : ICc30Slot
{
    public const short Gid = 431;

    /// <summary>The free game's spins (9780_Info_3; the recording's fg 8).</summary>
    public const int FreeSpins = 8;

    /// <summary>The spins three Scatters add in the free game (9780_Info_3).</summary>
    public const int MoreSpins = 5;

    /// <summary>The extra level of the bought free game: its bId is the bet key and "1" (Director.ts:359-373).</summary>
    public const int Bought = 1;

    /// <summary>
    /// The most one spin pays, in coins: 100,000 total bets (2,000,000 coins), gifts and lines times the Elves alike — far above anything the
    /// odds draw (a spin of 1,000 total bets is rarer than one in tens of millions), so that no amount on the wire passes 2^53 − 1 (CLAUDE.md
    /// rule 13) and no step can overflow on its way there: reindeer multiply each other, the free game's Elves add up with no end.
    /// </summary>
    public const long MostSpinCoins = 2_000_000;

    /// <summary>The reels the Scatter lands on (SA3): 1, 3 and 5.</summary>
    public static readonly IReadOnlyList<int> ScatterReels = [0, 2, 4];

    /// <summary>
    /// The ten bets, by total: 1,000 … 1,000,000 (9780_Info_6), keyed 1 to 9 and "a"; a coin is a twentieth of the total, a spin 20 coins at
    /// extra level 0 and the free game bought at extra level 1 for <see cref="SantaOdds.BuyTimes"/> totals (SA1).
    /// </summary>
    public static readonly BetLadder Ladder = new([50, 100, 250, 500, 1_000, 2_500, 5_000, 10_000, 25_000, 50_000], [20, 20 * 100], firstExtraKey: 0);

    /// <summary>
    /// The GRAND of each bet: a seed of 500 total bets — 10,000 coins (DEFAULT_TRIAL_JACKPOT, Config9780.ts:41-52: 5,000,000 at level 4), fed
    /// 1% of every paid spin's bet, a bought one's price among them (the recording's trialJpl: +100 a spin of 10,000). C4, SA2.
    /// </summary>
    public static readonly JackpotLadder Pools = new([(JackpotTier.Grand, 10_000, 100)]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private readonly SantaOdds _odds;

    public SantaGame()
        : this(SantaOdds.Approved)
    {
    }

    /// <summary>A game by other odds: the tests' reckoning of the return.</summary>
    public SantaGame(SantaOdds odds)
    {
        ArgumentNullException.ThrowIfNull(odds);
        if (odds.BuyTimes * 20 != Ladder.ExtraCoins[Bought])
        {
            throw new ArgumentException("The bought free game's price is the ladder's: its coins are 20 times its total bets.", nameof(odds));
        }

        _odds = odds;
    }

    public string ServiceId => "9780";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>Santa carries nothing from one session to the next.</summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>
    /// Whether an order fits a bet: a free game with or without the GRAND, nothing — and on a bought free game only the free game with the
    /// GRAND (it opens the free game anyway; nothing would be the opposite of what was bought): any other waits for a paid spin it fits.
    /// </summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            return false;
        }

        return (order.Kind, bet.ExtraLevel == Bought) switch
        {
            (SantaOrders.FreeGame, false) => order.Tier is null or JackpotTier.Grand,
            (SantaOrders.FreeGame, true) => order.Tier is JackpotTier.Grand,
            (SantaOrders.Nothing, false) => order.Tier is null,
            _ => false,
        };
    }

    /// <summary>The paid spin, or the bought free game's: an order first, then the auto-lose (never on a bought one), then the plain draw.</summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(carries);
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Santa.", nameof(bet));
        }

        var bought = bet.ExtraLevel == Bought;
        var source = OutcomeSource.Drawn;
        var scatters = bought;
        var blank = false;
        var ordered = false;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            source = OutcomeSource.Forced;
            scatters = order.Kind == SantaOrders.FreeGame;
            ordered = scatters && order.Tier == JackpotTier.Grand;
            blank = order.Kind == SantaOrders.Nothing;
        }
        else if (!bought && levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            source = OutcomeSource.AutoLose;
            blank = true;
        }

        var grid = Draw(_odds.Paid, random);
        if (scatters)
        {
            LayScatters(grid, random);
        }

        // A blank grid as the lever wants it, drawn again as often as the odds' tries allow (inside the spin's locked transaction); past them
        // the grid is the draw's and the lever laid nothing (an order waits for the next paid spin).
        for (var tries = 1; blank && !IsBlank(grid); tries++)
        {
            if (tries >= _odds.Tries)
            {
                return PaidStep(bet, Starting(bet, false), grid, random, OutcomeSource.Drawn) with { OrderWaits = levers.Order is not null };
            }

            grid = Draw(_odds.Paid, random);
        }

        return PaidStep(bet, Starting(bet, ordered), grid, random, source);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        if (argument != 0 || session.Next != command)
        {
            return null;
        }

        var bet = Ladder.At(session.BetLevel, session.ExtraLevel) ?? throw new InvalidOperationException("A session of no bet of Santa.");
        var table = session.Phase == SantaPhase.Free ? _odds.Free : _odds.Paid;
        if (command == PlayCommand.Respin)
        {
            // From the soft cap the new cells are drawn again until the grid ends the spin, as often as the tries allow: what was left may
            // still win as it falls, so the spin may go on past the cap.
            var taken = TakenOf(session.Grid);
            var capped = session.Tumbles + 1 >= _odds.StepCap;
            var grid = Fall(session.Grid, taken, table, random);
            for (var tries = 1; capped && !IsFinal(grid) && tries < _odds.Tries; tries++)
            {
                grid = Fall(session.Grid, taken, table, random);
            }

            // An order's GRAND waits for the paid spin's last step, which opens its free game: the tumbles before it carry the order along.
            var jackpotAt = session is { Phase: SantaPhase.Paid, JackpotOrdered: true } && IsFinal(grid) ? 1 + random.NextBelow(FreeSpins) : (int?)null;
            return Played(bet, session, PlayCommand.Respin, grid, [], GiftsFor(session, grid, random), jackpotAt);
        }

        if (command != PlayCommand.FreeSpin || session.Free is not { Left: > 0 } free)
        {
            return null;
        }

        // A free spin begins: one spin fewer to come, the grid drawn afresh, perhaps the sleigh's Santas on it.
        var spin = Draw(_odds.Free, random);
        var ordered = free.JackpotAt == free.Played + 1 && !session.Popped;
        int[] sleigh = ordered || random.NextBelow(1_000_000) < _odds.SleighPpm ? DropSleigh(spin, random) : [];
        // An order's spin is a sleigh's even when no reel is open to drop on: every reel then holds a Scatter or a Santa, so Santas are there.
        var begun = Begun(session, sleigh.Length > 0 || ordered);
        return Played(bet, begun, PlayCommand.FreeSpin, spin, sleigh, GiftsFor(begun, spin, random), null);
    }

    /// <summary>The session as a free spin begins: one spin fewer to come, the spin's win and tumbles from nothing, the sleigh's or not.</summary>
    public static SantaSession Begun(SantaSession session, bool sleigh)
    {
        ArgumentNullException.ThrowIfNull(session);
        var free = session.Free ?? throw new InvalidOperationException("A free spin of a session with no free game.");
        return session with { Free = free with { Left = free.Left - 1, Played = free.Played + 1 }, SpinCoins = 0, Tumbles = 0, Sleigh = sleigh };
    }

    /// <summary>
    /// A step played on a grid already decided — the paid spin's, a tumble's, a free spin's — and, at a spin's last step, the gifts its
    /// Santas open: the Elves are left to take away, or with none the wins pay and are, or the spin ends — gifts, the Elves' multiplier,
    /// three Scatters, the GRAND. Public for the tests of the recorded session.
    /// </summary>
    /// <param name="session">The session before the step (<see cref="Starting"/> for the paid spin; its free game begun for a free spin).</param>
    /// <param name="sleigh">The cells of the Santas the sleigh dropped, on a free spin's first step.</param>
    /// <param name="gifts">The gifts of the spin's last step, one a cell of <see cref="GiftCells"/> in its order; null at a step that is not the last.</param>
    /// <param name="jackpotAt">The spin of the free game this step opens that pops an order's GRAND; null for none.</param>
    public static Cc30SlotStep Played(
        CoinBet bet, SantaSession session, PlayCommand command, IReadOnlyList<SantaCell> grid, IReadOnlyList<int> sleigh, IReadOnlyList<SantaCell>? gifts, int? jackpotAt)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(sleigh);
        var free = session.Phase == SantaPhase.Free;
        // Elves first (docs/THIET-KE-SLOT-CC30-CASCADE.md SA6, as the client settles it): an Elf takes its number from the eMP* of the frame
        // it lands on (SlotReel9780.ts:65-69, DataStore9780.ts:75, 134) and the history draws no win line on a grid holding one
        // (SlotBetTableHistoryDetail9780.ts:71) — so a grid with Elves is an Elf step, its wins paid after the tumble. They are still there
        // then: a way win needs its symbol on each reel, and the tumble takes nothing from a reel but its Elves.
        IReadOnlyList<int> elves = [.. Enumerable.Range(0, SantaSymbols.Cells).Where(cell => grid[cell].Symbol == SantaSymbols.Elf)];
        var lines = elves.Count == 0 ? SantaLines.Read(grid) : [];
        var lineCoins = lines.Sum(line => line.Coins);
        var spinCoins = checked(session.SpinCoins + lineCoins);
        IReadOnlyList<int> taken = [.. lines.SelectMany(line => line.Cells).Distinct().Order()];
        var elfTimes = elves.Sum(cell => grid[cell].Value);
        var spinElf = free ? session.SpinElf : session.SpinElf + elfTimes;
        var gameFree = session.Free is { } game && free ? game with { Elf = game.Elf + elfTimes } : session.Free;
        if (taken.Count > 0 || elves.Count > 0)
        {
            var going = session with
            {
                Next = PlayCommand.Respin,
                Grid = [.. grid],
                SpinCoins = spinCoins,
                SpinElf = spinElf,
                Tumbles = command == PlayCommand.Respin ? session.Tumbles + 1 : 0,
                Removals = session.Removals + 1,
                Free = gameFree,
            };
            return Step(bet.Pay(lineCoins), false, new SantaShown(command, null, [.. grid], lines, taken, elves, [.. sleigh], spinCoins, lineCoins, 0, 0, free ? gameFree!.Elf : spinElf, false, going), going);
        }

        // The spin's last step: Santa opens his gifts, the Elves multiply lines and gifts (never the jackpot), Scatters open or add spins.
        var cells = GiftCells(grid);
        if ((gifts?.Count ?? 0) != cells.Count)
        {
            throw new ArgumentException($"A last step with {cells.Count} gift cells and {gifts?.Count ?? 0} gifts.", nameof(gifts));
        }

        var opened = grid.ToArray();
        for (var at = 0; at < cells.Count; at++)
        {
            opened[cells[at]] = gifts![at];
        }

        var giftCoins = Math.Min(GiftCoinsOf(opened), MostSpinCoins);
        var times = Math.Max(1, free ? gameFree!.Elf : spinElf);
        var spinWon = Math.Min(checked((spinCoins + giftCoins) * times), Math.Max(MostSpinCoins, spinCoins));
        var jackpot = !session.Popped && opened.Any(cell => cell.Symbol == SantaSymbols.Jackpot);
        var scatters = grid.Count(cell => cell.Symbol == SantaSymbols.Scatter);
        var freeSpinsWon = 0;
        SantaFree? after = gameFree;
        var phase = session.Phase;
        if (!free && scatters >= 3)
        {
            after = new SantaFree(FreeSpins, FreeSpins, 0, 0, jackpotAt);
            phase = SantaPhase.Free;
            freeSpinsWon = FreeSpins;
        }
        else if (free && scatters >= 3)
        {
            after = gameFree! with { Left = gameFree.Left + MoreSpins, Total = gameFree.Total + MoreSpins };
        }

        var goesOn = phase == SantaPhase.Free && after!.Left > 0;
        var ended = session with
        {
            Phase = goesOn ? SantaPhase.Free : SantaPhase.Finished,
            Next = goesOn ? PlayCommand.FreeSpin : null,
            Grid = opened,
            SpinCoins = 0,
            SpinElf = 0,
            Tumbles = 0,
            Sleigh = false,
            Free = after,
            Popped = session.Popped || jackpot,
            PaidGrid = free ? session.PaidGrid : goesOn ? opened : null,
        };
        var won = checked(spinWon - session.SpinCoins);
        var shown = new SantaShown(command, [.. grid], opened, [], [], [], [.. sleigh], spinWon, won, giftCoins, freeSpinsWon, free ? gameFree!.Elf : spinElf, jackpot, ended);
        return Step(bet.Pay(won), jackpot, shown, ended);
    }

    /// <summary>The session a paid spin opens, before it is read.</summary>
    public static SantaSession Starting(CoinBet bet, bool jackpotOrdered) =>
        new(bet.BetLevel, bet.ExtraLevel, SantaPhase.Paid, null, [], 0, 0, 0, 0, false, null, false, jackpotOrdered);

    /// <summary>The cells Santa turns into gifts at a spin's last step: in the reel of each Santa, every cell from the top down to him.</summary>
    public static IReadOnlyList<int> GiftCells(IReadOnlyList<SantaCell> grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var cells = new List<int>();
        for (var reel = 0; reel < SantaSymbols.Reels; reel++)
        {
            for (var row = 0; row < SantaSymbols.Rows; row++)
            {
                if (grid[(reel * SantaSymbols.Rows) + row].Symbol == SantaSymbols.Santa)
                {
                    cells.AddRange(Enumerable.Range(reel * SantaSymbols.Rows, row + 1));
                    break;
                }
            }
        }

        return cells;
    }

    /// <summary>What a grid's opened gifts pay in coins: the paying ones added, times every multiplying reindeer (9780_Info_2).</summary>
    public static long GiftCoinsOf(IReadOnlyList<SantaCell> grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        long coins = 0;
        long times = 1;
        foreach (var cell in grid)
        {
            switch (cell.Symbol)
            {
                case SantaSymbols.Coin or SantaSymbols.Reindeer:
                    coins = checked(coins + cell.Value);
                    break;
                case SantaSymbols.Multiplier:
                    times = checked(times * cell.Value);
                    break;
            }
        }

        return checked(coins * times);
    }

    /// <summary>What the next step takes away from a grid: its Elves, or with none the cells of its wins.</summary>
    public static bool[] TakenOf(IReadOnlyList<SantaCell> grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var taken = new bool[SantaSymbols.Cells];
        for (var cell = 0; cell < SantaSymbols.Cells; cell++)
        {
            taken[cell] = grid[cell].Symbol == SantaSymbols.Elf;
        }

        if (!taken.Contains(true))
        {
            foreach (var cell in SantaLines.Read(grid).SelectMany(line => line.Cells))
            {
                taken[cell] = true;
            }
        }

        return taken;
    }

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static SantaSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<SantaSession>(state, Json) ?? throw new InvalidOperationException("A Santa session that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static SantaShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<SantaShown>(shown, Json) ?? throw new InvalidOperationException("A Santa step that shows nothing.");
    }

    // A grid with no win, no Elf, no Santa and fewer than three Scatters: a spin that ends at once and pays nothing.
    private static bool IsBlank(IReadOnlyList<SantaCell> grid) =>
        IsFinal(grid) && grid.All(cell => cell.Symbol != SantaSymbols.Santa) && grid.Count(cell => cell.Symbol == SantaSymbols.Scatter) < 3;

    // A grid at which the spin ends: nothing to take away.
    private static bool IsFinal(IReadOnlyList<SantaCell> grid) =>
        SantaLines.Read(grid).Count == 0 && grid.All(cell => cell.Symbol != SantaSymbols.Elf);

    private Cc30SlotStep PaidStep(CoinBet bet, SantaSession session, SantaCell[] grid, IRandomSource random, OutcomeSource source)
    {
        var jackpotAt = session.JackpotOrdered ? 1 + random.NextBelow(FreeSpins) : (int?)null;
        return Played(bet, session, PlayCommand.NormalSpin, grid, [], GiftsFor(session, grid, random), jackpotAt) with { Source = source };
    }

    // The gifts of a grid at which the spin ends, one a gift cell; on a sleigh's spin one of them may be the red-nosed reindeer — always on
    // the spin an order's GRAND pops at. Null for a grid the spin goes on from.
    private SantaCell[]? GiftsFor(SantaSession session, IReadOnlyList<SantaCell> grid, IRandomSource random)
    {
        if (!IsFinal(grid))
        {
            return null;
        }

        var cells = GiftCells(grid);
        var gifts = new SantaCell[cells.Count];
        for (var at = 0; at < gifts.Length; at++)
        {
            var kind = _odds.Gifts.Draw(random);
            gifts[at] = kind switch
            {
                SantaSymbols.Coin => new SantaCell(kind, _odds.CoinCoins.Draw(random)),
                SantaSymbols.Reindeer => new SantaCell(kind, _odds.ReindeerCoins.Draw(random)),
                _ => new SantaCell(kind, _odds.ReindeerTimes.Draw(random)),
            };
        }

        var ordered = session.Free is { } free && free.JackpotAt == free.Played;
        if (gifts.Length > 0 && session.Phase == SantaPhase.Free && session.Sleigh && !session.Popped
            && (ordered || random.NextBelow(1_000_000) < _odds.JackpotPpm))
        {
            gifts[random.NextBelow(gifts.Length)] = new SantaCell(SantaSymbols.Jackpot);
        }

        return gifts;
    }

    // A grid drawn afresh, reel by reel: a reel holds one Scatter at the most, one Santa at the most, never both (SA3, SA8).
    private SantaCell[] Draw(IReadOnlyList<WeightedSymbols> table, IRandomSource random)
    {
        var grid = new SantaCell[SantaSymbols.Cells];
        for (var reel = 0; reel < SantaSymbols.Reels; reel++)
        {
            var (scatter, santa) = (false, false);
            for (var row = 0; row < SantaSymbols.Rows; row++)
            {
                grid[(reel * SantaSymbols.Rows) + row] = DrawCell(table[reel], ref scatter, ref santa, random);
            }
        }

        return grid;
    }

    // A tumble: the cells taken go, what is left falls, the reels fill from the top, each reel keeping one Scatter and one Santa at the most.
    private SantaCell[] Fall(IReadOnlyList<SantaCell> grid, bool[] taken, IReadOnlyList<WeightedSymbols> table, IRandomSource random)
    {
        var scatters = new bool[SantaSymbols.Reels];
        var santas = new bool[SantaSymbols.Reels];
        for (var cell = 0; cell < SantaSymbols.Cells; cell++)
        {
            if (!taken[cell])
            {
                scatters[cell / SantaSymbols.Rows] |= grid[cell].Symbol == SantaSymbols.Scatter;
                santas[cell / SantaSymbols.Rows] |= grid[cell].Symbol == SantaSymbols.Santa;
            }
        }

        return Tumble.Drop([.. grid], SantaSymbols.Rows, taken, (reel, _) => DrawCell(table[reel], ref scatters[reel], ref santas[reel], random));
    }

    private SantaCell DrawCell(WeightedSymbols reel, ref bool scatter, ref bool santa, IRandomSource random)
    {
        while (true)
        {
            var symbol = reel.Draw(random);
            if (symbol == SantaSymbols.Scatter && (scatter || santa))
            {
                continue;
            }

            if (symbol == SantaSymbols.Santa && (santa || scatter))
            {
                continue;
            }

            scatter |= symbol == SantaSymbols.Scatter;
            santa |= symbol == SantaSymbols.Santa;
            return new SantaCell(symbol, symbol == SantaSymbols.Elf ? _odds.ElfTimes.Draw(random) : 0);
        }
    }

    // Three Scatters laid, one on each of reels 1, 3, 5 (an order's free game, a bought one): a Scatter or a Santa already there drawn again as
    // a paying symbol, then a Scatter on a row drawn.
    private static void LayScatters(SantaCell[] grid, IRandomSource random)
    {
        foreach (var reel in ScatterReels)
        {
            for (var row = 0; row < SantaSymbols.Rows; row++)
            {
                var cell = (reel * SantaSymbols.Rows) + row;
                if (grid[cell].Symbol is SantaSymbols.Scatter or SantaSymbols.Santa)
                {
                    grid[cell] = new SantaCell(SantaSymbols.Paying[random.NextBelow(SantaSymbols.Paying.Count)]);
                }
            }

            grid[(reel * SantaSymbols.Rows) + random.NextBelow(SantaSymbols.Rows)] = new SantaCell(SantaSymbols.Scatter);
        }
    }

    // The sleigh: Santas on reels drawn among those with no Scatter and no Santa, one a reel, on a row drawn (SA9). The cells it dropped on.
    private int[] DropSleigh(SantaCell[] grid, IRandomSource random)
    {
        var open = Enumerable.Range(0, SantaSymbols.Reels)
            .Where(reel => Enumerable.Range(reel * SantaSymbols.Rows, SantaSymbols.Rows).All(cell => grid[cell].Symbol is not (SantaSymbols.Scatter or SantaSymbols.Santa)))
            .ToList();
        var drops = Math.Min(open.Count, _odds.SleighSantas.Draw(random));
        var cells = new List<int>();
        for (var at = 0; at < drops; at++)
        {
            var reel = open[random.NextBelow(open.Count)];
            open.Remove(reel);
            var cell = (reel * SantaSymbols.Rows) + random.NextBelow(SantaSymbols.Rows);
            grid[cell] = new SantaCell(SantaSymbols.Santa);
            cells.Add(cell);
        }

        return [.. cells.Order()];
    }

    private static Cc30SlotStep Step(long won, bool jackpot, SantaShown shown, SantaSession after) =>
        new(
            won,
            jackpot ? new JackpotPop(JackpotTier.Grand, 0) : null,
            after.Next,
            JsonSerializer.Serialize(after, Json),
            JsonSerializer.Serialize(shown, Json),
            OutcomeSource.Drawn);
}
