using System.Text.Json;
using Games.Slots.Cc30;
using static Games.Slots.CungHyPhatTai.CungHyPhatTaiSymbols;

namespace Games.Slots.CungHyPhatTai;

/// <summary>Where a session of Cung Hỷ Phát Tài stands: what it waits for.</summary>
public enum CungHyPhatTaiPhase : short
{
    Finished = 0,

    /// <summary>Free spins are left: waiting for one (<c>fg</c>).</summary>
    FreeRound = 1,

    /// <summary>
    /// The free spins are done and the jackpot wheel is owed: waiting for a spin of it (<c>mg</c>). It comes LAST, after every
    /// free spin, which is what the recorded session shows — its jackpot cell was collected on the tenth free spin and the wheel
    /// turned once that spin had left <c>freeGameRemain</c> at zero — and what the client's own resume reads: with free spins
    /// left and a wheel owed it goes back into the free round (T531/MainGameWriter9968.js makeScriptResume), not into the wheel.
    /// </summary>
    Wheel = 2,
}

/// <summary>
/// A session of Cung Hỷ Phát Tài as its frames tell it. Everything here may be shown; what the player may not see is in
/// <see cref="CungHyPhatTaiState"/>, which never leaves the store.
/// </summary>
/// <param name="Matrix">The paid spin's cells, which stay the session's <c>normalGameMatrix</c> to its last frame.</param>
/// <param name="Wins">The paid spin's lines, the session's <c>normalGamePayLines</c>.</param>
/// <param name="Bar">The bonus bar the paid spin stood under, the client's <c>nbRoll</c>: it stays as it was for the whole free round.</param>
/// <param name="FreeMatrix">The last free spin's cells, the client's <c>freeGameMatrix</c>; empty before the first one.</param>
/// <param name="FreeWins">The last free spin's lines.</param>
/// <param name="FreeBar">The last free spin's bonus bar, the client's <c>bRoll</c> while the free round runs; empty before the first one.</param>
/// <param name="Multiplier">The last spin's bar multiplier, the client's <c>mul</c>.</param>
/// <param name="FreeLeft">Free spins still to play, the client's <c>freeGameRemain</c>.</param>
/// <param name="FreeTotal">Free spins the session has given in all, retriggers counted: the client's <c>freeGameTotal</c>.</param>
/// <param name="WheelsLeft">Spins of the jackpot wheel still owed, the client's <c>bonusGameRemain</c>.</param>
/// <param name="WheelsTotal">Spins of the wheel the session has owed in all, the client's <c>bonusGameTotal</c>.</param>
/// <param name="WonCoins">What the session has paid, in coins, the pools of its pops NOT counted: the store adds those to the wallet and to the frame's <c>winAmount</c>.</param>
/// <param name="Popped">The jackpots the wheel has popped, in the order it popped them; empty for a session that has popped none.</param>
public sealed record CungHyPhatTaiSession(
    int BetLevel,
    int ExtraLevel,
    CungHyPhatTaiPhase Phase,
    IReadOnlyList<short> Matrix,
    IReadOnlyList<PayLineWin> Wins,
    IReadOnlyList<int> Bar,
    IReadOnlyList<short> FreeMatrix,
    IReadOnlyList<PayLineWin> FreeWins,
    IReadOnlyList<int> FreeBar,
    int Multiplier,
    int FreeLeft,
    int FreeTotal,
    int WheelsLeft,
    int WheelsTotal,
    long WonCoins,
    IReadOnlyList<JackpotTier> Popped);

/// <summary>
/// 🔴 What the store keeps of a session and never shows: the session itself, and an operator's standing jackpot, which the free
/// round of this session is to reach. The wheel's tier is NOT here: it is drawn by the spin of the wheel that pops it, inside
/// that step's own transaction, so a resend reads the tier back off the step it already wrote and never draws a second one.
/// </summary>
/// <param name="Forced">The jackpot an operator ordered, until the wheel has popped it; null for a session nobody ordered.</param>
public sealed record CungHyPhatTaiState(CungHyPhatTaiSession Session, JackpotTier? Forced);

