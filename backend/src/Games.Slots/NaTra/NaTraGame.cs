using System.Text.Json;
using Games.Slots.Cc30;

namespace Games.Slots.NaTra;

/// <summary>Where a Na Tra session stands: what it waits for.</summary>
public enum NaTraPhase : short
{
    Finished = 0,

    /// <summary>Six Scatters or more: waiting for the player's option (<c>fo</c>).</summary>
    Choosing = 1,

    /// <summary>Đại Chiến: waiting for a free spin (<c>fg</c>).</summary>
    FreeGame = 2,

    /// <summary>Luyện Công: waiting for a top-up spin (<c>fg</c>).</summary>
    TopUp = 3,

    /// <summary>Thiên Kiếp: waiting for a pick (<c>mg</c>).</summary>
    Picking = 4,
}

/// <summary>A Na Tra play session between its steps: the paid spin's bet and cells, and the feature in play.</summary>
/// <param name="Matrix">The paid spin's cells: what the option frame and a resumed session show (<c>nMx</c>).</param>
/// <param name="Scatters">The paid spin's Scatters (<c>s0</c>): the option's coins, the top-up's purple fires.</param>
public sealed record NaTraSession(
    int BetLevel,
    int ExtraLevel,
    NaTraPhase Phase,
    IReadOnlyList<short> Matrix,
    IReadOnlyList<CellValue> Scatters,
    PickState? Pick,
    FreeGameState? Free,
    TopUpState? TopUp);

/// <summary>What one step of a Na Tra session shows: what it did, and the session after it. The frame is built from this alone.</summary>
/// <param name="Spin">The paid spin, on <see cref="PlayCommand.NormalSpin"/>.</param>
/// <param name="Option">The chosen option (1 Đại Chiến, 2 Luyện Công), on <see cref="PlayCommand.FreeSpinOption"/>; 0 otherwise.</param>
/// <param name="Free">The free spin, on <see cref="PlayCommand.FreeSpin"/> in Đại Chiến.</param>
/// <param name="TopUp">The top-up spin, on <see cref="PlayCommand.FreeSpin"/> in Luyện Công.</param>
/// <param name="Pick">The pick, on <see cref="PlayCommand.MiniGame"/>.</param>
public sealed record NaTraShown(PlayCommand Command, NaTraSpin? Spin, int Option, FreeSpin? Free, TopUpSpin? TopUp, PickReveal? Pick, NaTraSession After);

/// <summary>The kinds of an operator's order for a Na Tra paid spin (docs/THIET-KE-SLOT-CC30.md Q6).</summary>
public static class NaTraOrders
{
    /// <summary>Open the jackpot pick, won with the order's tier.</summary>
    public const short JackpotPick = 1;

    /// <summary>Six Scatters or more: the free option.</summary>
    public const short FreeOption = 2;

    /// <summary>Fifteen Scatters: the top jackpot pops at once.</summary>
    public const short FifteenScatters = 3;

    /// <summary>A spin that pays nothing and opens nothing.</summary>
    public const short Nothing = 4;
}

/// <summary>
/// Na Tra (gid 421, the client's NATRA; bundle cc30-natra-9929, service "9929"): five reels of three, 243 ways, upgraded
/// symbols by extra level, the free option of Đại Chiến or Luyện Công, the jackpot pick of Thiên Kiếp, four jackpots of each
/// bet level. Rules alone, kept as the base of a portal version (docs/KE-HOACH-DON-SUNWIN.md §10): no host serves this gid. The
/// wire it was served on: docs/HOP-DONG-SLOT-CC30.md; rules as approved: docs/THIET-KE-SLOT-CC30.md §2–§3.
/// </summary>
public sealed class NaTraGame : ICc30Slot
{
    public const short Gid = 421;

    /// <summary>The coins of the bet levels ×1 … ×1000 and the coins of the extra levels (Config9929.ts:27-43; Q4).</summary>
    public static readonly BetLadder Ladder = new([25, 125, 250, 1_250, 2_500, 12_500, 25_000], [8, 18, 38, 68, 88]);

