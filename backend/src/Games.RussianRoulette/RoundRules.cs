namespace Games.RussianRoulette;

/// <summary>
/// What a bet comes back as, the stake included (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §2, §8.1): exactly what the table prints —
/// <c>1:2</c> on the two gunmen and <c>1:6</c> on the six chambers
/// (subgames/russianroulette/_atlas/RussianRouletteBetTable.plist, frames <c>odd_green</c>, <c>odd_red</c>, <c>odd_1</c>..<c>odd_6</c>).
/// <para>
/// 🔴 The rake is 0 (the lead's, 2026-12-27): a rules picture in the client is binding (CLAUDE.md §7), so the odds may not be shaved.
/// The house's edge comes from the admin's levers, not from the coefficients. The two coefficients live here and nowhere else — the
/// store, the wire's odds and the reconciliation's SQL all read them —, so keeping 2 % one day is a change to these two numbers
/// (196 and 588) and to <see cref="Version"/>.
/// </para>
/// </summary>
public static class Paytable
{
    /// <summary>A gunman's odds in hundredths: the table's <c>1:2</c>, the stake included.</summary>
    public const int ColourPercent = 200;

    /// <summary>A chamber's odds in hundredths: the table's <c>1:6</c>, the stake included.</summary>
    public const int ChamberPercent = 600;

    /// <summary>
    /// Which paytable a round was settled under: stored on the round, so the reconciliation and the bet history read back the
    /// numbers that round actually paid. Up by one whenever a coefficient changes.
    /// </summary>
    public const short Version = 1;

    /// <summary>The odds of <paramref name="entry"/> in hundredths, whether it wins or not.</summary>
    public static int PercentOf(int entry) => Entries.IsColour(entry) ? ColourPercent
        : Entries.IsChamber(entry) ? ChamberPercent
        : throw new ArgumentOutOfRangeException(nameof(entry), entry, "Not a gate.");

    /// <summary>
    /// What <paramref name="amount"/> on <paramref name="entry"/> gets back when the round ends in <paramref name="outcome"/>. A
    /// stake is a whole number of <see cref="BetAdmission.Step"/> and both coefficients are whole hundreds, so the division is
    /// exact: nothing is rounded and nothing is left over. Were a coefficient ever made uneven, the remainder stays with the house
    /// (CLAUDE.md §3.2 rule 8).
    /// </summary>
    public static long ReturnOf(int entry, long amount, Outcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (amount < 0 || amount % BetAdmission.Step != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "A stake is a whole number of steps.");
        }

        return outcome.Wins(entry) ? checked(amount * PercentOf(entry)) / 100 : 0;
    }

    /// <summary>The wire's odds of <paramref name="entry"/> for a settled round (<c>8006 rs.b[].od</c>), in hundredths: its odds or 0.</summary>
    public static int OddsPercentOf(int entry, Outcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return outcome.Wins(entry) ? PercentOf(entry) : 0;
    }
}

/// <summary>One bet as the settlement reads it: its player, gate and stake in coins.</summary>
public readonly record struct PlacedBet(long PlayerId, int Entry, long Amount);

/// <summary>A round settled: what each player gets back, and the totals (coins).</summary>
public sealed record Settlement(IReadOnlyDictionary<long, long> ReturnedByPlayer, long Staked, long Paid)
{
    /// <summary>What the house keeps (negative when it pays out more than it took).</summary>
    public long HouseNet => Staked - Paid;
}

/// <summary>Russian Roulette's money rules: every return is a stake times the odds, exact. Pure.</summary>
public static class RoundRules
{
    /// <summary>What <paramref name="bet"/> gets back when the round ends in <paramref name="outcome"/>.</summary>
    public static long ReturnOf(PlacedBet bet, Outcome outcome)
    {
        if (bet.Amount < 1 || bet.Amount > BetAdmission.MostPerGate)
        {
            throw new ArgumentOutOfRangeException(nameof(bet), bet.Amount, "A bet's stake is 1 to the gate's limit.");
        }

        return Paytable.ReturnOf(bet.Entry, bet.Amount, outcome);
    }

    /// <summary>The round's settlement: each player's return (every bettor has an entry, 0 when all lost), the stakes and the payout.</summary>
    public static Settlement Settle(Outcome outcome, IReadOnlyList<PlacedBet> bets)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(bets);

        var returned = new Dictionary<long, long>();
        long staked = 0;
        long paid = 0;
        foreach (var bet in bets)
        {
            var back = ReturnOf(bet, outcome);
            staked = checked(staked + bet.Amount);
            paid = checked(paid + back);
            returned[bet.PlayerId] = checked(returned.GetValueOrDefault(bet.PlayerId) + back);
        }

