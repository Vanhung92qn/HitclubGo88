using System.Text.Json;
using Games.Slots.Cc30;
using static Games.Slots.TuLinh.TuLinhSymbols;

namespace Games.Slots.TuLinh;

/// <summary>Where a Kho Báu Tứ Linh session stands: what it waits for.</summary>
public enum TuLinhPhase : short
{
    Finished = 0,

    /// <summary>Waiting for the player to choose FREE GAME or TOP UP (<c>fo</c>).</summary>
    FreeOption = 1,

    /// <summary>Waiting for a free spin of whichever was chosen (<c>fg</c>).</summary>
    FreeGame = 2,

    /// <summary>Waiting for a pot of the golden bowl (<c>mg</c>).</summary>
    Bowl = 3,
}

/// <summary>Which free game is in play, as the client's <c>freeGameType</c>.</summary>
public static class TuLinhFreeTypes
{
    public const int None = 0;

    /// <summary>FREE GAME: eight spins of beasts and gems (page_4.png).</summary>
    public const int FreeGame = 1;

    /// <summary>TOP UP: six spins of a sticky board (page_5.png).</summary>
    public const int TopUp = 2;
}

/// <summary>
/// A Kho Báu Tứ Linh play session between its steps.
/// </summary>
/// <param name="Paid">The paid spin's board: what every frame of the session shows as its <c>normalGame*</c>.</param>
/// <param name="LastFree">The FREE GAME spin played last; null while none has been.</param>
/// <param name="TopUp">The TOP UP board; null unless TOP UP is the free game in play.</param>
/// <param name="FreeType">0, <see cref="TuLinhFreeTypes.FreeGame"/> or <see cref="TuLinhFreeTypes.TopUp"/>.</param>
/// <param name="FreeLeft">Free spins still to come (<c>freeGameRemain</c>).</param>
/// <param name="FreeTotal">Free spins granted in all (<c>freeGameTotal</c>).</param>
/// <param name="FreePlayed">Free spins played (<c>extend.freeGameRealPlay</c>).</param>
/// <param name="FreeWonCoins">What the free spins have paid so far, in coins (<c>freeGameWinAmount</c>).</param>
/// <param name="GemCoins">What the FREE GAME's gems have paid so far (<c>extend.totalScatterCredit</c>).</param>
/// <param name="RoundJackpot">
/// The jackpot this round of free spins will pop, drawn once as the round opens and told on its last spin; null for a round that
/// pops none. Kept here so a player who comes back mid-round meets the draw the round was opened with.
/// </param>
/// <param name="Bowl">The golden bowl's twelve pots, laid around the tier it will pay; empty when no bowl opened. Never shown.</param>
/// <param name="Open">What each pot showed, 0 for one not yet opened (<c>bonusGameMatrix</c>).</param>
/// <param name="BowlTier">The jackpot the bowl will pay; null when no bowl opened.</param>
public sealed record TuLinhSession(
    int BetLevel,
    int ExtraLevel,
    TuLinhPhase Phase,
    TuLinhSpin Paid,
    TuLinhSpin? LastFree,
    TuLinhTopUp? TopUp,
    int FreeType,
    int FreeLeft,
    int FreeTotal,
    int FreePlayed,
    long FreeWonCoins,
    long GemCoins,
    JackpotTier? RoundJackpot,
    IReadOnlyList<short> Bowl,
    IReadOnlyList<short> Open,
    JackpotTier? BowlTier)
{
    /// <summary>How many pots are still shut (<c>bonusPlayRemain</c>).</summary>
    public int BowlLeft => Open.Count(pot => pot == 0);

    /// <summary>
    /// Whether a golden bowl was opened by this session at all. Read from <see cref="Open"/>, never from <see cref="Bowl"/>: the
    /// SHOWN session carries the lay cut out of it (<see cref="TuLinhShown"/>, so a frame can never hold a pot the player has not
    /// opened), and the frames are built from that one — asking <c>Bowl</c> there says "no bowl" on a spin that opened one.
    /// </summary>
    public bool HasBowl => Open.Count == TuLinhBowl.Pots;
}