    /// <summary>
    /// Xích Hỏa, Tử Hỏa, Thanh Hỏa, Lam Hỏa: seeds of 200, 2,000, 20,000, 200,000 coins (IMG 4; DEFAULT_TRIAL_JACKPOT,
    /// Config9929.ts:46-75: 5,000 … 5,000,000 at ×1), fed 0.5%, 0.2%, 0.1%, 0.2% of every paid spin's bet — what the server of
    /// the recorded sessions fed them (TDATA trialJpl at bet "55": +1,100, +440, +220, +440 a spin of 220,000).
    /// </summary>
    public static readonly JackpotLadder Pools = new(
    [
        (JackpotTier.Mini, 200, 50),
        (JackpotTier.Minor, 2_000, 20),
        (JackpotTier.Major, 20_000, 10),
        (JackpotTier.Grand, 200_000, 20),
    ]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9929";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>
    /// What an operator may order of a paid spin (<see cref="NaTraOrders"/>): the jackpot pick won with a tier - one order a tier,
    /// since an extra level only unlocks the tiers up to its own - the free option, fifteen Scatters, or a spin that pays nothing.
    /// </summary>
    public IReadOnlyList<Cc30SlotOrder> Orders { get; } =
    [
        new(NaTraOrders.JackpotPick, JackpotTier.Mini),
        new(NaTraOrders.JackpotPick, JackpotTier.Minor),
        new(NaTraOrders.JackpotPick, JackpotTier.Major),
        new(NaTraOrders.JackpotPick, JackpotTier.Grand),
        new(NaTraOrders.FreeOption, null),
        new(NaTraOrders.FifteenScatters, null),
        new(NaTraOrders.Nothing, null),
    ];

    // Na Tra carries nothing from one session to the next: what a player carries is never read.
    Cc30SlotStep ICc30Slot.Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random) => Spin(bet, levers, random);

    /// <summary>
    /// The grid of a paid spin or of a free spin: the fifteen cells, the cells the ways paid on, and the Scatters that carry coins.
    /// A pick of the jackpot board and a top-up spin show no reel grid.
    /// </summary>
    public Cc30SlotGrid? ReadGrid(string shown)
    {
        var step = ReadShown(shown);
        if (step.Spin is { } spin)
        {
            return Grid(spin.Matrix, spin.Wins, [.. spin.Scatters.Select(scatter => scatter.Index)], NaTraSymbols.Wild, free: false);
        }

        return step.Free is { } free ? Grid(free.Matrix, free.Wins, [], NaTraSymbols.Spirit, free: true) : null;
    }