/// <summary>What one step showed. The frame is built from this alone, so nothing a player may not see is in it.</summary>
/// <param name="Spin">The paid spin, on <see cref="PlayCommand.NormalSpin"/>.</param>
/// <param name="Free">The free spin, on <see cref="PlayCommand.FreeSpin"/>.</param>
/// <param name="Wheel">The jackpot the wheel popped, on <see cref="PlayCommand.MiniGame"/>; null otherwise.</param>
public sealed record CungHyPhatTaiShown(
    PlayCommand Command, CungHyPhatTaiSpin? Spin, CungHyPhatTaiSpin? Free, JackpotTier? Wheel, CungHyPhatTaiSession After);

/// <summary>The kinds of an operator's order for a paid spin of Cung Hỷ Phát Tài (docs/TINH-NANG-CHO-PHEP.md).</summary>
public static class CungHyPhatTaiOrders
{
    /// <summary>
    /// The named jackpot. The paid spin opens the free round, and the first free spin of that round lands its Gong on one of the
    /// two reels the bar locks to the jackpot, so the wheel turns at the end of the round and pops the tier ordered. A paid spin
    /// cannot pop by itself: the normal round reaches no jackpot cell at all (<see cref="CungHyPhatTaiBar"/>).
    /// </summary>
    public const short Jackpot = 1;

    /// <summary>The free round: ten free spins.</summary>
    public const short FreeRound = 2;

    /// <summary>The largest credit a paid spin's bar holds, collected.</summary>
    public const short Credits = 3;

    /// <summary>A spin that pays nothing and opens nothing.</summary>
    public const short Nothing = 4;
}

/// <summary>
/// Cung Hỷ Phát Tài (gid 629, the client's bundle ktek_slot_9968, service "9968"): five reels of three on fifty fixed pay lines,
/// a Wild that lands as a whole reel, a Gong riding that reel which collects the bonus bar above it, a free round the bar opens,
/// and four jackpots at every bet level that only the free round can reach. The rules alone: no clock, no I/O, no randomness of
/// its own (CLAUDE.md §8). The wire: docs/cong/go88/HOP-DONG-CUNG-HY-PHAT-TAI.md; the rules and the choice of odds:
/// docs/cong/go88/THIET-KE-SLOT-CUNG-HY-PHAT-TAI.md.
/// </summary>
public sealed class CungHyPhatTaiGame : ICc30Slot
{
    public const short Gid = 629;

    /// <summary>
    /// The coins of the six bet levels. One coin is a fiftieth of a spin — the client stakes one on each of the fifty lines
    /// (Config9968.js:35-36 <c>PAY_LINE_LENGTH</c> 50, <c>TOTAL_BET_CREDIT</c> 50; Sprites/_3/Info_1.png) — so a spin costs
    /// 1,000, 5,000, 25,000, 100,000, 500,000 or 1,000,000. The four largest are the four the lobby rows name
    /// (<c>mucCuocKt</c> 25,000 · 100,000 · 500,000 · 1,000,000 for <c>FTGONG_JP_3</c> to <c>FTGONG_JP_6</c>).
    /// <para>
    /// 🔴 <c>STEPS</c> of T531/Config9968.js:16 is DEAD: the server sends the ladder in <c>extendData.mBet</c> and the client
    /// rebuilds its own from it (T245/MoneyDataStore.js:11-38, T310/Director.js:325-332, which keys each entry by the FIRST
    /// character of its id). Six levels is what the game itself knows: <c>DEFAULT_TRIAL_JACKPOT</c> (Config9968.js:94-119) lists
    /// a pool for bet keys 1 to 6 of each of the four tiers, twenty-four in all.
    /// </para>
    /// <para>
    /// One extra level, keyed "1": T531/Bet9968.js <c>updateExtraBet</c> pins the extra bet to x1 and writes "x1" on the button,
    /// and T531/MainGameWriter9968.js <c>makeScriptSpinClick</c> sends the bet level's key followed by the extra level's, so the
    /// client's <c>betId</c> is "11" to "61".
    /// </para>
    /// </summary>
    public static readonly BetLadder Ladder = new([20, 100, 500, 2_000, 10_000, 20_000], [50], firstExtraKey: 1);

