using System.Text.Json;
using Games.Slots.Cc30;
using static Games.Slots.AnKheTraVang.AnKheTraVangSymbols;

namespace Games.Slots.AnKheTraVang;

/// <summary>Where an Ăn Khế Trả Vàng session stands: what it waits for.</summary>
public enum AnKheTraVangPhase : short
{
    Finished = 0,

    /// <summary>Three Scatters: waiting for the player to press one of the three birds (<c>fo</c>).</summary>
    FreeOption = 1,

    /// <summary>A bird was pressed: waiting for a free spin (<c>fg</c>).</summary>
    FreeGame = 2,

    /// <summary>Three Bonuses: waiting for a coin to be opened (<c>mg</c>).</summary>
    MiniGame = 3,
}

/// <summary>
/// An Ăn Khế Trả Vàng play session between its steps: the paid spin it opened with, and the free game or the mini game in play.
/// </summary>
/// <param name="Matrix">The paid spin's cells, by reel: what a resumed session shows as its grid.</param>
/// <param name="Wins">The paid spin's ways.</param>
/// <param name="Option">The bird the player pressed; 0 before they have.</param>
/// <param name="Multiplier">What one wild counts for on every free spin of this free game; 0 before a bird was pressed.</param>
/// <param name="FreeLeft">Free spins still to come (<c>freeSpinRemain</c>).</param>
/// <param name="FreeTotal">Free spins this free game has given in all, retriggers counted (<c>freeSpinCount</c>).</param>
/// <param name="FreeWonCoins">What the free spins have paid so far, in coins.</param>
/// <param name="LastFree">The free spin played last; null while the free game has had none.</param>
/// <param name="Picks">The mini game's coins, in the order they were opened (<c>miniGameMatrix</c>).</param>
/// <param name="Forced">An operator's jackpot, which the mini game's coins come out for; null for the plain board.</param>
public sealed record AnKheTraVangSession(
    int BetLevel,
    int ExtraLevel,
    AnKheTraVangPhase Phase,
    IReadOnlyList<short> Matrix,
    IReadOnlyList<WayWin> Wins,
    int Option,
    int Multiplier,
    int FreeLeft,
    int FreeTotal,
    long FreeWonCoins,
    AnKheTraVangFreeSpin? LastFree,
    IReadOnlyList<short> Picks,
    JackpotTier? Forced);

/// <summary>What the player chose among the free options, and what it gave (<c>freeSpinOptionResult</c>).</summary>
public sealed record AnKheTraVangChoice(int Option, int Spins, int Multiplier);

/// <summary>
/// What one step of an Ăn Khế Trả Vàng session shows: what it did, and the session after it. The frame is built from this alone.
/// </summary>
/// <param name="Spin">The paid spin, on <see cref="PlayCommand.NormalSpin"/>.</param>
/// <param name="Choice">The bird pressed, on <see cref="PlayCommand.FreeSpinOption"/>.</param>
/// <param name="Free">The free spin, on <see cref="PlayCommand.FreeSpin"/>.</param>
/// <param name="Pick">The coin opened, on <see cref="PlayCommand.MiniGame"/>: the jackpot it showed (<c>symbolMini</c>).</param>
public sealed record AnKheTraVangShown(
    PlayCommand Command,
    AnKheTraVangSpin? Spin,
    AnKheTraVangChoice? Choice,
    AnKheTraVangFreeSpin? Free,
    JackpotTier? Pick,
    AnKheTraVangSession After);

/// <summary>The kinds of an operator's order for an Ăn Khế Trả Vàng paid spin (docs/TINH-NANG-CHO-PHEP.md).</summary>
public static class AnKheTraVangOrders
{
    /// <summary>The mini game, whose coins come out for the jackpot the order names: that jackpot pops.</summary>
    public const short Jackpot = 1;

    /// <summary>Three Scatters: the free game opens, and the player chooses a bird.</summary>
    public const short FreeGame = 2;

    /// <summary>Three Bonuses: the mini game opens, with a board nobody rigged.</summary>
    public const short MiniGame = 3;

