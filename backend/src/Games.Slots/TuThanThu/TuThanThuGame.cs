using System.Text.Json;
using Games.Slots.Cc30;

namespace Games.Slots.TuThanThu;

/// <summary>A Tứ Thần Thú play session between its steps.</summary>
/// <param name="BetLevel">The session's bet level.</param>
/// <param name="Grid">The grid as the last step left it (<c>mx</c>): its clusters are what the next tumble takes away.</param>
/// <param name="Collected">The bar (<c>wst</c>): every cluster's cells since the paid spin, a Wild counted in each cluster it is in.</param>
/// <param name="Ran">The guardians that have acted, 0 to 4, in order; 4 is Chu Tước, which then turns the gems of every later step.</param>
/// <param name="Popped">The level's GRAND popped in this session: it pops once, when the bar first reaches 350.</param>
/// <param name="Steps">The later steps played (<c>fg</c>): a chain's soft cap counts them (C9).</param>
/// <param name="FreeWonCoins">What the later steps paid, in coins (<c>fa</c>): the jackpot apart.</param>
/// <param name="Target">The bar an operator's order leads the chain to (TT8); null for a chain as drawn.</param>
public sealed record TuThanThuSession(
    int BetLevel, IReadOnlyList<short> Grid, int Collected, int Ran, bool Popped, int Steps, long FreeWonCoins, int? Target);

/// <summary>What one step of a Tứ Thần Thú session shows: the frame is built from this alone, the first time and on a resend alike.</summary>
/// <param name="Before">The grid after the tumble and before Chu Tước turns its gems (<c>mx0</c>); null before Chu Tước acts.</param>
/// <param name="Grid">The grid after the step (<c>mx</c>).</param>
/// <param name="Lines">The grid's clusters that pay (<c>pl</c>).</param>
/// <param name="Feature">The guardian the step tells (<c>fr</c>): the one it ran, or Chu Tước at every step once it acts; 0 for none.</param>
/// <param name="Next">The guardian the next step runs, told while the grid holds no cluster (<c>uf</c>); 0 for none.</param>
/// <param name="Remaining">What the client is told is left to play (<c>fRe</c>): a tumble while the grid holds a cluster, and each guardian waiting.</param>
/// <param name="Jackpot">The step popped the level's GRAND.</param>
/// <param name="After">The session after the step.</param>
public sealed record TuThanThuShown(
    PlayCommand Command,
    IReadOnlyList<short>? Before,
    IReadOnlyList<short> Grid,
    IReadOnlyList<TuThanThuCluster> Lines,
    int Feature,
    int Next,
    int Remaining,
    bool Jackpot,
    TuThanThuSession After)
{
    /// <summary>The guardians the bar has freed by this step (<c>wf</c>), 0 to 4.</summary>
    public int Freed => TuThanThuGame.FreedBy(After.Collected);

    /// <summary>What the step's clusters pay, in coins (<c>wa</c> over the coin).</summary>
    public long WonCoins => Lines.Sum(line => (long)line.Coins);
}

/// <summary>The kinds of an operator's order for a Tứ Thần Thú paid spin (docs/THIET-KE-SLOT-CC30-CASCADE.md TT8).</summary>
public static class TuThanThuOrders
{
    /// <summary>A chain led until the bar frees Huyền Vũ (10).</summary>
    public const short Turtle = 1;

    /// <summary>A chain led until the bar frees Thanh Long (30).</summary>
    public const short Dragon = 2;

    /// <summary>A chain led until the bar frees Bạch Hổ (50).</summary>
    public const short Tiger = 3;

    /// <summary>A chain led until the bar frees Chu Tước (70).</summary>
    public const short Phoenix = 4;

    /// <summary>A chain led until the bar reaches 350: the level's GRAND pops.</summary>
    public const short Jackpot = 5;

    /// <summary>A paid spin with no cluster: the session ends at once.</summary>
    public const short Nothing = 6;

    /// <summary>The bar an order leads the chain to; null for an order that leads none.</summary>
    public static int? TargetOf(short kind) => kind switch
    {
        Turtle => TuThanThuGame.Thresholds[0],
        Dragon => TuThanThuGame.Thresholds[1],
        Tiger => TuThanThuGame.Thresholds[2],
        Phoenix => TuThanThuGame.Thresholds[3],
        Jackpot => TuThanThuGame.JackpotAt,
        _ => null,
    };
}