        return new Settlement(returned, staked, paid);
    }

    /// <summary>
    /// What the eight gates hold, in <see cref="Entries.All"/>'s order: the stakes a settlement needs, since every payout is linear
    /// in them.
    /// </summary>
    public static long[] TotalsByEntry(IReadOnlyList<PlacedBet> bets)
    {
        ArgumentNullException.ThrowIfNull(bets);
        var totals = new long[Entries.All.Count];
        foreach (var bet in bets)
        {
            totals[Entries.IndexOf(bet.Entry)] = checked(totals[Entries.IndexOf(bet.Entry)] + bet.Amount);
        }

        return totals;
    }

    /// <summary>What the house would pay on <paramref name="totals"/> if the round ended in <paramref name="outcome"/>.</summary>
    public static long PaidOn(IReadOnlyList<long> totals, Outcome outcome)
    {
        ArgumentNullException.ThrowIfNull(totals);
        ArgumentNullException.ThrowIfNull(outcome);
        if (totals.Count != Entries.All.Count)
        {
            throw new ArgumentException($"One total per gate, {Entries.All.Count} in all.", nameof(totals));
        }

        long paid = 0;
        foreach (var entry in Entries.All)
        {
            paid = checked(paid + Paytable.ReturnOf(entry, totals[Entries.IndexOf(entry)], outcome));
        }

        return paid;
    }

    /// <summary>
    /// The most one player gets back in a round: a colour and a chamber both win, so the gate's limit × (2 + 6) —
    /// 800,000,000. Must stay JavaScript-safe (CLAUDE.md rule 13; <see cref="Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount"/>),
    /// which the tests hold.
    /// </summary>
    public static long MostReturnedInARound =>
        (checked(BetAdmission.MostPerGate * Paytable.ColourPercent) / 100) + (checked(BetAdmission.MostPerGate * Paytable.ChamberPercent) / 100);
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

    /// <summary>No stake, a gate that is not one of the eight or is named twice, an amount out of range or not a whole number of
    /// <see cref="BetAdmission.Step"/> — the client's chips never send one.</summary>
    Malformed = 6,
}

/// <summary>One gate and an amount a request adds to it.</summary>
public readonly record struct BetStake(int Entry, long Amount);

/// <summary>
/// What a request may add (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §1; the lead's, 2026-12-27): every amount at least
/// <see cref="LeastStake"/> and a whole number of <see cref="Step"/> — the table's chips are 500, 1K, 5K, … 100M
/// (subgames/russianroulette/scripts/T661/RRConfig103.ts:18-19), all whole multiples of 500 —, and a player's total on a gate in a
/// round at most <see cref="MostPerGate"/>. A request (<c>8002</c>: one gate; <c>8010</c>: the last round's whole board) is taken or
/// refused whole. Pure: funds and the round's phase are the store's to check.
/// </summary>
public static class BetAdmission
{
    public const long LeastStake = 500;

    public const long Step = 500;

    public const long MostPerGate = 100_000_000;

    /// <summary>
    /// Why <paramref name="stakes"/> may not go in on top of what the player already holds on each gate (<paramref name="holding"/>,
    /// eight entries in <see cref="Entries.All"/>'s order), or null when they may.
    /// </summary>
    public static BetRefusal? Check(IReadOnlyList<BetStake> stakes, IReadOnlyList<long> holding)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        ArgumentNullException.ThrowIfNull(holding);
        if (holding.Count != Entries.All.Count)
        {
            throw new ArgumentException($"What the player holds on each of the {Entries.All.Count} gates.", nameof(holding));
        }

        if (stakes.Count == 0 || stakes.Count > Entries.All.Count
            || stakes.Any(stake => !Entries.IsEntry(stake.Entry) || stake.Amount < 1 || stake.Amount > MostPerGate)
            || stakes.Select(stake => stake.Entry).Distinct().Count() != stakes.Count)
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

        if (stakes.Any(stake => holding[Entries.IndexOf(stake.Entry)] + stake.Amount > MostPerGate))
        {
            return BetRefusal.OverLimit;
        }

        return null;
    }
}