    /// <summary>A spin that pays nothing and opens nothing.</summary>
    public const short Nothing = 4;
}

/// <summary>
/// Ăn Khế Trả Vàng (gid 624, the client's bundle ktek_slot_9998, service "9998"): five reels of three, 243 ways, a paid spin of
/// 25 coins, a free game of three birds whose wild multiplies, and a mini game of twelve coins that pays one of four jackpots.
/// The rules alone: no clock, no I/O, no randomness of its own (CLAUDE.md §8). The wire:
/// docs/cong/go88/HOP-DONG-AN-KHE-TRA-VANG.md; the rules and the choice of odds: docs/cong/go88/THIET-KE-SLOT-AN-KHE-TRA-VANG.md.
/// </summary>
public sealed class AnKheTraVangGame : ICc30Slot
{
    public const short Gid = 624;

    /// <summary>
    /// The five bets. A spin costs 25 coins (9998_Info_4.png, "cược là 25 xu"; SlotGameWriter9998b.js:40 shows the player
    /// <c>25 × betDenom</c>), so the coins below price spins of 250 · 1,000 · 5,000 · 25,000 · 100,000 — the five the client offers
    /// (Config9998b.js:81-87 STEPS). The levels are keyed 1 to 5: the client takes its ladder from the server's <c>mb</c> and keys
    /// each step by the first character of the entry (Director.js:327-331), so these keys are ours to give, and the "10-30-50-70-90"
    /// of Config9998b.js:132 is only what it falls back to when no server answers.
    /// </summary>
    public static readonly BetLadder Ladder = new([10, 40, 200, 1_000, 4_000], [25], firstExtraKey: 0);

    /// <summary>
    /// The four jackpots of "Chim Thần Nhả Ngọc", each a pool at every bet level, refilled to so many coins of that level: the
    /// seeds are the client's own trial numbers divided by the coin (Config9998b.js:134-193 DEFAULT_TRIAL_JACKPOT, where level 400's
    /// Grand is 400,000,000 = 100,000 × 4,000), and the shares are chosen so the pools grow visibly while two per cent of the bet
    /// comes back through them (docs/cong/go88/THIET-KE-SLOT-AN-KHE-TRA-VANG.md §6).
    /// </summary>
    public static readonly JackpotLadder Pools = new(
    [
        (JackpotTier.Mini, 200, 2),
        (JackpotTier.Minor, 600, 8),
        (JackpotTier.Major, 5_000, 30),
        (JackpotTier.Grand, 100_000, 160),
    ]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9998";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>Ăn Khế Trả Vàng carries nothing from one session to the next.</summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>
    /// What an operator may order of a paid spin (<see cref="AnKheTraVangOrders"/>): the mini game rigged for one of the four
    /// jackpots, the free game, the mini game as it comes, or a spin that pays nothing. Every one of them fits every bet.
    /// </summary>
    public IReadOnlyList<Cc30SlotOrder> Orders { get; } =
    [
        new(AnKheTraVangOrders.Jackpot, JackpotTier.Grand),
        new(AnKheTraVangOrders.Jackpot, JackpotTier.Major),
        new(AnKheTraVangOrders.Jackpot, JackpotTier.Minor),
        new(AnKheTraVangOrders.Jackpot, JackpotTier.Mini),
        new(AnKheTraVangOrders.FreeGame, null),
        new(AnKheTraVangOrders.MiniGame, null),
        new(AnKheTraVangOrders.Nothing, null),
    ];

    /// <summary>Every order fits every bet: the game keeps a pool of every jackpot at every bet level.</summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        return Ladder.At(bet.BetLevel, bet.ExtraLevel) == bet && order.Kind switch
        {
            AnKheTraVangOrders.Jackpot => order.Tier is { } tier && Pools.Tiers.Contains(tier),
            AnKheTraVangOrders.FreeGame or AnKheTraVangOrders.MiniGame or AnKheTraVangOrders.Nothing => order.Tier is null,
            _ => false,
        };
    }

