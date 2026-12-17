using Platform.Core.Ledger;

namespace Games.TamHoa;

/// <summary>
/// What a bet comes back as, the stake included (docs/cong/go88/HOP-DONG-TAM-HOA.md §2, §8.1): a bet on the result's gate gets
/// <see cref="WinPercent"/>/100 times its stake, one on another gate nothing. No rules picture in either client, so the odds are the
/// lead's (2.94, 2026-12-17): 49/50 back, pinned exactly by the tests. One constant: the store, the wire's <c>od</c> and the reconciliation's
/// SQL all follow it.
/// </summary>
public static class Paytable
{
    /// <summary>The winning gate's odds in hundredths (the wire's <c>od</c> 2.94).</summary>
    public const int WinPercent = 294;

    /// <summary>
    /// What <paramref name="amount"/> on <paramref name="gate"/> gets back when the wheel stops on <paramref name="result"/>. A stake is a
    /// whole number of <see cref="BetAdmission.Step"/>, so the division is exact: nothing is rounded, nothing is left over.
    /// </summary>
    public static long ReturnOf(int gate, long amount, int result)
    {
        if (!Wheel.IsGate(gate) || !Wheel.IsGate(result))
        {
            throw new ArgumentOutOfRangeException(nameof(gate), $"Gate {gate}, result {result}: not gates.");
        }

        if (amount < 0 || amount % BetAdmission.Step != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "A stake is a whole number of steps.");
        }

        return gate == result ? checked(amount * WinPercent) / 100 : 0;
    }

    /// <summary>The wire's odds of <paramref name="gate"/> (<c>11006 rs.b[].od</c>), in hundredths: <see cref="WinPercent"/> or 0.</summary>
    public static int OddsPercentOf(int gate, int result) => Wheel.IsGate(gate) && Wheel.IsGate(result)
        ? gate == result ? WinPercent : 0
        : throw new ArgumentOutOfRangeException(nameof(gate), $"Gate {gate}, result {result}: not gates.");
}

/// <summary>One bet as the settlement reads it: its player, gate and stake in coins.</summary>
public readonly record struct PlacedBet(long PlayerId, int Gate, long Amount);

/// <summary>A round settled: what each player gets back, and the totals (coins).</summary>
public sealed record Settlement(IReadOnlyDictionary<long, long> ReturnedByPlayer, long Staked, long Paid)
{
    /// <summary>What the house keeps (negative when it pays out more than it took).</summary>
    public long HouseNet => Staked - Paid;
}

/// <summary>Tam Hoa's money rules: every return is a stake times the odds, exact. Pure.</summary>
public static class RoundRules
{
    /// <summary>What <paramref name="bet"/> gets back when the wheel stops on <paramref name="result"/>.</summary>
    public static long ReturnOf(PlacedBet bet, int result)
    {
        if (bet.Amount < 1 || bet.Amount > BetAdmission.MostPerGate)
        {
            throw new ArgumentOutOfRangeException(nameof(bet), bet.Amount, "A bet's stake is 1 to the gate's limit.");
        }

        return Paytable.ReturnOf(bet.Gate, bet.Amount, result);
    }

    /// <summary>The round's settlement: each player's return (every bettor has an entry, 0 when all lost), the stakes and the payout.</summary>
    public static Settlement Settle(int result, IReadOnlyList<PlacedBet> bets)
    {
        ArgumentNullException.ThrowIfNull(bets);
        if (!Wheel.IsGate(result))
        {
            throw new ArgumentOutOfRangeException(nameof(result), result, "Not a gate.");
        }

        var returned = new Dictionary<long, long>();
        long staked = 0;
        long paid = 0;
        foreach (var bet in bets)
        {
            var back = ReturnOf(bet, result);
            staked = checked(staked + bet.Amount);
            paid = checked(paid + back);
            returned[bet.PlayerId] = checked(returned.GetValueOrDefault(bet.PlayerId) + back);
        }

        return new Settlement(returned, staked, paid);
    }

    /// <summary>
    /// The most one player gets back in a round: only one gate wins, so its limit × the odds — 294,000,000. Must stay JavaScript-safe
    /// (CLAUDE.md rule 13; <see cref="MoneyLimits.MaxAbsoluteAmount"/>), which the tests hold.
    /// </summary>
    public static long MostReturnedInARound => checked(BetAdmission.MostPerGate * Paytable.WinPercent) / 100;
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

    /// <summary>
    /// No stake, a gate out of 1..3 or named twice, an amount out of range or not a whole number of <see cref="BetAdmission.Step"/> — the
    /// client's chips never send one.
    /// </summary>
    Malformed = 6,
}

/// <summary>One gate and an amount a request adds to it.</summary>
public readonly record struct BetStake(int Gate, long Amount);

/// <summary>
/// What a request may add (docs/cong/go88/HOP-DONG-TAM-HOA.md §1, §16 Q5, the lead's 2026-12-17): every amount at least
/// <see cref="LeastStake"/> and a whole number of <see cref="Step"/> (the G0 group's chips, 1K..50M, DW/T053/DWConfig.ts:10-24 — so
/// × 2.94 is always whole), and a player's total on a gate in a round at most <see cref="MostPerGate"/>. A request (11002: one gate;
/// 11010: several) is taken or refused whole. Pure: funds and the round's phase are the store's to check.
/// </summary>
public static class BetAdmission
{
    public const long LeastStake = 1_000;

    public const long Step = 1_000;

    public const long MostPerGate = 100_000_000;

