using Platform.Core.Ledger;

namespace Games.BatMon;

/// <summary>
/// What a bet on a gate comes back as, in whole times its stake, the stake included (docs/cong/go88/HOP-DONG-BAT-MON.md §2, §8.1): each
/// wheel that stops on the gate counts <see cref="Hit"/>, or <see cref="DoubledHit"/> when it stops on its X2 cell; a bet that counts
/// nothing loses, one that counts m gets back 1 + m. No rules picture in either client, so the table is the lane's, the X2 draw the
/// lead's (table A, 2026-12-17): about 97.69 % back (1141/1168), pinned exactly by the tests.
/// </summary>
public static class Paytable
{
    /// <summary>What a wheel stopping on the gate counts.</summary>
    public const int Hit = 1;

    /// <summary>What it counts when it stops on its X2 cell.</summary>
    public const int DoubledHit = 2;

    /// <summary>The most a bet gets back: four wheels on its gate, each on its X2 cell (a jackpot round only); 7 in a fair round.</summary>
    public const int HighestReturn = 1 + Wheels.Count * DoubledHit;

    /// <summary>What a bet on <paramref name="gate"/> gets back, in times its stake: 0, or 1 + what its wheels count.</summary>
    public static int Multiplier(int gate, Outcome outcome, BonusCells bonus)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(bonus);
        if (!Wheels.IsGate(gate))
        {
            throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate.");
        }

        var counted = 0;
        for (var wheel = 0; wheel < Wheels.Count; wheel++)
        {
            if (outcome.Gates[wheel] == gate)
            {
                counted += bonus.IsDoubled(wheel, gate) ? DoubledHit : Hit;
            }
        }

        return counted == 0 ? 0 : 1 + counted;
    }
}

/// <summary>One bet as the settlement reads it: its player, gate and stake in coins.</summary>
public readonly record struct PlacedBet(long PlayerId, int Gate, long Amount);

/// <summary>A round settled: what each player gets back, and the totals (coins).</summary>
public sealed record Settlement(IReadOnlyDictionary<long, long> ReturnedByPlayer, long Staked, long Paid)
{
    /// <summary>What the house keeps (negative when it pays out more than it took).</summary>
    public long HouseNet => Staked - Paid;
}

/// <summary>Bat Mon's money rules: every return is a stake times a whole multiplier, nothing is divided or rounded. Pure.</summary>
public static class RoundRules
{
    /// <summary>What <paramref name="bet"/> gets back on <paramref name="outcome"/> with the round's X2 cells.</summary>
    public static long ReturnOf(PlacedBet bet, Outcome outcome, BonusCells bonus)
    {
        if (bet.Amount < 1 || bet.Amount > BetAdmission.MostPerGate)
        {
            throw new ArgumentOutOfRangeException(nameof(bet), bet.Amount, "A bet's stake is 1 to the gate's limit.");
        }

        return checked(bet.Amount * Paytable.Multiplier(bet.Gate, outcome, bonus));
    }

    /// <summary>The round's settlement: each player's return (every bettor has an entry, 0 when all lost), the stakes and the payout.</summary>
    public static Settlement Settle(Outcome outcome, BonusCells bonus, IReadOnlyList<PlacedBet> bets)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(bonus);
        ArgumentNullException.ThrowIfNull(bets);
        var returned = new Dictionary<long, long>();
        long staked = 0;
        long paid = 0;
        foreach (var bet in bets)
        {
            var back = ReturnOf(bet, outcome, bonus);
            staked = checked(staked + bet.Amount);
            paid = checked(paid + back);
            returned[bet.PlayerId] = checked(returned.GetValueOrDefault(bet.PlayerId) + back);
        }

        return new Settlement(returned, staked, paid);
    }

    /// <summary>
    /// The most one player's bets on a gate can get back in a round: its limit × the highest multiplier. Must stay JavaScript-safe
    /// (CLAUDE.md rule 13; <see cref="MoneyLimits.MaxAbsoluteAmount"/>), which the tests hold.
    /// </summary>
    public static long MostReturnedOnAGate => checked(BetAdmission.MostPerGate * Paytable.HighestReturn);
}

/// <summary>Why a bet request was refused.</summary>
public enum BetRefusal
{
    /// <summary>The round no longer takes bets (or the request names another round).</summary>
    BettingClosed = 1,

    /// <summary>The login that sent it has ended, or is not the bettor's.</summary>
    SessionEnded = 2,

    /// <summary>An amount is below <see cref="BetAdmission.LeastStake"/>.</summary>
    BelowMinimum = 3,

    /// <summary>A gate's total (what the player would hold with this request in) is over <see cref="BetAdmission.MostPerGate"/>.</summary>
    OverLimit = 4,

    /// <summary>Not enough in the main wallet.</summary>
    InsufficientFunds = 5,

    /// <summary>No stake, a gate out of 0..7 or named twice, an amount out of range — the client never sends one.</summary>
    Malformed = 6,
}

/// <summary>One gate and an amount a request adds to it.</summary>
public readonly record struct BetStake(int Gate, long Amount);

/// <summary>
/// What a request may add (docs/cong/go88/HOP-DONG-BAT-MON.md §5, §16 Q12, the lead's 2026-12-17): every amount at least
/// <see cref="LeastStake"/> (the client's smallest chip, T058/EightGateController.ts:41) and a player's total on a gate in a round at most
/// <see cref="MostPerGate"/>. A request (6002: one gate; 6010: several) is taken or refused whole. Pure: funds and the round's phase are
/// the store's to check.
/// </summary>
public static class BetAdmission
{
    public const long LeastStake = 1_000;

    public const long MostPerGate = 100_000_000;