/// <summary>
/// The admin's "auto thua" (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2; docs/TINH-NANG-CHO-PHEP.md): of the twelve outcomes the ones the
/// house keeps most on, one of them drawn evenly — so a round with no bets does not always end the same way. Pure: the draw comes
/// from the source handed in.
/// </summary>
public static class AutoLose
{
    /// <summary>
    /// Whether this round is forced to lose, given the standing percentage and a uniform roll in [0, 100): percent ≤ 0 never strikes
    /// (off), ≥ 100 always; otherwise when roll &lt; percent. The caller draws the roll from a cryptographic source (CLAUDE.md rule 15).
    /// </summary>
    public static bool Strikes(int percent, int roll) => percent > 0 && (percent >= 100 || roll < percent);

    /// <summary>The outcomes with the most house net on <paramref name="bets"/>, in <see cref="Outcome.All"/>'s order.</summary>
    public static IReadOnlyList<Outcome> Worst(IReadOnlyList<PlacedBet> bets)
    {
        ArgumentNullException.ThrowIfNull(bets);

        var totals = RoundRules.TotalsByEntry(bets);
        var worst = new List<Outcome>();
        var least = long.MaxValue;
        foreach (var outcome in Outcome.All)
        {
            var paid = RoundRules.PaidOn(totals, outcome);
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

    /// <summary>One of <see cref="Worst(IReadOnlyList{PlacedBet})"/>, drawn evenly from <paramref name="random"/>.</summary>
    public static Outcome Worst(IReadOnlyList<PlacedBet> bets, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var worst = Worst(bets);
        return worst[random.NextBelow(worst.Count)];
    }
}

/// <summary>
/// A round's rhythm from its open, <c>8005</c> (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §4): bets until <see cref="Closes"/>, when
/// the client stops itself (<c>tFB</c> − <c>tFD</c>) and the close picks the shown result; the settlement and <c>8006</c> at
/// <see cref="Settles"/> (the countdown's end, <c>tFB</c>); the next round after the show.
/// <para>
/// 🔴 The show's length is the client's, not ours: a player who subscribes in the middle of it works out how far along the animation
/// is from <c>TIME_ANIM_TOTAL_END_PHASE[chamber − 1]</c> (T666/RREndPhase.ts:154-210), so the server has to hold the phase open for
/// exactly as long — see <see cref="ShowsFor"/>.
/// </para>
/// </summary>
public sealed record RoundSchedule
{
    /// <summary>The client's show, by chamber, in milliseconds (T661/RRConfig.ts:27 <c>TIME_ANIM_TOTAL_END_PHASE</c>).</summary>
    private static readonly int[] ShowMilliseconds = [28_000, 32_000, 36_000, 40_000, 44_500, 48_500];

    /// <summary>The same with the jackpot's seven seconds (T661/RRConfig.ts:28 <c>TIME_ANIM_TOTAL_END_PHASE_JACKPOT</c>).</summary>
    private static readonly int[] JackpotShowMilliseconds = [35_000, 39_000, 43_000, 47_000, 51_500, 55_500];

    /// <summary>The game's: the client's countdown is 20 s (<c>tFB</c>) and it locks 3 s before the end (<c>tFD</c>).</summary>
    public static RoundSchedule Game { get; } = new(TimeSpan.FromSeconds(17), TimeSpan.FromSeconds(20));

    public RoundSchedule(TimeSpan closes, TimeSpan settles)
    {
        if (closes <= TimeSpan.Zero || settles <= closes)
        {
            throw new ArgumentException($"A round closes after it opens and settles after it closes: {closes}, {settles}.");
        }

        (Closes, Settles) = (closes, settles);
    }

    /// <summary>From the open to the close: how long bets are taken.</summary>
    public TimeSpan Closes { get; }

    /// <summary>From the open to the settlement and the result on the wire: the client's countdown (<c>tFB</c>).</summary>
    public TimeSpan Settles { get; }

    /// <summary>From the close to the countdown's end: when the client no longer lets a bet go (<c>tFD</c>).</summary>
    public TimeSpan Denies => Settles - Closes;

    /// <summary>How long the show runs after the result, for <paramref name="chamber"/> and whether the round popped.</summary>
    public static TimeSpan ShowsFor(int chamber, bool jackpot) => Entries.IsChamber(chamber)
        ? TimeSpan.FromMilliseconds((jackpot ? JackpotShowMilliseconds : ShowMilliseconds)[chamber - Entries.FirstChamber])
        : throw new ArgumentOutOfRangeException(nameof(chamber), chamber, "Not a chamber.");

    /// <summary>From this round's open to the next one's, for <paramref name="chamber"/> and whether the round popped.</summary>
    public TimeSpan EndsFor(int chamber, bool jackpot) => Settles + ShowsFor(chamber, jackpot);
}