/// <summary>
/// Tứ Thần Thú (gid 411, the client's FOURTT; bundle cc30-tuthanthu-9948, service "9966"): a grid of five by five that pays clusters of
/// four cells or more, each cluster taken away and the reels refilled while one pays — each tumble a step of its own (<c>fg</c>). The
/// cells of every cluster fill a bar that frees the four guardians at 10, 30, 50 and 70, each acting once the grid holds no cluster:
/// Huyền Vũ takes the gems away, Thanh Long lays four Wilds, Bạch Hổ lays one special symbol on the thirteen even cells, Chu Tước turns
/// every gem of every later step into a special symbol. At 350 the level's GRAND pops and the chain plays on. Wire:
/// docs/HOP-DONG-SLOT-CC30-CASCADE.md §2; rules as approved: docs/THIET-KE-SLOT-CC30-CASCADE.md §3.2, §7.
/// </summary>
public sealed class TuThanThuGame : ICc30Slot
{
    public const short Gid = 411;

    /// <summary>
    /// The bar that pops the level's GRAND (Info_8). No paid spin reaches it: a symbol's cell is in one cluster and a Wild in at most one
    /// cluster a symbol, eight in all, so one grid adds at most 8 × 25 = 200; it pops at a later step (the client reads <c>jp</c> only there).
    /// </summary>
    public const int JackpotAt = 350;

    /// <summary>The bar that frees each guardian, Huyền Vũ first (Info_4–7; the join's eData).</summary>
    public static readonly IReadOnlyList<int> Thresholds = [10, 30, 50, 70];

    /// <summary>Where Thanh Long lays its Wilds (Info_5; the recording's "2;6, 8, 16, 18"): reels 2 and 4, the only ones the client replaces.</summary>
    public static readonly IReadOnlyList<int> DragonCells = [6, 8, 16, 18];

    /// <summary>The cells Bạch Hổ lays its symbol on (Info_6; the recording's "3;0, 2, …, 24"): the thirteen even cells, the corners among them.</summary>
    public static readonly IReadOnlyList<int> TigerCells = [.. Enumerable.Range(0, TuThanThuSymbols.Cells).Where(cell => cell % 2 == 0)];

    /// <summary>
    /// The eight bets, by total: 1,000 … 500,000 (Info_1); a coin is a twentieth of the total (PAY_LINE_LENGTH 20, Config9948.ts:202;
    /// Bet9948.ts:64-65), and the one extra level, keyed 0, is the 20 coins (EXTRA_BETS {0: 1}, Config9948.ts:39-42).
    /// </summary>
    public static readonly BetLadder Ladder = new([50, 250, 500, 1_000, 2_500, 5_000, 10_000, 25_000], [20], firstExtraKey: 0);

    /// <summary>
    /// The GRAND of each bet: a seed of 1,000 total bets — 20,000 coins (the recording's trialJpl: 1,000,000 … 500,000,000), fed 1% of
    /// every paid spin's bet (trialJpl at level 4: +200 a spin of 20,000). C4.
    /// </summary>
    public static readonly JackpotLadder Pools = new([(JackpotTier.Grand, 20_000, 100)]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private readonly TuThanThuOdds _odds;

    public TuThanThuGame()
        : this(TuThanThuOdds.Approved)
    {
    }

    /// <summary>A game by other odds: the tests' reckoning of the return.</summary>
    public TuThanThuGame(TuThanThuOdds odds)
    {
        ArgumentNullException.ThrowIfNull(odds);
        _odds = odds;
    }

    public string ServiceId => "9966";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>Tứ Thần Thú carries nothing from one session to the next: its bar starts at 0 each paid spin (Info_3).</summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>The guardians a bar has freed, 0 to 4.</summary>
    public static int FreedBy(int collected) => Thresholds.Count(threshold => collected >= threshold);

    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            return false;
        }

        return order.Kind switch
        {
            TuThanThuOrders.Jackpot => order.Tier is null or JackpotTier.Grand,
            >= TuThanThuOrders.Turtle and <= TuThanThuOrders.Phoenix or TuThanThuOrders.Nothing => order.Tier is null,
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
            throw new ArgumentException("Not a bet of Tứ Thần Thú.", nameof(bet));
        }