    /// <summary>
    /// The four jackpots, each with a pool at every bet level: twenty-four pools, keyed <c>FTGONG_JP_&lt;betKey&gt;_&lt;TIER&gt;</c>
    /// (Config9968.js:8-10 <c>JP_PREFIX_EVENT</c>, <c>JP_NAMES</c>). The seeds are the client's own trial numbers divided by the coin
    /// of bet level 1: <c>DEFAULT_TRIAL_JACKPOT</c> gives 20,000 · 80,000 · 400,000 · 2,000,000 at level 1, whose coin is 20.
    /// <para>
    /// Checked against the recorded pop: <c>jpInfo</c> "FTGONG_JP_5_GRAND;1.0000025E9" won 1,000,002,500, and bet level 5's coin
    /// is 10,000, so the seed is 100,000 coins with 2,500 fed on top.
    /// </para>
    /// <para>
    /// The shares are whole tenths of a percent so that every level's feed divides exactly: bet level 1 stakes 1,000, and
    /// 1,000 × 30 / 10,000 = 3 with nothing left over, so no level loses a coin of its pools to rounding.
    /// </para>
    /// </summary>
    public static readonly JackpotLadder Pools = new(
    [
        (JackpotTier.Mini, 1_000, 30),
        (JackpotTier.Minor, 4_000, 20),
        (JackpotTier.Major, 20_000, 20),
        (JackpotTier.Grand, 100_000, 50),
    ]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9968";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>Cung Hỷ Phát Tài carries nothing from one session to the next.</summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>What an operator may order of a paid spin. Every one of them fits every bet of the ladder.</summary>
    public IReadOnlyList<Cc30SlotOrder> Orders { get; } =
    [
        new(CungHyPhatTaiOrders.Jackpot, JackpotTier.Grand),
        new(CungHyPhatTaiOrders.Jackpot, JackpotTier.Major),
        new(CungHyPhatTaiOrders.Jackpot, JackpotTier.Minor),
        new(CungHyPhatTaiOrders.Jackpot, JackpotTier.Mini),
        new(CungHyPhatTaiOrders.FreeRound, null),
        new(CungHyPhatTaiOrders.Credits, null),
        new(CungHyPhatTaiOrders.Nothing, null),
    ];

    /// <summary>Every order fits every bet: each bet level plays for its own four pools.</summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        return Ladder.At(bet.BetLevel, bet.ExtraLevel) == bet && order.Kind switch
        {
            CungHyPhatTaiOrders.Jackpot => order.Tier is { } tier && Pools.Tiers.Contains(tier),
            CungHyPhatTaiOrders.FreeRound or CungHyPhatTaiOrders.Credits or CungHyPhatTaiOrders.Nothing => order.Tier is null,
            _ => false,
        };
    }

