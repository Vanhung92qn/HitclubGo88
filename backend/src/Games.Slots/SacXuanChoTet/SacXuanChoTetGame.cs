using System.Text.Json;
using Games.Slots.Cc30;
using static Games.Slots.SacXuanChoTet.SacXuanChoTetSymbols;

namespace Games.Slots.SacXuanChoTet;

/// <summary>Where a session of Sắc Xuân Chợ Tết stands: what it waits for.</summary>
public enum SacXuanChoTetPhase : short
{
    Finished = 0,

    /// <summary>Free spins are left: waiting for one (<c>fg</c>).</summary>
    FreeSpin = 1,

    /// <summary>A win took cells away, so the grid falls: waiting for the respin (<c>rg</c>).</summary>
    Respin = 2,
}

/// <summary>
/// A session of Sắc Xuân Chợ Tết between its steps: the paid spin it opened with, the board as it now stands, the free game
/// in play and what the snake and the horse have gathered in it.
/// </summary>
/// <param name="Paid">The paid spin's cells: what a resumed session shows as its <c>nMx</c>.</param>
/// <param name="Cells">The board as it stands, which the next respin falls from.</param>
/// <param name="Fell">The cells the last step's wins took away, which the next respin drops into.</param>
/// <param name="Free">Whether the last step belonged to the free game: a respin of one is subState 82, of the paid game 81.</param>
/// <param name="FreeLeftMultiply">The snake's multiplier the free game carries (<c>flmul</c>), ×2 until one is absorbed.</param>
/// <param name="FreeRightMultiply">The horse's multiplier the free game carries (<c>frmul</c>).</param>
/// <param name="FreeWonCoins">What the free SPINS have paid, in coins, counting no respin of theirs (<c>fa</c>).</param>
/// <param name="FreeRespinWonCoins">What the respins inside the free game have paid, in coins (<c>fra</c>).</param>
/// <param name="NormalRespinWonCoins">What the respins of the paid game have paid, in coins (<c>nra</c>).</param>
/// <param name="ChainWonCoins">What this fall has paid, in coins: the spin that started it and every respin after it (<c>cfa</c>).</param>
/// <param name="WonCoins">What the house has paid into the wallet, in coins, the jackpot's pool left out.</param>
/// <param name="Respins">How many respins the session has owed (<c>rta</c>).</param>
/// <param name="Popped">Whether the jackpot has already popped in this session.</param>
/// <param name="Forced">Whether an operator ordered the jackpot: the free game lays its three jackpot symbols (docs/TINH-NANG-CHO-PHEP.md).</param>
public sealed record SacXuanChoTetSession(
    int BetLevel,
    int ExtraLevel,
    SacXuanChoTetPhase Phase,
    IReadOnlyList<short> Paid,
    IReadOnlyList<short> Cells,
    IReadOnlyList<int> Fell,
    bool Free,
    int FreeLeft,
    int FreeTotal,
    int FreeLeftMultiply,
    int FreeRightMultiply,
    long FreeWonCoins,
    long FreeRespinWonCoins,
    long NormalRespinWonCoins,
    long ChainWonCoins,
    long WonCoins,
    int Respins,
    bool Popped,
    bool Forced);

/// <summary>What one step of a session shows: the board it drew and what it did, and the session after it.</summary>
/// <param name="FreeAwarded">The free spins this step gave: ten on a paid spin of three Scatters, one a Scatter inside the free game (<c>fg</c>).</param>
/// <param name="Popped">Whether the jackpot popped on this step.</param>
/// <param name="Free">
/// 🔴 Whether the step belongs to the free game. It is held HERE and not read off <paramref name="After"/> because the admin
/// page is served a step of an OPEN session with After cut out (game.slot_admin_seen), so
/// <see cref="SacXuanChoTetGame.ReadGrid"/> would read a null.
/// </param>
public sealed record SacXuanChoTetShown(
    PlayCommand Command,
    SacXuanChoTetBoard Board,
    int FreeAwarded,
    bool Popped,
    bool Free,
    SacXuanChoTetSession After);