        var source = OutcomeSource.Drawn;
        int? target = null;
        var blank = false;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            source = OutcomeSource.Forced;
            target = TuThanThuOrders.TargetOf(order.Kind);
            blank = order.Kind == TuThanThuOrders.Nothing;
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            source = OutcomeSource.AutoLose;
            blank = true;
        }

        // A grid the lever wants: drawn again, as often as the odds' tries allow. The paid spin runs inside its ledger transaction, the
        // wallet locked: odds that make the wanted grid near impossible must not hold it. Past the tries the grid is the draw's, the lever
        // laid nothing (an order stays waiting for the player's next paid spin).
        var grid = Draw(random);
        for (var tries = 1; (blank || target is not null) && Wanted(grid, blank) is false; tries++)
        {
            if (tries >= _odds.Tries)
            {
                return Played(bet, Starting(bet, null), PlayCommand.NormalSpin, null, grid, 0, 0, OutcomeSource.Drawn) with { OrderWaits = levers.Order is not null };
            }

            grid = Draw(random);
        }

        return Played(bet, Starting(bet, target), PlayCommand.NormalSpin, null, grid, 0, 0, source);

        static bool Wanted(short[] grid, bool blank) => TuThanThuClusters.Read(grid).Count == 0 == blank;
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (command != PlayCommand.FreeSpin || argument != 0)
        {
            return null;
        }

        var session = Read(state);
        var bet = Ladder.At(session.BetLevel, Ladder.FirstExtraKey) ?? throw new InvalidOperationException("A session of no bet of Tứ Thần Thú.");
        var lines = TuThanThuClusters.Read([.. session.Grid]);
        if (lines.Count > 0)
        {
            // A tumble: the clusters go, the reels refill; once Chu Tước has acted it turns the gems of the grid the tumble leaves.
            var taken = Taken(lines);
            var (grid, before) = Choose(session, session.Ran, () =>
            {
                var fallen = Tumble.Drop([.. session.Grid], TuThanThuSymbols.Rows, taken, (_, _) => _odds.Cells.Draw(random));
                return session.Ran >= 4 ? (Turn(fallen, random), fallen) : (fallen, null);
            });
            return Played(bet, session, PlayCommand.FreeSpin, before, grid, session.Ran, 0, OutcomeSource.Drawn);
        }

        if (FreedBy(session.Collected) <= session.Ran)
        {
            return null;
        }

        var guardian = session.Ran + 1;
        // Thanh Long's act draws nothing: there is nothing to draw again (the step before it was, GoesOn).
        var (acted, turned) = guardian == 2
            ? Act(guardian, [.. session.Grid], random)
            : Choose(session, guardian, () => Act(guardian, [.. session.Grid], random));
        return Played(bet, session, PlayCommand.FreeSpin, turned, acted, guardian, guardian, OutcomeSource.Drawn);
    }

    /// <summary>
    /// A step played on a grid already decided — the paid spin's, a tumble's or a guardian's: its clusters pay, fill the bar, free
    /// guardians and pop the GRAND at 350. Public for the tests of the recorded session.
    /// </summary>
    /// <param name="session">The session before the step (<see cref="Starting"/> for the paid spin).</param>
    /// <param name="before">The grid before Chu Tước turned it (<c>mx0</c>); null before Chu Tước acts.</param>
    /// <param name="ran">The guardians that have acted after the step.</param>
    /// <param name="feature">The guardian the step ran; 0 for the paid spin and a tumble.</param>
    public static Cc30SlotStep Played(
        CoinBet bet, TuThanThuSession session, PlayCommand command, IReadOnlyList<short>? before, IReadOnlyList<short> grid, int ran, int feature, OutcomeSource source)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(grid);
        var lines = TuThanThuClusters.Read([.. grid]);
        var collected = checked(session.Collected + lines.Sum(line => line.Size));
        var later = command != PlayCommand.NormalSpin;
        var jackpot = later && !session.Popped && collected >= JackpotAt;
        var coins = lines.Sum(line => (long)line.Coins);
        var after = session with
        {
            Grid = [.. grid],
            Collected = collected,
            Ran = ran,
            Popped = session.Popped || jackpot,
            Steps = later ? session.Steps + 1 : 0,
            FreeWonCoins = later ? checked(session.FreeWonCoins + coins) : 0,
        };

        var waiting = Math.Max(0, FreedBy(collected) - ran);
        var remaining = (lines.Count > 0 ? 1 : 0) + waiting;
        var shown = new TuThanThuShown(
            command,
            before is null ? null : [.. before],
            [.. grid],
            lines,
            feature != 0 ? feature : (ran >= 4 ? 4 : 0),
            lines.Count == 0 && waiting > 0 ? ran + 1 : 0,
            remaining,
            jackpot,
            after);
        return new Cc30SlotStep(
            bet.Pay(coins),
            jackpot ? new JackpotPop(JackpotTier.Grand, 0) : null,
            remaining > 0 ? PlayCommand.FreeSpin : null,
            JsonSerializer.Serialize(after, Json),
            JsonSerializer.Serialize(shown, Json),
            source);
    }

    /// <summary>The session a paid spin opens, before it is read: an empty bar.</summary>
    public static TuThanThuSession Starting(CoinBet bet, int? target) => new(bet.BetLevel, [], 0, 0, false, 0, 0, target);

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static TuThanThuSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<TuThanThuSession>(state, Json) ?? throw new InvalidOperationException("A Tứ Thần Thú session that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static TuThanThuShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<TuThanThuShown>(shown, Json) ?? throw new InvalidOperationException("A Tứ Thần Thú step that shows nothing.");
    }

    /// <summary>The cells a tumble takes away: every cell of every cluster, its Wilds among them.</summary>
    public static bool[] Taken(IReadOnlyList<TuThanThuCluster> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var taken = new bool[TuThanThuSymbols.Cells];
        foreach (var cell in lines.SelectMany(line => line.Cells))
        {
            taken[cell] = true;
        }

        return taken;
    }

    // A guardian acting on a grid that holds no cluster (§2.5): the grid after it, and the grid Chu Tước turned (mx0 = mx at its first step).
    private (short[] Grid, short[]? Before) Act(int guardian, short[] grid, IRandomSource random)
    {
        switch (guardian)
        {
            case 1:
                var gems = new bool[TuThanThuSymbols.Cells];
                for (var cell = 0; cell < gems.Length; cell++)
                {
                    gems[cell] = TuThanThuSymbols.IsPlain(grid[cell]);
                }

                return (Tumble.Drop(grid, TuThanThuSymbols.Rows, gems, (_, _) => _odds.Cells.Draw(random)), null);
            case 2:
                foreach (var cell in DragonCells)
                {
                    grid[cell] = TuThanThuSymbols.Wild;
                }

                return (grid, null);
            case 3:
                var laid = _odds.Tiger.Draw(random);
                foreach (var cell in TigerCells)
                {
                    grid[cell] = laid;
                }

                return (grid, null);
            default:
                var turned = Turn(grid, random);
                return (turned, turned);
        }
    }

    // Chu Tước's turn (TT5): each gem on the grid becomes one special symbol drawn for it, the same for every cell of that gem.
    private short[] Turn(short[] grid, IRandomSource random)
    {
        var turned = (short[])grid.Clone();
        foreach (var gem in TuThanThuSymbols.Plain)
        {
            if (Array.IndexOf(grid, gem) < 0)
            {
                continue;
            }

            var into = _odds.Phoenix.Draw(random);
            for (var cell = 0; cell < turned.Length; cell++)
            {
                if (grid[cell] == gem)
                {
                    turned[cell] = into;
                }
            }
        }

        return turned;
    }

    // A later step's draw, as levers want it: from the soft cap on, one that leaves no cluster (C9); while an order leads the chain to its bar,
    // one that keeps the chain going — a cluster, or a guardian freed to act (TT8). Only cells and choices no one has seen are drawn again.
    private (short[] Grid, short[]? Before) Choose(TuThanThuSession session, int ran, Func<(short[] Grid, short[]? Before)> draw)
    {
        var capped = session.Steps + 1 >= _odds.StepCap;
        var led = !capped && session.Target is { } target && session.Collected < target;
        if (!capped && !led)
        {
            return draw();
        }

        var last = draw();
        for (var tries = 1; ; tries++)
        {
            var lines = TuThanThuClusters.Read(last.Grid);
            if ((capped ? lines.Count == 0 : GoesOn(last.Grid, lines, session.Collected, ran)) || tries >= _odds.Tries)
            {
                return last;
            }

            last = draw();
        }
    }

    // Whether a chain goes on past a grid: a cluster, or a guardian freed to act whose act goes on in its turn. Thanh Long's act draws
    // nothing (four Wilds, always the same cells), so the grid before it is drawn again until the Wilds make a cluster or free Bạch Hổ.
    private static bool GoesOn(short[] grid, IReadOnlyList<TuThanThuCluster> lines, int collected, int ran)
    {
        if (lines.Count > 0)
        {
            return true;
        }

        if (FreedBy(collected) <= ran)
        {
            return false;
        }

        if (ran + 1 != 2)
        {
            return true;
        }

        var wilds = (short[])grid.Clone();
        foreach (var cell in DragonCells)
        {
            wilds[cell] = TuThanThuSymbols.Wild;
        }

        var after = TuThanThuClusters.Read(wilds);
        return after.Count > 0 || FreedBy(collected + after.Sum(line => line.Size)) > 2;
    }

    private short[] Draw(IRandomSource random)
    {
        var grid = new short[TuThanThuSymbols.Cells];
        for (var cell = 0; cell < grid.Length; cell++)
        {
            grid[cell] = _odds.Cells.Draw(random);
        }

        return grid;
    }
}