    Cc30SlotStep ICc30Slot.Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random) => Spin(bet, levers, random);

    /// <summary>The paid spin that opens a session (<see cref="ICc30Slot.Spin"/>): this version reads no carry, and leaves none.</summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Cung Hỷ Phát Tài.", nameof(bet));
        }

        short[] matrix;
        int[] bar;
        JackpotTier? forced = null;
        OutcomeSource source;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            (matrix, bar) = order.Kind switch
            {
                CungHyPhatTaiOrders.Jackpot or CungHyPhatTaiOrders.FreeRound => CungHyPhatTaiReels.DrawOpensFreeRound(random),
                CungHyPhatTaiOrders.Credits => CungHyPhatTaiReels.DrawCollectsCredits(random),
                _ => CungHyPhatTaiReels.DrawBlank(random),
            };
            forced = order.Kind == CungHyPhatTaiOrders.Jackpot ? order.Tier : null;
            source = OutcomeSource.Forced;
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            // A blank spin collects nothing, so it opens no free round and owes no wheel: the auto-lose ends the whole
            // session here, bar and wheel included, and not only this grid.
            (matrix, bar) = CungHyPhatTaiReels.DrawBlank(random);
            source = OutcomeSource.AutoLose;
        }
        else
        {
            matrix = CungHyPhatTaiReels.DrawPaid(random);
            bar = CungHyPhatTaiReels.DrawPaidBar(random);
            source = OutcomeSource.Drawn;
        }

        return Opened(bet, CungHyPhatTaiSpin.Read(matrix, bar, CungHyPhatTaiReels.PaidMultiplier, free: false), forced, source);
    }

    /// <summary>The session a paid spin opens: what the store books and keeps for it. Public for the tests of recorded sessions.</summary>
    /// <param name="forced">The jackpot an operator ordered this session to reach; null for a session nobody ordered.</param>
    public static Cc30SlotStep Opened(CoinBet bet, CungHyPhatTaiSpin spin, JackpotTier? forced, OutcomeSource source)
    {
        ArgumentNullException.ThrowIfNull(spin);
        if (spin.Free)
        {
            throw new ArgumentException("A session is opened by a paid spin.", nameof(spin));
        }

        var free = spin.FreeSpinsWon;
        var wheels = spin.WheelsWon;
        var session = new CungHyPhatTaiSession(
            bet.BetLevel,
            bet.ExtraLevel,
            PhaseOf(free, wheels),
            spin.Matrix,
            spin.Wins,
            spin.Bar,
            [],
            [],
            [],
            spin.Multiplier,
            free,
            free,
            wheels,
            wheels,
            spin.WonCoins,
            []);
        return Step(
            bet.Pay(spin.WonCoins),
            null,
            new CungHyPhatTaiState(session, free > 0 || wheels > 0 ? forced : null),
            new CungHyPhatTaiShown(PlayCommand.NormalSpin, spin, null, null, session),
            source);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var held = Read(state);
        return (held.Session.Phase, command) switch
        {
            (CungHyPhatTaiPhase.FreeRound, PlayCommand.FreeSpin) => FreeSpun(held, random),
            // The wheel takes no choice: the client always sends openCell 1 (T321/gameStateSlot.js triggerMiniGame(1)).
            (CungHyPhatTaiPhase.Wheel, PlayCommand.MiniGame) => Turned(held, random),
            _ => null,
        };
    }

    /// <summary>One free spin of an open session, drawn.</summary>
    public static Cc30SlotStep FreeSpun(CungHyPhatTaiState held, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(random);

        // An operator's jackpot is reached by the first free spin of the round that has not reached one yet.
        var (matrix, bar) = held.Forced is not null && held.Session.WheelsTotal == 0
            ? CungHyPhatTaiReels.DrawReachesJackpot(random)
            : (CungHyPhatTaiReels.DrawFree(random), CungHyPhatTaiReels.DrawFreeBar(random));
        return FreeSpun(held, CungHyPhatTaiSpin.Read(matrix, bar, CungHyPhatTaiReels.DrawMultiplier(random), free: true));
    }

    /// <summary>One free spin of an open session: what the store books and keeps for it. Public for the tests of recorded sessions.</summary>
    public static Cc30SlotStep FreeSpun(CungHyPhatTaiState held, CungHyPhatTaiSpin spin)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(spin);
        if (!spin.Free)
        {
            throw new ArgumentException("A step of the free round is a free spin.", nameof(spin));
        }

        var session = held.Session;
        if (session.Phase != CungHyPhatTaiPhase.FreeRound || session.FreeLeft < 1)
        {
            throw new InvalidOperationException("A free spin of a session that has none left.");
        }

        var bet = BetOf(session);

        // The spin just played is gone; a Gong on the bar's free cell retriggers two more, which the client reads off
        // freeGameRemain rising.
        var left = session.FreeLeft - 1 + spin.FreeSpinsWon;
        var wheels = session.WheelsLeft + spin.WheelsWon;
        var after = session with
        {
            Phase = PhaseOf(left, wheels),
            FreeMatrix = spin.Matrix,
            FreeWins = spin.Wins,
            FreeBar = spin.Bar,
            Multiplier = spin.Multiplier,
            FreeLeft = left,
            FreeTotal = session.FreeTotal + spin.FreeSpinsWon,
            WheelsLeft = wheels,
            WheelsTotal = session.WheelsTotal + spin.WheelsWon,
            WonCoins = checked(session.WonCoins + spin.WonCoins),
        };
        return Step(
            bet.Pay(spin.WonCoins),
            null,
            held with { Session = after },
            new CungHyPhatTaiShown(PlayCommand.FreeSpin, null, spin, null, after),
            OutcomeSource.Drawn);
    }

    /// <summary>
    /// One spin of the jackpot wheel: it pops the tier an operator ordered, or one drawn here, in this step's own transaction.
    /// A resend reads the tier back off the step already written and never draws a second one.
    /// </summary>
    public static Cc30SlotStep Turned(CungHyPhatTaiState held, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(random);
        var session = held.Session;
        if (session.Phase != CungHyPhatTaiPhase.Wheel || session.WheelsLeft < 1)
        {
            throw new InvalidOperationException("A spin of a wheel that is owed none.");
        }

        var tier = held.Forced ?? CungHyPhatTaiReels.DrawTier(random);
        var left = session.WheelsLeft - 1;
        var after = session with
        {
            Phase = PhaseOf(session.FreeLeft, left),
            WheelsLeft = left,
            Popped = [.. session.Popped, tier],
        };
        return Step(
            0,
            new JackpotPop(tier, 0),
            // An order names one jackpot: the wheel has just popped it, so nothing is ordered of the spins that follow.
            new CungHyPhatTaiState(after, null),
            new CungHyPhatTaiShown(PlayCommand.MiniGame, null, null, tier, after),
            OutcomeSource.Drawn);
    }

    /// <summary>
    /// The grid a step showed, as an operator's page draws it. A spin of the wheel shows no grid.
    /// </summary>
    public Cc30SlotGrid? ReadGrid(string shown)
    {
        var step = ReadShown(shown);
        var spin = step.Spin ?? step.Free;
        return spin is null ? null : new Cc30SlotGrid(Reels, Rows, spin.Matrix, spin.Lit(), [], step.Free is not null);
    }

    /// <summary>The bet a session was staked at.</summary>
    public static CoinBet BetOf(CungHyPhatTaiSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return Ladder.At(session.BetLevel, session.ExtraLevel)
            ?? throw new InvalidOperationException("A session of no bet of Cung Hỷ Phát Tài.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static CungHyPhatTaiState Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<CungHyPhatTaiState>(state, Json)
            ?? throw new InvalidOperationException("A session of Cung Hỷ Phát Tài that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static CungHyPhatTaiShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<CungHyPhatTaiShown>(shown, Json)
            ?? throw new InvalidOperationException("A step of Cung Hỷ Phát Tài that shows nothing.");
    }

    /// <summary>
    /// Where a session stands with this many free spins and this many spins of the wheel left: the free round always runs to its
    /// end first, and the wheel turns after it.
    /// </summary>
    private static CungHyPhatTaiPhase PhaseOf(int freeLeft, int wheelsLeft) =>
        freeLeft > 0 ? CungHyPhatTaiPhase.FreeRound
        : wheelsLeft > 0 ? CungHyPhatTaiPhase.Wheel
        : CungHyPhatTaiPhase.Finished;

    private static Cc30SlotStep Step(long won, JackpotPop? pop, CungHyPhatTaiState state, CungHyPhatTaiShown shown, OutcomeSource source) =>
        new(
            won,
            pop,
            shown.After.Phase switch
            {
                CungHyPhatTaiPhase.FreeRound => PlayCommand.FreeSpin,
                CungHyPhatTaiPhase.Wheel => PlayCommand.MiniGame,
                _ => null,
            },
            JsonSerializer.Serialize(state, Json),
            JsonSerializer.Serialize(shown, Json),
            source);
}