/// <summary>What one step of a session shows. The frame is built from this alone, so it never holds a pot the player has not opened.</summary>
/// <param name="Spin">The board this step drew; null for a choice, for a TOP UP spin and for a pot of the bowl.</param>
/// <param name="TopUp">
/// The TOP UP board this step left; null for any other step. It stands here as well as in <paramref name="After"/> because the page
/// of a session still open reads a step without its <c>After</c> (game.slot_admin_seen, V470): a grid read from there would be a null.
/// </param>
/// <param name="Granted">The free spins a choice granted (<c>freeGameOptionResult.freeSpin</c>); 0 for any other step.</param>
/// <param name="Pot">The pot a <c>mg</c> opened (<c>bonusGameResult.symbolMini</c>); 0 for any other step.</param>
/// <param name="After">The session after this step, with the unopened pots cut out.</param>
public sealed record TuLinhShown(PlayCommand Command, TuLinhSpin? Spin, TuLinhTopUp? TopUp, int Granted, short Pot, TuLinhSession After);

/// <summary>The kinds of an operator's order for a paid spin (docs/TINH-NANG-CHO-PHEP.md).</summary>
public static class TuLinhOrders
{
    /// <summary>The golden bowl opens and pays the named jackpot.</summary>
    public const short Jackpot = 1;

    /// <summary>Six Scatters: the choice of free games opens.</summary>
    public const short FreeGame = 2;

    /// <summary>A spin that pays nothing and opens nothing.</summary>
    public const short Nothing = 3;
}

/// <summary>
/// Kho Báu Tứ Linh (gid 628, the client's bundle ktek_slot_9991, service "9991"): five reels of three, 243 ways read from reel 1,
/// an extra bet that buys the beasts in gold, six Scatters that open a choice between eight FREE GAME spins and six TOP UP spins,
/// a golden bowl a wild may open, and four jackpots at every one of the eight bet levels. The rules alone: no clock, no I/O, no
/// randomness of its own (CLAUDE.md §8). The wire: docs/cong/go88/HOP-DONG-KHO-BAU-TU-LINH.md; the rules and the choice of odds:
/// docs/cong/go88/THIET-KE-SLOT-KHO-BAU-TU-LINH.md.
/// </summary>
public sealed class TuLinhGame : ICc30Slot
{
    public const short Gid = 628;

    /// <summary>
    /// The eight bet levels' coins (Config9991.js:90-99 STEPS) and the five extra levels' coins a spin
    /// (Config9991.js:82-88 EXTRA_BET_STEPS). A spin costs coin × coins: 200 đ at the cheapest, 5,500,000 at the dearest.
    /// </summary>
    public static readonly BetLadder Ladder = new(
        [25, 125, 250, 1_250, 2_500, 12_500, 25_000, 62_500],
        [8, 18, 38, 68, 88]);

    /// <summary>
    /// The four pots of every bet level (page_2.png, page_3.png): seeds of 200, 2,000, 20,000 and 200,000 coins — a MINI of
    /// 500,000 đ at bet level 5, which is what the recorded bowl paid (503,300, the rest of it contributed) — fed 1 % of every
    /// paid spin in all.
    /// </summary>
    public static readonly JackpotLadder Pools = new(
    [
        (JackpotTier.Mini, 200, 15),
        (JackpotTier.Minor, 2_000, 20),
        (JackpotTier.Major, 20_000, 25),
        (JackpotTier.Grand, 200_000, 40),
    ]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9991";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>Kho Báu Tứ Linh carries nothing from one session to the next.</summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>
    /// What an operator may order of a paid spin: the golden bowl paying any of the four jackpots, the choice of free games, or a
    /// spin that does nothing. A jackpot the extra level has not unlocked cannot be ordered (<see cref="Fits"/>).
    /// </summary>
    public IReadOnlyList<Cc30SlotOrder> Orders { get; } =
    [
        new(TuLinhOrders.Jackpot, JackpotTier.Grand),
        new(TuLinhOrders.Jackpot, JackpotTier.Major),
        new(TuLinhOrders.Jackpot, JackpotTier.Minor),
        new(TuLinhOrders.Jackpot, JackpotTier.Mini),
        new(TuLinhOrders.FreeGame, null),
        new(TuLinhOrders.Nothing, null),
    ];

    /// <summary>
    /// The pools are the BET level's, which is the family's own default: T322/Jackpot.js keys the panel by
    /// <c>findKeyByValue(STEPS, currentBetData)</c> and T557/Jackpot9991.js does not override it, so the client reads
    /// TL_JP_&lt;bet level&gt;_&lt;tier&gt; — thirty-two keys, exactly the thirty-two of Config9991.js DEFAULT_TRIAL_JACKPOT.
    /// </summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        return Ladder.At(bet.BetLevel, bet.ExtraLevel) == bet && order.Kind switch
        {
            // A bowl pays only what the extra level has unlocked: an order of a locked tier waits for a spin that buys it.
            TuLinhOrders.Jackpot => order.Tier is { } tier && TuLinhReels.BowlUnlocked(bet.ExtraLevel).Contains(tier),
            TuLinhOrders.FreeGame or TuLinhOrders.Nothing => order.Tier is null,
            _ => false,
        };
    }