/// <summary>The kinds of an operator's order for a paid spin of Sắc Xuân Chợ Tết (docs/TINH-NANG-CHO-PHEP.md).</summary>
public static class SacXuanChoTetOrders
{
    /// <summary>
    /// The jackpot: the paid spin opens the free game, and that free game lays three jackpot symbols on its first spin, which
    /// is the only way the GRAND pops. The money is never laid on an ordinary spin — the player plays the free game out.
    /// </summary>
    public const short Jackpot = 1;

    /// <summary>Three Scatters: the free game opens.</summary>
    public const short FreeGame = 2;

    /// <summary>A spin that pays nothing and opens nothing.</summary>
    public const short Nothing = 3;
}

/// <summary>
/// Sắc Xuân Chợ Tết (gid 622, the client's bundle ktek_slot_9906, service "9906"): six reels of two, three, four, four,
/// three and two, read all ways from BOTH ends, twenty-five coins a spin over seven bet levels, a snake and a horse that
/// gather the red envelopes and the gold pouches into two multipliers, a win that takes its cells away and lets the grid fall
/// again, a free game of ten spins whose multipliers are kept to the end, and one GRAND that three jackpot symbols of that
/// free game pop. The rules alone: no clock, no I/O, no randomness of its own (CLAUDE.md §8). The wire:
/// docs/cong/go88/HOP-DONG-SAC-XUAN-CHO-TET.md; the rules and the choice of odds:
/// docs/cong/go88/THIET-KE-SLOT-SAC-XUAN-CHO-TET.md.
/// </summary>
public sealed class SacXuanChoTetGame : ICc30Slot
{
    public const short Gid = 622;

    /// <summary>
    /// The coins of the seven bet levels. One coin is a twenty-fifth of a spin (Config9906.js:113 TOTAL_BET_CREDIT 25), so a
    /// spin costs 1,000 · 5,000 · 10,000 · 50,000 · 100,000 · 500,000 · 1,000,000 — the last of them the client's MAX_BET
    /// (Config9906.js:112). The client's own STEPS list only five, and it never reads them when the server sends the ladder
    /// (MoneyDataStore.js:11-38 createDefaultBet, which takes <c>mb</c> over the config); the seven are what the client's trial
    /// pools name (Config9906.js:140-152 DEFAULT_TRIAL_JACKPOT 1_GRAND … 7_GRAND) and what the recorded session stakes
    /// (TutorialData9906.json <c>bId</c> "70", a spin of 1,000,000 at the seventh).
    /// </summary>
    public static readonly BetLadder Ladder = new(
        [40, 200, 400, 2_000, 4_000, 20_000, 40_000], [SpinCoins], firstExtraKey: 0);

    /// <summary>
    /// The one jackpot, GRAND (Config9906.js:120 JP_NAMES ["GRAND"]): a pool at every one of the seven bet levels, each seeded
    /// 20,000 coins of its own level and fed a share of every paid spin staked at it. The client reads all seven keys — the
    /// lobby's bet-tier rows name 1, 2, 3 and 5, and Platform.Api's jackpotConfig.json names 4, 6 and 7 — and the recorded
    /// session's <c>trialJpl</c> seeds exactly this at each of them (9906_1_GRAND 800,000 of a 40-coin level up to
    /// 9906_7_GRAND 800,010,000 of a 40,000-coin one, which is the seed plus one spin's share).
    /// </summary>
    public static readonly JackpotLadder Pools = new([(JackpotTier.Grand, SeedCoins, ContributionBp)]);

    /// <summary>What a pool goes back to after a pop, in coins of its own bet level: eight hundred spins.</summary>
    public const int SeedCoins = 20_000;