    private static Cc30SlotGrid Grid(IReadOnlyList<short> matrix, IReadOnlyList<WayWin> wins, IReadOnlyList<int> marks, short wild, bool free)
    {
        const int rows = 3;
        const int reels = 5;
        var cells = matrix.ToArray();
        var lit = new SortedSet<int>();
        foreach (var win in wins)
        {
            foreach (var at in NaTraSymbols.Pays.Lit(cells, rows, win, [new WildCount(wild, 1)]))
            {
                lit.Add(at);
            }
        }

        return new Cc30SlotGrid(reels, rows, cells, [.. lit], [.. marks.Order()], free);
    }

    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        var level = NaTraLevel.Of(bet.ExtraLevel);
        return level is not null && order.Kind switch
        {
            NaTraOrders.JackpotPick => order.Tier is { } tier && level.Unlocks(tier),
            NaTraOrders.FreeOption or NaTraOrders.FifteenScatters or NaTraOrders.Nothing => order.Tier is null,
            _ => false,
        };
    }

    /// <summary>The paid spin that opens a session (<see cref="ICc30Slot.Spin"/>): Na Tra reads no carry, and leaves none.</summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        var level = NaTraLevel.Of(bet.ExtraLevel) ?? throw new ArgumentException("Not a bet of Na Tra.", nameof(bet));
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Na Tra.", nameof(bet));
        }

        NaTraSpin spin;
        OutcomeSource source;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            spin = order.Kind switch
            {
                NaTraOrders.JackpotPick => NaTraSpin.DrawPick(level, order.Tier!.Value, random)!,
                NaTraOrders.FreeOption => NaTraSpin.DrawOption(level, random),
                NaTraOrders.FifteenScatters => NaTraSpin.DrawFifteen(level, random),
                _ => NaTraSpin.DrawBlank(level, random),
            };
            source = OutcomeSource.Forced;
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            spin = NaTraSpin.DrawBlank(level, random);
            source = OutcomeSource.AutoLose;
        }
        else
        {
            spin = NaTraSpin.Draw(level, random);
            source = OutcomeSource.Drawn;
        }

        return Opened(bet, level, spin, source);
    }

    /// <summary>The session a paid spin opens: what the store books and keeps for it. Public for the tests of recorded sessions.</summary>
    public static Cc30SlotStep Opened(CoinBet bet, NaTraLevel level, NaTraSpin spin, OutcomeSource source)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(spin);
        var phase = spin.Pick is not null ? NaTraPhase.Picking : spin.OpensOption ? NaTraPhase.Choosing : NaTraPhase.Finished;
        var session = new NaTraSession(
            bet.BetLevel,
            bet.ExtraLevel,
            phase,
            spin.Matrix,
            spin.Scatters,
            spin.Pick is { } board ? JackpotPick.Open(board) : null,
            null,
            null);
        var pop = spin.PopsAtOnce ? new JackpotPop(level.TopTier, 0) : null;
        return Step(bet.Pay(spin.WonCoins), pop, new NaTraShown(PlayCommand.NormalSpin, spin, 0, null, null, null, session), source);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        var level = NaTraLevel.Of(session.ExtraLevel) ?? throw new InvalidOperationException("A session of no level of Na Tra.");
        var bet = Ladder.At(session.BetLevel, session.ExtraLevel) ?? throw new InvalidOperationException("A session of no bet of Na Tra.");
        switch (session.Phase)
        {
            case NaTraPhase.Choosing when command == PlayCommand.FreeSpinOption && argument is 1 or 2:
            {
                var after = argument == 1
                    ? session with { Phase = NaTraPhase.FreeGame, Free = FreeGame.Open(session.Scatters.Sum(scatter => scatter.Value)) }
                    : session with { Phase = NaTraPhase.TopUp, TopUp = NaTra.TopUp.Open(session.Scatters) };
                return Step(0, null, new NaTraShown(command, null, argument, null, null, null, after), OutcomeSource.Drawn);
            }

            case NaTraPhase.FreeGame when command == PlayCommand.FreeSpin:
            {
                var spin = FreeGame.Spin(level, session.Free!, random);
                var after = session with { Phase = spin.After.Left > 0 ? NaTraPhase.FreeGame : NaTraPhase.Finished, Free = spin.After };
                var pop = spin.Pops ? new JackpotPop(level.TopTier, 0) : null;
                return Step(bet.Pay(spin.WonCoins), pop, new NaTraShown(command, null, 0, spin, null, null, after), OutcomeSource.Drawn);
            }

            case NaTraPhase.TopUp when command == PlayCommand.FreeSpin:
            {
                var spin = NaTra.TopUp.Spin(level, session.TopUp!, random);
                var after = session with { Phase = spin.Finished ? NaTraPhase.Finished : NaTraPhase.TopUp, TopUp = spin.After };
                var pop = spin.Pops ? new JackpotPop(level.TopTier, 0) : null;
                return Step(bet.Pay(spin.WonCoins), pop, new NaTraShown(command, null, 0, null, spin, null, after), OutcomeSource.Drawn);
            }

            case NaTraPhase.Picking when command == PlayCommand.MiniGame:
            {
                if (JackpotPick.Pick(session.Pick!, argument) is not { } reveal)
                {
                    return null;
                }

                var after = session with { Phase = reveal.Won ? NaTraPhase.Finished : NaTraPhase.Picking, Pick = reveal.After };
                var pop = reveal.Won ? new JackpotPop(reveal.After.Board.Winner, Boost(bet, reveal.After.Board.Winner, reveal.After.BonusPercent)) : null;
                return Step(0, pop, new NaTraShown(command, null, 0, null, null, reveal, after), OutcomeSource.Drawn);
            }

            default:
                return null;
        }
    }

    /// <summary>What the house adds to a pick's jackpot: the bonuses revealed, each its percent of the jackpot's seed (IMG 4).</summary>
    public static long Boost(CoinBet bet, JackpotTier tier, int bonusPercent)
    {
        var amount = checked(Pools.Seed(tier, bet) * bonusPercent);
        if (amount % 100 != 0)
        {
            throw new InvalidOperationException($"A bonus of {bonusPercent}% of the {tier} seed is not a whole amount.");
        }

        return amount / 100;
    }

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static NaTraSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<NaTraSession>(state, Json) ?? throw new InvalidOperationException("A Na Tra session that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static NaTraShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<NaTraShown>(shown, Json) ?? throw new InvalidOperationException("A Na Tra step that shows nothing.");
    }

    private static Cc30SlotStep Step(long won, JackpotPop? pop, NaTraShown shown, OutcomeSource source)
    {
        var next = shown.After.Phase switch
        {
            NaTraPhase.Choosing => PlayCommand.FreeSpinOption,
            NaTraPhase.FreeGame or NaTraPhase.TopUp => PlayCommand.FreeSpin,
            NaTraPhase.Picking => PlayCommand.MiniGame,
            _ => (PlayCommand?)null,
        };
        return new Cc30SlotStep(
            won,
            pop,
            next,
            JsonSerializer.Serialize(shown.After, Json),
            JsonSerializer.Serialize(shown, Json),
            source);
    }
}