    Cc30SlotStep ICc30Slot.Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random) => Spin(bet, levers, random);

    /// <summary>
    /// The grid a step showed: a paid board, a FREE GAME board or a TOP UP board, with the cells its ways paid on lit. A choice
    /// and a pot of the bowl draw no board, so they show no grid.
    /// <para>
    /// 🔴 Nothing is MARKED: a mark is a SUB-symbol a cell carries OVER its own picture (the Witcher's twin swords), and Kho Báu
    /// Tứ Linh has none. Its blue Scatter and the TOP UP board's two gems are symbols in their own right and already the cell's
    /// own picture (<see cref="TuLinhTopUp.Matrix"/> writes them into the board), so marking them asked the admin's page to draw
    /// each one twice - and 628 has no mark picture at all, so the page drew none and every grid of a spin that carried a
    /// Scatter was called wrong (the e2e's grids, 28/12).
    /// </para>
    /// </summary>
    public Cc30SlotGrid? ReadGrid(string shown)
    {
        var step = ReadShown(shown);
        if (step.TopUp is { } board)
        {
            // An empty cell of the TOP UP board is drawn as no cell at all: the admin's grid has no picture for a hole, and a
            // hole is what it is (the client draws nothing there either).
            var cells = board.Matrix.Select(cell => cell == Blank ? Cc30SlotGrid.NoCell : cell).ToArray();
            return new Cc30SlotGrid(Reels, Rows, cells, [], [], true);
        }

        if (step.Spin is not { } spin)
        {
            return null;
        }

        var grid = spin.Matrix.ToArray();
        var lit = new SortedSet<int>();
        foreach (var win in spin.Wins)
        {
            foreach (var at in Table.Lit(grid, Rows, win, [new WildCount(spin.Free ? Gem : Wild, 1)]))
            {
                lit.Add(at);
            }
        }

        return new Cc30SlotGrid(Reels, Rows, grid, [.. lit], [], spin.Free);
    }

    /// <summary>The paid spin that opens a session: Kho Báu Tứ Linh reads no carry, and leaves none.</summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Kho Báu Tứ Linh.", nameof(bet));
        }

        TuLinhSpin spin;
        JackpotTier? bowl = null;
        OutcomeSource source;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            switch (order.Kind)
            {
                case TuLinhOrders.Jackpot:
                    spin = DrawWithWild(random, bet.ExtraLevel);
                    bowl = order.Tier!.Value;
                    break;
                case TuLinhOrders.FreeGame:
                    spin = TuLinhSpin.DrawFreeGame(random, bet.ExtraLevel);
                    break;
                default:
                    spin = TuLinhSpin.DrawBlank(random, bet.ExtraLevel);
                    break;
            }

            source = OutcomeSource.Forced;
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            spin = TuLinhSpin.DrawBlank(random, bet.ExtraLevel);
            source = OutcomeSource.AutoLose;
        }
        else
        {
            spin = TuLinhSpin.DrawPaid(random, bet.ExtraLevel);
            if (spin.HasWild && random.NextBelow(TuLinhReels.Ppm) < TuLinhReels.Bowl(bet.ExtraLevel))
            {
                bowl = TuLinhReels.BowlTier(bet.ExtraLevel, random);
            }

            source = OutcomeSource.Drawn;
        }

        return Opened(bet, spin, bowl, random, source);
    }

    /// <summary>The session a paid spin opens: what the store books and keeps for it. Public for the tests of recorded sessions.</summary>
    public static Cc30SlotStep Opened(CoinBet bet, TuLinhSpin spin, JackpotTier? bowl, IRandomSource random, OutcomeSource source)
    {
        ArgumentNullException.ThrowIfNull(spin);
        ArgumentNullException.ThrowIfNull(random);
        if (spin.Free)
        {
            throw new ArgumentException("A session opens on a paid spin.", nameof(spin));
        }

        // The bowl is laid around the jackpot it will pay before the player opens a pot; the choice of free games waits for it.
        var pots = bowl is { } tier ? TuLinhBowl.Lay(tier, random) : [];
        var session = new TuLinhSession(
            bet.BetLevel,
            bet.ExtraLevel,
            bowl is not null ? TuLinhPhase.Bowl : spin.OpensFreeGame ? TuLinhPhase.FreeOption : TuLinhPhase.Finished,
            spin,
            null,
            null,
            TuLinhFreeTypes.None,
            0,
            0,
            0,
            0,
            0,
            null,
            pots,
            bowl is null ? [] : new short[TuLinhBowl.Pots],
            bowl);
        return Step(bet, PlayCommand.NormalSpin, spin, 0, 0, session, 0, null, source);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        return (session.Phase, command) switch
        {
            (TuLinhPhase.Bowl, PlayCommand.MiniGame) => Opened(session, argument),
            (TuLinhPhase.FreeOption, PlayCommand.FreeSpinOption) => Chose(session, argument, random),
            (TuLinhPhase.FreeGame, PlayCommand.FreeSpin) => FreeSpun(session, random),
            _ => null,
        };
    }

    /// <summary>
    /// One pot of the golden bowl. Three of a kind pays that jackpot and ends the session, unless the paid spin also opened the
    /// choice of free games, which the bowl was played before. Null for a pot that is not there or is already open.
    /// </summary>
    public static Cc30SlotStep? Opened(TuLinhSession session, int pot)
    {
        ArgumentNullException.ThrowIfNull(session);
        // The lay itself is wanted here, so this asks for it by name: only the stored state carries it, never a shown one.
        if (session.Bowl.Count != TuLinhBowl.Pots || !session.HasBowl || pot < 0 || pot >= TuLinhBowl.Pots || session.Open[pot] != 0)
        {
            return null;
        }

        var open = session.Open.ToArray();
        open[pot] = session.Bowl[pot];
        var won = TuLinhBowl.Won(open);
        var after = session with
        {
            Open = open,
            Phase = won is null ? TuLinhPhase.Bowl
                : session.Paid.OpensFreeGame ? TuLinhPhase.FreeOption
                : TuLinhPhase.Finished,
        };
        return Step(BetOf(session), PlayCommand.MiniGame, null, 0, open[pot], after, 0, won, OutcomeSource.Drawn);
    }

    /// <summary>
    /// The choice of free game: FREE GAME grants eight spins of its own reels, TOP UP six spins of a board that opens on the paid
    /// spin's Scatters. The round's jackpot is drawn here and told on the round's last spin. Null for an option that is neither.
    /// </summary>
    public static Cc30SlotStep? Chose(TuLinhSession session, int option, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(random);
        if (option is not (TuLinhFreeTypes.FreeGame or TuLinhFreeTypes.TopUp))
        {
            return null;
        }

        var spins = option == TuLinhFreeTypes.FreeGame ? TuLinhReels.FreeSpins : TuLinhReels.TopUpSpins;
        var pops = random.NextBelow(TuLinhReels.Ppm) < TuLinhReels.RoundJackpot(session.ExtraLevel)
            ? TuLinhReels.RoundTier(session.ExtraLevel)
            : (JackpotTier?)null;
        var after = session with
        {
            Phase = TuLinhPhase.FreeGame,
            FreeType = option,
            FreeLeft = spins,
            FreeTotal = spins,
            RoundJackpot = pops,
            TopUp = option == TuLinhFreeTypes.TopUp ? TuLinhTopUp.Open(session.Paid.Scatters) : null,
        };
        return Step(BetOf(session), PlayCommand.FreeSpinOption, null, spins, 0, after, 0, null, OutcomeSource.Drawn);
    }

    /// <summary>One free spin of whichever free game is in play.</summary>
    public static Cc30SlotStep FreeSpun(TuLinhSession session, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(random);
        return session.FreeType switch
        {
            TuLinhFreeTypes.FreeGame => FreeGameSpun(session, TuLinhSpin.DrawFree(random, session.ExtraLevel)),
            TuLinhFreeTypes.TopUp => TopUpSpun(session, session.TopUp!.Spin(random, session.ExtraLevel)),
            _ => throw new InvalidOperationException("A free spin of a session that chose no free game."),
        };
    }

    /// <summary>One FREE GAME spin on an open session. Public for the tests of recorded sessions.</summary>
    public static Cc30SlotStep FreeGameSpun(TuLinhSession session, TuLinhSpin spin)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(spin);
        if (!spin.Free)
        {
            throw new ArgumentException("A FREE GAME is advanced by a free spin.", nameof(spin));
        }

        var credits = session.Paid.ScatterCredits;
        var won = spin.FreeCoins(credits);
        var left = session.FreeLeft - 1 + (spin.Retriggers ? TuLinhReels.FreeRetriggerSpins : 0);
        var after = session with
        {
            Phase = left > 0 ? TuLinhPhase.FreeGame : TuLinhPhase.Finished,
            LastFree = spin,
            FreeLeft = left,
            FreeTotal = session.FreeTotal + (spin.Retriggers ? TuLinhReels.FreeRetriggerSpins : 0),
            FreePlayed = session.FreePlayed + 1,
            FreeWonCoins = checked(session.FreeWonCoins + won),
            GemCoins = checked(session.GemCoins + ((long)spin.Gems * credits)),
        };
        return Step(BetOf(session), PlayCommand.FreeSpin, spin, 0, 0, after, won, Popped(after), OutcomeSource.Drawn);
    }

    /// <summary>One TOP UP spin on an open session: it pays once, at the round's last spin. Public for the tests of recorded sessions.</summary>
    public static Cc30SlotStep TopUpSpun(TuLinhSession session, TuLinhTopUp board)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(board);
        var plus = board.Plus.Count;
        var left = board.Full ? 0 : session.FreeLeft - 1 + plus;
        var won = left > 0 ? 0 : board.TotalCoins;
        var after = session with
        {
            Phase = left > 0 ? TuLinhPhase.FreeGame : TuLinhPhase.Finished,
            TopUp = board,
            FreeLeft = left,
            FreeTotal = session.FreeTotal + (board.Full ? 0 : plus),
            FreePlayed = session.FreePlayed + 1,
            FreeWonCoins = won,
        };
        return Step(BetOf(session), PlayCommand.FreeSpin, null, 0, 0, after, won, Popped(after), OutcomeSource.Drawn);
    }

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static TuLinhSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<TuLinhSession>(state, Json)
            ?? throw new InvalidOperationException("A Kho Báu Tứ Linh session that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static TuLinhShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<TuLinhShown>(shown, Json)
            ?? throw new InvalidOperationException("A Kho Báu Tứ Linh step that shows nothing.");
    }

    /// <summary>What a win of so many coins of the pay table pays at this bet: one coin is the bet level's coin (page_1.png, "1 xu = 25đ" at X1).</summary>
    public static long Pay(CoinBet bet, long coins) => bet.Pay(coins);

    /// <summary>The bet a session was opened at.</summary>
    public static CoinBet BetOf(TuLinhSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return Ladder.At(session.BetLevel, session.ExtraLevel)
            ?? throw new InvalidOperationException("A session of no bet of Kho Báu Tứ Linh.");
    }

    /// <summary>The round's jackpot, told on the round's LAST spin — which is how both recorded rounds told theirs.</summary>
    private static JackpotTier? Popped(TuLinhSession after) =>
        after.Phase == TuLinhPhase.Finished ? after.RoundJackpot : null;

    /// <summary>A paid board that shows at least one wild: what an ordered bowl is laid on.</summary>
    private static TuLinhSpin DrawWithWild(IRandomSource random, int extraLevel)
    {
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var spin = TuLinhSpin.DrawPaid(random, extraLevel);
            if (spin.HasWild)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No spin of Kho Báu Tứ Linh that shows a wild in {SpinChooser.LosingDraws} draws.");
    }

    private static Cc30SlotStep Step(
        CoinBet bet,
        PlayCommand command,
        TuLinhSpin? spin,
        int granted,
        short pot,
        TuLinhSession after,
        long wonCoins,
        JackpotTier? pops,
        OutcomeSource source)
    {
        var won = command == PlayCommand.NormalSpin ? spin!.LineCoins : wonCoins;
        var topUp = command == PlayCommand.FreeSpin && after.FreeType == TuLinhFreeTypes.TopUp ? after.TopUp : null;
        var shown = new TuLinhShown(command, spin, topUp, granted, pot, after with { Bowl = [] });
        return new Cc30SlotStep(
            Pay(bet, won),
            pops is { } tier ? new JackpotPop(tier, 0) : null,
            after.Phase switch
            {
                TuLinhPhase.Bowl => PlayCommand.MiniGame,
                TuLinhPhase.FreeOption => PlayCommand.FreeSpinOption,
                TuLinhPhase.FreeGame => PlayCommand.FreeSpin,
                _ => null,
            },
            JsonSerializer.Serialize(after, Json),
            JsonSerializer.Serialize(shown, Json),
            source);
    }
}