    /// <summary>
    /// Why <paramref name="stakes"/> may not go in on top of what the player already holds on each gate (<paramref name="holding"/>, eight
    /// entries by gate), or null when they may.
    /// </summary>
    public static BetRefusal? Check(IReadOnlyList<BetStake> stakes, IReadOnlyList<long> holding)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        ArgumentNullException.ThrowIfNull(holding);
        if (holding.Count != Wheels.Gates)
        {
            throw new ArgumentException("What the player holds on each of the eight gates.", nameof(holding));
        }

        if (stakes.Count == 0 || stakes.Count > Wheels.Gates
            || stakes.Any(stake => !Wheels.IsGate(stake.Gate) || stake.Amount < 1 || stake.Amount > MostPerGate)
            || stakes.Select(stake => stake.Gate).Distinct().Count() != stakes.Count)
        {
            return BetRefusal.Malformed;
        }

        if (stakes.Any(stake => stake.Amount < LeastStake))
        {
            return BetRefusal.BelowMinimum;
        }

        if (stakes.Any(stake => holding[stake.Gate] + stake.Amount > MostPerGate))
        {
            return BetRefusal.OverLimit;
        }

        return null;
    }
}

/// <summary>
/// The admin's "auto thua" (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2; docs/TINH-NANG-CHO-PHEP.md): with the X2 cells already drawn, of the
/// <see cref="Outcome.NormalCount"/> fair outcomes the ones the house keeps most on, one of them drawn evenly — so a round with no bets on
/// some gates does not always stop the same way. Never the jackpot's pattern. Pure: the draw comes from the source handed in.
/// </summary>
public static class AutoLose
{
    /// <summary>
    /// Whether this round is forced to lose, given the standing percentage and a uniform roll in [0, 100): percent ≤ 0 never strikes (off),
    /// ≥ 100 always; otherwise when roll &lt; percent. The caller draws the roll from a cryptographic source (CLAUDE.md rule 15).
    /// </summary>
    public static bool Strikes(int percent, int roll) => percent > 0 && (percent >= 100 || roll < percent);

    /// <summary>The fair outcomes with the most house net on <paramref name="bets"/> given <paramref name="bonus"/>, in <see cref="Outcome.Normal"/>'s order.</summary>
    public static IReadOnlyList<Outcome> Worst(IReadOnlyList<PlacedBet> bets, BonusCells bonus)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(bonus);

        // The payout is linear in the stakes, so a gate's total is all the house net needs.
        var onGate = new long[Wheels.Gates];
        foreach (var bet in bets)
        {
            if (!Wheels.IsGate(bet.Gate))
            {
                throw new ArgumentOutOfRangeException(nameof(bets), bet.Gate, "Not a gate.");
            }

            onGate[bet.Gate] = checked(onGate[bet.Gate] + bet.Amount);
        }

        var worst = new List<Outcome>();
        var least = long.MaxValue;
        foreach (var outcome in Outcome.Normal)
        {
            long paid = 0;
            for (var gate = 0; gate < Wheels.Gates; gate++)
            {
                paid = checked(paid + onGate[gate] * Paytable.Multiplier(gate, outcome, bonus));
            }

            if (paid < least)
            {
                least = paid;
                worst.Clear();
            }

            if (paid == least)
            {
                worst.Add(outcome);
            }
        }

        return worst;
    }

    /// <summary>One of <see cref="Worst(IReadOnlyList{PlacedBet}, BonusCells)"/>, drawn evenly from <paramref name="random"/>.</summary>
    public static Outcome Worst(IReadOnlyList<PlacedBet> bets, BonusCells bonus, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var worst = Worst(bets, bonus);
        return worst[random.NextBelow(worst.Count)];
    }
}

/// <summary>
/// A round's rhythm from its open, <c>6005</c> (docs/cong/go88/HOP-DONG-BAT-MON.md §4; the lead's, 2026-12-17): bets until
/// <see cref="Closes"/> (the client stops itself 3 s before the spin), when the X2 cells and the outcome are drawn and <c>6026</c> goes out;
/// the settlement and <c>6006</c> at <see cref="Settles"/> (the client's betting countdown, <c>tFB</c>); the next round at
/// <see cref="Ends"/>, later by <see cref="JackpotExtra"/> after a pop (the dragon's show, <c>tfjpA</c>).
/// </summary>
public sealed record RoundSchedule
{
    /// <summary>The game's: close at 22 s, settle at 25 s, next round at 43 s; a pop adds 5 s.</summary>
    public static RoundSchedule Game { get; } =
        new(TimeSpan.FromSeconds(22), TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(43), TimeSpan.FromSeconds(5));

    public RoundSchedule(TimeSpan closes, TimeSpan settles, TimeSpan ends, TimeSpan jackpotExtra)
    {
        if (closes <= TimeSpan.Zero || settles <= closes || ends <= settles || jackpotExtra < TimeSpan.Zero)
        {
            throw new ArgumentException($"A round closes after it opens, settles after it closes, ends after it settles: {closes}, {settles}, {ends}, {jackpotExtra}.");
        }

        (Closes, Settles, Ends, JackpotExtra) = (closes, settles, ends, jackpotExtra);
    }

    /// <summary>From the open to the close: how long bets are taken.</summary>
    public TimeSpan Closes { get; }

    /// <summary>From the open to the settlement and the result on the wire: the client's countdown (<c>tFB</c>).</summary>
    public TimeSpan Settles { get; }

    /// <summary>From the open to the next round's.</summary>
    public TimeSpan Ends { get; }

    /// <summary>What a pop adds to the round (<c>tfjpA</c>).</summary>
    public TimeSpan JackpotExtra { get; }

    /// <summary>From the result to the next round (<c>tFP</c>): the spin and the show.</summary>
    public TimeSpan Shows => Ends - Settles;
}