    /// <summary>
    /// What a paid spin feeds its level's pool, in parts of ten thousand of the bet: one per cent, as the other Ktek slots of
    /// this line feed theirs, and as the recorded session's 9906_7_GRAND proves (800,010,000 = 800,000,000 + 1 % of a
    /// 1,000,000 spin). It is paid out again at a pop, so it is one point of the version's return
    /// (<c>SacXuanChoTetRtpTests</c>).
    /// </summary>
    public const int ContributionBp = 100;

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9906";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>Sắc Xuân Chợ Tết carries nothing from one session to the next: the free multipliers die with the free game.</summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>What an operator may order of a paid spin (<see cref="SacXuanChoTetOrders"/>). Every one of them fits every bet of the ladder.</summary>
    public IReadOnlyList<Cc30SlotOrder> Orders { get; } =
    [
        new(SacXuanChoTetOrders.Jackpot, JackpotTier.Grand),
        new(SacXuanChoTetOrders.FreeGame, null),
        new(SacXuanChoTetOrders.Nothing, null),
    ];

    /// <summary>Every order fits every bet: the game has one jackpot, and every level plays for the pool of its own level.</summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        return Ladder.At(bet.BetLevel, bet.ExtraLevel) == bet && order.Kind switch
        {
            SacXuanChoTetOrders.Jackpot => order.Tier == JackpotTier.Grand,
            SacXuanChoTetOrders.FreeGame or SacXuanChoTetOrders.Nothing => order.Tier is null,
            _ => false,
        };
    }

    /// <summary>
    /// The grid a step showed: the rectangle of six reels of four the rules keep, with
    /// <see cref="Cc30SlotGrid.NoCell"/> at the foot of reels 1, 2, 5 and 6, and the cells its wins paid on — which are the
    /// very cells the next respin drops away. Every step of this version shows a grid.
    /// </summary>
    /// <remarks>
    /// No marks: a mark is a sub-symbol laid OVER a cell's own. The envelope and the pouch that feed the two multipliers are
    /// symbols in their own right, so the cell draws them already (admin page: cc30Slots.ts names 622 no mark art).
    /// </remarks>
    public Cc30SlotGrid? ReadGrid(string shown)
    {
        var step = ReadShown(shown);
        return new Cc30SlotGrid(Reels, Rows, step.Board.Cells, step.Board.Destroyed, [], step.Free);
    }

    Cc30SlotStep ICc30Slot.Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random) => Spin(bet, levers, random);

    /// <summary>The paid spin that opens a session (<see cref="ICc30Slot.Spin"/>): this version reads no carry, and leaves none.</summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Sắc Xuân Chợ Tết.", nameof(bet));
        }

        short[] cells;
        var source = OutcomeSource.Drawn;
        var forced = false;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            source = OutcomeSource.Forced;
            switch (order.Kind)
            {
                case SacXuanChoTetOrders.Jackpot:
                    cells = SacXuanChoTetReels.DrawPaid(random, scatters: SacXuanChoTetPlay.ScattersForFreeGame);
                    forced = true;
                    break;
                case SacXuanChoTetOrders.FreeGame:
                    cells = SacXuanChoTetReels.DrawPaid(random, scatters: SacXuanChoTetPlay.ScattersForFreeGame);
                    break;
                default:
                    cells = DrawBlank(random);
                    break;
            }
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            cells = DrawBlank(random);
            source = OutcomeSource.AutoLose;
        }
        else
        {
            cells = SacXuanChoTetReels.DrawPaid(random);
        }

        return Opened(bet, Board(cells, carried: null), source, forced);
    }

    /// <summary>The session a paid spin opens: what the store books and keeps for it. Public for the tests of recorded sessions.</summary>
    public static Cc30SlotStep Opened(CoinBet bet, SacXuanChoTetBoard board, OutcomeSource source, bool forced = false)
    {
        ArgumentNullException.ThrowIfNull(board);
        var free = SacXuanChoTetPlay.FreeSpinsOf(board.Scatters);
        var session = new SacXuanChoTetSession(
            bet.BetLevel,
            bet.ExtraLevel,
            Phase: board.Cascades ? SacXuanChoTetPhase.Respin : free > 0 ? SacXuanChoTetPhase.FreeSpin : SacXuanChoTetPhase.Finished,
            Paid: board.Cells,
            Cells: board.Cells,
            Fell: board.Destroyed,
            Free: false,
            FreeLeft: free,
            FreeTotal: free,
            FreeLeftMultiply: SacXuanChoTetPlay.FreeMultiply,
            FreeRightMultiply: SacXuanChoTetPlay.FreeMultiply,
            FreeWonCoins: 0,
            FreeRespinWonCoins: 0,
            NormalRespinWonCoins: 0,
            ChainWonCoins: board.WonCoins,
            WonCoins: board.WonCoins,
            Respins: board.Cascades ? 1 : 0,
            Popped: false,
            Forced: forced);
        return Step(bet, new SacXuanChoTetShown(PlayCommand.NormalSpin, board, free, false, false, session), null, source);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        return session.Phase switch
        {
            SacXuanChoTetPhase.Respin when command == PlayCommand.Respin => Respun(session, random),
            SacXuanChoTetPhase.FreeSpin when command == PlayCommand.FreeSpin => FreeSpun(session, random),
            _ => null,
        };
    }

    /// <summary>One free spin of an open session: a new board, which may show the jackpot symbol and may add a spin of its own.</summary>
    public static Cc30SlotStep FreeSpun(SacXuanChoTetSession session, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(random);

        // An ordered jackpot lays its three jackpot symbols on the first free spin that can pop, and nothing after the pop.
        var jackpots = session.Forced && !session.Popped ? SacXuanChoTetPlay.JackpotSymbols : 0;
        var cells = SacXuanChoTetReels.DrawFree(random, jackpots);
        return Stepped(session, PlayCommand.FreeSpin, Board(cells, session), free: true, spent: 1);
    }

    /// <summary>
    /// One respin of an open session: the grid falls where the last win took its cells, and what stood above drops in. It
    /// belongs to whichever game the step before it did, so a respin of the free game keeps counting that game's multipliers.
    /// </summary>
    public static Cc30SlotStep Respun(SacXuanChoTetSession session, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(random);
        var cells = SacXuanChoTetReels.Cascade(session.Cells, session.Fell, random);
        return Stepped(session, PlayCommand.Respin, Board(cells, session.Free ? session : null, session.Fell), session.Free, spent: 0);
    }

    /// <summary>
    /// One free spin read off a board already drawn — the recorded session replayed step by step
    /// (docs/cong/go88/THIET-KE-SLOT-SAC-XUAN-CHO-TET.md §3).
    /// </summary>
    public static Cc30SlotStep FreeSpun(SacXuanChoTetSession session, SacXuanChoTetBoard board)
    {
        ArgumentNullException.ThrowIfNull(session);
        return Stepped(session, PlayCommand.FreeSpin, board, free: true, spent: 1);
    }

    /// <summary>One respin read off a board already drawn, as <see cref="FreeSpun(SacXuanChoTetSession, SacXuanChoTetBoard)"/>.</summary>
    public static Cc30SlotStep Respun(SacXuanChoTetSession session, SacXuanChoTetBoard board)
    {
        ArgumentNullException.ThrowIfNull(session);
        return Stepped(session, PlayCommand.Respin, board, session.Free, spent: 0);
    }

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static SacXuanChoTetSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<SacXuanChoTetSession>(state, Json)
            ?? throw new InvalidOperationException("A session of Sắc Xuân Chợ Tết that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static SacXuanChoTetShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<SacXuanChoTetShown>(shown, Json)
            ?? throw new InvalidOperationException("A step of Sắc Xuân Chợ Tết that shows nothing.");
    }

    /// <summary>
    /// The board these cells make: the two multipliers first, raised by the envelopes and the pouches the cells show, and then
    /// the ways read at them.
    /// </summary>
    /// <param name="carried">The session whose free multipliers this board climbs from; null for a board of the paid game.</param>
    /// <param name="fell">
    /// The cells the board before this one lost, when this one is a fall's; null for a fresh spin. Only what ARRIVED feeds a
    /// mascot (<see cref="SacXuanChoTetSymbols.Arrived"/>).
    /// </param>
    public static SacXuanChoTetBoard Board(
        IReadOnlyList<short> cells, SacXuanChoTetSession? carried, IReadOnlyCollection<int>? fell = null)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var free = carried is not null;
        var left = SacXuanChoTetPlay.Raise(
            carried?.FreeLeftMultiply ?? SacXuanChoTetPlay.NormalMultiply, Arrived(cells, Envelope, fell), free);
        var right = SacXuanChoTetPlay.Raise(
            carried?.FreeRightMultiply ?? SacXuanChoTetPlay.NormalMultiply, Arrived(cells, Pouch, fell), free);
        return SacXuanChoTetBoard.Read(cells, left, right);
    }

    // What a later step does to the session, and the step the store books for it.
    private static Cc30SlotStep Stepped(
        SacXuanChoTetSession session, PlayCommand command, SacXuanChoTetBoard board, bool free, int spent)
    {
        var bet = Ladder.At(session.BetLevel, session.ExtraLevel)
            ?? throw new InvalidOperationException("A session of no bet of Sắc Xuân Chợ Tết.");

        var respin = command == PlayCommand.Respin;

        // 🔴 A respin awards nothing. A Scatter is not a paying symbol, so no win ever takes it away, and it stands on every
        // board of the fall it began on: counting it again each time would pay one Scatter as many spins as the chain is long.
        var awarded = respin ? 0
            : free ? board.Scatters * SacXuanChoTetPlay.FreeSpinsPerScatter
            : SacXuanChoTetPlay.FreeSpinsOf(board.Scatters);
        var popped = board.Pops && !session.Popped;
        var left = Math.Max(0, session.FreeLeft - spent) + awarded;
        var after = session with
        {
            Phase = board.Cascades ? SacXuanChoTetPhase.Respin
                : left > 0 ? SacXuanChoTetPhase.FreeSpin
                : SacXuanChoTetPhase.Finished,
            Cells = board.Cells,
            Fell = board.Destroyed,
            Free = free,
            FreeLeft = left,
            FreeTotal = session.FreeTotal + awarded,
            FreeLeftMultiply = free ? board.LeftMultiply : session.FreeLeftMultiply,
            FreeRightMultiply = free ? board.RightMultiply : session.FreeRightMultiply,
            FreeWonCoins = free && !respin ? session.FreeWonCoins + board.WonCoins : session.FreeWonCoins,
            FreeRespinWonCoins = free && respin ? session.FreeRespinWonCoins + board.WonCoins : session.FreeRespinWonCoins,
            NormalRespinWonCoins = !free && respin ? session.NormalRespinWonCoins + board.WonCoins : session.NormalRespinWonCoins,
            ChainWonCoins = (respin ? session.ChainWonCoins : 0) + board.WonCoins,
            WonCoins = session.WonCoins + board.WonCoins,
            Respins = session.Respins + (board.Cascades ? 1 : 0),
            Popped = session.Popped || popped,
        };

        return Step(
            bet,
            new SacXuanChoTetShown(command, board, awarded, popped, free, after),
            popped ? new JackpotPop(JackpotTier.Grand, 0) : null,
            session.Forced ? OutcomeSource.Forced : OutcomeSource.Drawn);
    }

    private static Cc30SlotStep Step(CoinBet bet, SacXuanChoTetShown shown, JackpotPop? pop, OutcomeSource source) =>
        new(
            bet.Pay(shown.Board.WonCoins),
            pop,
            shown.After.Phase switch
            {
                SacXuanChoTetPhase.Respin => PlayCommand.Respin,
                SacXuanChoTetPhase.FreeSpin => PlayCommand.FreeSpin,
                _ => null,
            },
            JsonSerializer.Serialize(shown.After, Json),
            JsonSerializer.Serialize(shown, Json),
            source);

    // A paid spin that pays nothing and opens nothing: what an order of Nothing, and an auto-lose, draw until.
    private static short[] DrawBlank(IRandomSource random)
    {
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var cells = SacXuanChoTetReels.DrawPaid(random, blank: true);
            if (Board(cells, carried: null).IsBlank)
            {
                return cells;
            }
        }

        throw new InvalidOperationException($"No spin of Sắc Xuân Chợ Tết that pays nothing in {SpinChooser.LosingDraws} draws.");
    }
}