    /// <summary>
    /// Why <paramref name="stakes"/> may not go in on top of what the player already holds on each gate (<paramref name="holding"/>, three
    /// entries, gate 1 first), or null when they may.
    /// </summary>
    public static BetRefusal? Check(IReadOnlyList<BetStake> stakes, IReadOnlyList<long> holding)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        ArgumentNullException.ThrowIfNull(holding);
        if (holding.Count != Wheel.Gates)
        {
            throw new ArgumentException("What the player holds on each of the three gates.", nameof(holding));
        }

        if (stakes.Count == 0 || stakes.Count > Wheel.Gates
            || stakes.Any(stake => !Wheel.IsGate(stake.Gate) || stake.Amount < 1 || stake.Amount > MostPerGate)
            || stakes.Select(stake => stake.Gate).Distinct().Count() != stakes.Count)
        {
            return BetRefusal.Malformed;
        }

        if (stakes.Any(stake => stake.Amount < LeastStake))
        {
            return BetRefusal.BelowMinimum;
        }

        if (stakes.Any(stake => stake.Amount % Step != 0))
        {
            return BetRefusal.Malformed;
        }

        if (stakes.Any(stake => holding[stake.Gate - Wheel.First] + stake.Amount > MostPerGate))
        {
            return BetRefusal.OverLimit;
        }

        return null;
    }
}

/// <summary>
/// The admin's "auto thua" (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2; docs/TINH-NANG-CHO-PHEP.md): of the three results the ones the house
/// keeps most on, one of them drawn evenly — so a round with no bets does not always stop the same way. Pure: the draw comes from the source
/// handed in.
/// </summary>
public static class AutoLose
{
    /// <summary>
    /// Whether this round is forced to lose, given the standing percentage and a uniform roll in [0, 100): percent ≤ 0 never strikes (off),
    /// ≥ 100 always; otherwise when roll &lt; percent. The caller draws the roll from a cryptographic source (CLAUDE.md rule 15).
    /// </summary>
    public static bool Strikes(int percent, int roll) => percent > 0 && (percent >= 100 || roll < percent);

    /// <summary>The results with the most house net on <paramref name="bets"/>, gate 1 first.</summary>
    public static IReadOnlyList<int> Worst(IReadOnlyList<PlacedBet> bets)
    {
        ArgumentNullException.ThrowIfNull(bets);

        // The payout is linear in the stakes, so a gate's total is all the house net needs.
        var onGate = new long[Wheel.Gates];
        foreach (var bet in bets)
        {
            if (!Wheel.IsGate(bet.Gate))
            {
                throw new ArgumentOutOfRangeException(nameof(bets), bet.Gate, "Not a gate.");
            }

            onGate[bet.Gate - Wheel.First] = checked(onGate[bet.Gate - Wheel.First] + bet.Amount);
        }

        var worst = new List<int>();
        var least = long.MaxValue;
        foreach (var result in Wheel.All)
        {
            long paid = 0;
            foreach (var gate in Wheel.All)
            {
                paid = checked(paid + Paytable.ReturnOf(gate, onGate[gate - Wheel.First], result));
            }

            if (paid < least)
            {
                least = paid;
                worst.Clear();
            }

            if (paid == least)
            {
                worst.Add(result);
            }
        }

        return worst;
    }

    /// <summary>One of <see cref="Worst(IReadOnlyList{PlacedBet})"/>, drawn evenly from <paramref name="random"/>.</summary>
    public static int Worst(IReadOnlyList<PlacedBet> bets, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var worst = Worst(bets);
        return worst[random.NextBelow(worst.Count)];
    }
}

/// <summary>
/// A round's rhythm from its open, <c>11005</c> (docs/cong/go88/HOP-DONG-TAM-HOA.md §4; the lead's, 2026-12-17 — the client's defaults,
/// T053/DWController.ts:114, 115, 129): bets until <see cref="Closes"/> (when the client stops itself, <c>tFB</c> − <c>tFD</c>); the
/// settlement and <c>11006</c> at <see cref="Settles"/> (the countdown's end, <c>tFB</c>); the next round at <see cref="Ends"/> (after the
/// spin and the show, <c>tFP</c>). A pop's show fits inside <c>tFP</c>: no round is longer than another.
/// </summary>
public sealed record RoundSchedule
{
    /// <summary>The game's: close at 10 s, settle at 15 s, next round at 43 s.</summary>
    public static RoundSchedule Game { get; } = new(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(43));

    public RoundSchedule(TimeSpan closes, TimeSpan settles, TimeSpan ends)
    {
        if (closes <= TimeSpan.Zero || settles <= closes || ends <= settles)
        {
            throw new ArgumentException($"A round closes after it opens, settles after it closes, ends after it settles: {closes}, {settles}, {ends}.");
        }

        (Closes, Settles, Ends) = (closes, settles, ends);
    }

    /// <summary>From the open to the close: how long bets are taken.</summary>
    public TimeSpan Closes { get; }

    /// <summary>From the open to the settlement and the result on the wire: the client's countdown (<c>tFB</c>).</summary>
    public TimeSpan Settles { get; }

    /// <summary>From the open to the next round's.</summary>
    public TimeSpan Ends { get; }

    /// <summary>From the close to the countdown's end: when the client no longer lets a bet go (<c>tFD</c>).</summary>
    public TimeSpan Denies => Settles - Closes;

    /// <summary>From the result to the next round (<c>tFP</c>): the spin and the show.</summary>
    public TimeSpan Shows => Ends - Settles;
}