    /// <summary>
    /// The grid of a paid spin or of a free spin: the fifteen cells and the cells the ways paid on. A bird pressed and a coin
    /// opened show no grid.
    /// </summary>
    public Cc30SlotGrid? ReadGrid(string shown)
    {
        var step = ReadShown(shown);
        if (step.Spin is { } spin)
        {
            return Grid(spin.Matrix, spin.Wins, [new WildCount(Phoenix, 1)], free: false);
        }

        return step.Free is { } free
            ? Grid(free.Matrix, free.Wins, [new WildCount(Phoenix, free.Multiplier)], free: true)
            : null;
    }

    private static Cc30SlotGrid Grid(IReadOnlyList<short> matrix, IReadOnlyList<WayWin> wins, WildCount[] wilds, bool free)
    {
        var cells = matrix.ToArray();
        var lit = new SortedSet<int>();
        foreach (var win in wins)
        {
            foreach (var at in Table.Lit(cells, Rows, win, wilds))
            {
                lit.Add(at);
            }
        }

        return new Cc30SlotGrid(Reels, Rows, cells, [.. lit], [], free);
    }

    Cc30SlotStep ICc30Slot.Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random) => Spin(bet, levers, random);

    /// <summary>The paid spin that opens a session (<see cref="ICc30Slot.Spin"/>): the game reads no carry, and leaves none.</summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Ăn Khế Trả Vàng.", nameof(bet));
        }

        AnKheTraVangSpin spin;
        OutcomeSource source;
        JackpotTier? forced = null;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            switch (order.Kind)
            {
                case AnKheTraVangOrders.Jackpot:
                    spin = AnKheTraVangSpin.DrawMiniGame(random);
                    forced = order.Tier;
                    break;
                case AnKheTraVangOrders.FreeGame:
                    spin = AnKheTraVangSpin.DrawFreeGame(random);
                    break;
                case AnKheTraVangOrders.MiniGame:
                    spin = AnKheTraVangSpin.DrawMiniGame(random);
                    break;
                default:
                    spin = AnKheTraVangSpin.DrawBlank(random);
                    break;
            }

            source = OutcomeSource.Forced;
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            spin = AnKheTraVangSpin.DrawBlank(random);
            source = OutcomeSource.AutoLose;
        }
        else
        {
            spin = AnKheTraVangSpin.Draw(random);
            source = OutcomeSource.Drawn;
        }

        return Opened(bet, spin, source, forced);
    }

    /// <summary>The session a paid spin opens: what the store books and keeps for it. Public for the tests of recorded sessions.</summary>
    public static Cc30SlotStep Opened(CoinBet bet, AnKheTraVangSpin spin, OutcomeSource source, JackpotTier? forced = null)
    {
        ArgumentNullException.ThrowIfNull(spin);
        var phase = spin.OpensFreeGame ? AnKheTraVangPhase.FreeOption
            : spin.OpensMiniGame ? AnKheTraVangPhase.MiniGame
            : AnKheTraVangPhase.Finished;
        var session = new AnKheTraVangSession(
            bet.BetLevel,
            bet.ExtraLevel,
            phase,
            spin.Matrix,
            spin.Wins,
            Option: 0,
            Multiplier: 0,
            FreeLeft: 0,
            FreeTotal: 0,
            FreeWonCoins: 0,
            LastFree: null,
            Picks: [],
            Forced: phase == AnKheTraVangPhase.MiniGame ? forced : null);
        return Step(bet.Pay(spin.WonCoins), null, new AnKheTraVangShown(PlayCommand.NormalSpin, spin, null, null, null, session), source);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        return (session.Phase, command) switch
        {
            (AnKheTraVangPhase.FreeOption, PlayCommand.FreeSpinOption) => Chosen(session, argument, random),
            (AnKheTraVangPhase.FreeGame, PlayCommand.FreeSpin) =>
                FreeSpun(session, AnKheTraVangFreeSpin.Draw(random, session.Multiplier, session.FreeLeft - 1)),
            (AnKheTraVangPhase.MiniGame, PlayCommand.MiniGame) => Picked(session, argument, random),
            _ => null,
        };
    }

    /// <summary>The step of a bird pressed: it pays nothing, and the free game begins. Null for an option the game does not offer.</summary>
    public static Cc30SlotStep? Chosen(AnKheTraVangSession session, int option, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (AnKheTraVangFreeOptions.Draw(option, random) is not var (spins, multiplier))
        {
            return null;
        }

        var after = session with
        {
            Phase = AnKheTraVangPhase.FreeGame,
            Option = option,
            Multiplier = multiplier,
            FreeLeft = spins,
            FreeTotal = spins,
        };
        return Step(0, null, new AnKheTraVangShown(PlayCommand.FreeSpinOption, null, new AnKheTraVangChoice(option, spins, multiplier), null, null, after), OutcomeSource.Drawn);
    }

    /// <summary>The free spin's step on an open session: what the store books and keeps for it. Public for the tests of recorded sessions.</summary>
    public static Cc30SlotStep FreeSpun(AnKheTraVangSession session, AnKheTraVangFreeSpin spin)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(spin);
        var bet = BetOf(session);
        var after = session with
        {
            Phase = spin.Left > 0 ? AnKheTraVangPhase.FreeGame : AnKheTraVangPhase.Finished,
            FreeLeft = spin.Left,
            FreeTotal = checked(session.FreeTotal + (spin.Scatters * AnKheTraVangFreeSpin.SpinsPerScatter)),
            FreeWonCoins = checked(session.FreeWonCoins + spin.WonCoins),
            LastFree = spin,
        };
        return Step(bet.Pay(spin.WonCoins), null, new AnKheTraVangShown(PlayCommand.FreeSpin, null, null, spin, null, after), OutcomeSource.Drawn);
    }

    /// <summary>
    /// The step of a coin opened: the jackpot it showed, and the pop when three of one are out. Null for a cell that is not one of
    /// the board's twelve.
    /// </summary>
    public static Cc30SlotStep? Picked(AnKheTraVangSession session, int cell, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(random);
        if (cell < 0 || cell >= AnKheTraVangMiniGame.Coins)
        {
            return null;
        }

        var pick = AnKheTraVangMiniGame.Next(session.Picks, random, session.Forced);
        var picks = new List<short>(session.Picks) { pick };
        var won = AnKheTraVangMiniGame.Won(picks);
        var after = session with
        {
            Phase = won is null ? AnKheTraVangPhase.MiniGame : AnKheTraVangPhase.Finished,
            Picks = picks,
        };
        var pop = won is { } tier ? new JackpotPop(tier, 0) : null;
        return Step(0, pop, new AnKheTraVangShown(PlayCommand.MiniGame, null, null, null, (JackpotTier)pick, after), OutcomeSource.Drawn);
    }

    /// <summary>The bet a session was staked at.</summary>
    public static CoinBet BetOf(AnKheTraVangSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return Ladder.At(session.BetLevel, session.ExtraLevel) ?? throw new InvalidOperationException("A session of no bet of Ăn Khế Trả Vàng.");
    }

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static AnKheTraVangSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<AnKheTraVangSession>(state, Json) ?? throw new InvalidOperationException("An Ăn Khế Trả Vàng session that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static AnKheTraVangShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<AnKheTraVangShown>(shown, Json) ?? throw new InvalidOperationException("An Ăn Khế Trả Vàng step that shows nothing.");
    }

    private static Cc30SlotStep Step(long won, JackpotPop? pop, AnKheTraVangShown shown, OutcomeSource source) =>
        new(
            won,
            pop,
            shown.After.Phase switch
            {
                AnKheTraVangPhase.FreeOption => PlayCommand.FreeSpinOption,
                AnKheTraVangPhase.FreeGame => PlayCommand.FreeSpin,
                AnKheTraVangPhase.MiniGame => PlayCommand.MiniGame,
                _ => null,
            },
            JsonSerializer.Serialize(shown.After, Json),
            JsonSerializer.Serialize(shown, Json),
            source);
}
