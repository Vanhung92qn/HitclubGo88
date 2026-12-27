using Platform.Core.Ledger;

namespace Games.HacHong;

/// <summary>
/// What a bet on an entry comes back as, the stake included — the table the client prints on its own felt
/// (assets/subgames/game_chung/Spines/BlackRed_Animation, the regions <c>Table/9 VN …</c> and <c>Table/9 EN …</c>): ĐEN and ĐỎ 1:2,
/// ĐÔI 1:5.5, THÙNG 1:19, SẢNH 1:28, each suit 1:1.68. "1:X" is X times the stake with the stake in it — read the other way a suit
/// would give back 157 % of what it takes. The rates are kept in hundredths so money stays whole (CLAUDE.md rule 8).
/// <para>
/// The returns that follow: spade/club/diamond/heart 12961/22100 × 1.68 = 98.53 %, flush 1144/22100 × 19 = 98.35 %, straight
/// 768/22100 × 28 = 97.30 %, pair 3796/22100 × 5.5 = 94.47 %, black and red exactly 50 % × 2 = 100 % — the client's own figure, which
/// the lead kept on 2026-12-27 because the rules are printed in the client. The exhaustive test pins every one of them.
/// </para>
/// </summary>
public static class Paytable
{
    /// <summary>The table rounds are paid by today, written with each settlement. A changed rate is a new version.</summary>
    public const int Version = 1;

    /// <summary>The denominator the rates are written over.</summary>
    public const int Scale = 100;

    private static readonly int[] HundredthsV1 =
    [
        200,  // Red
        200,  // Black
        2_800, // Straight
        550,  // Pair
        1_900, // Flush
        168, 168, 168, 168, // Spade, Club, Diamond, Heart
    ];

    /// <summary>What each entry gives back, in hundredths of the stake, entry 0 first. An older <paramref name="version"/> is for a round paid by it.</summary>
    public static ReadOnlySpan<int> Hundredths(int version = Version) => version switch
    {
        1 => HundredthsV1,
        _ => throw new ArgumentOutOfRangeException(nameof(version), version, "No such paytable."),
    };

    /// <summary>What a bet on <paramref name="entry"/> gives back, in hundredths of the stake.</summary>
    public static int HundredthsOf(BetEntry entry, int version = Version) => Entries.IsEntry((int)entry)
        ? Hundredths(version)[(int)entry]
        : throw new ArgumentOutOfRangeException(nameof(entry), entry, "Not an entry.");

    /// <summary>The biggest rate of all, in hundredths: the straight's.</summary>
    public static int HighestHundredths => 2_800;

    /// <summary>What a bet on <paramref name="entry"/> gives back on <paramref name="outcome"/>, in hundredths; 0 when it loses.</summary>
    public static int Multiplier(BetEntry entry, Outcome outcome, int version = Version)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return outcome.Wins(entry) ? HundredthsOf(entry, version) : 0;
    }
}

/// <summary>One bet as the settlement reads it: its player, entry and stake in coins.</summary>
public readonly record struct PlacedBet(long PlayerId, BetEntry Entry, long Amount);

/// <summary>A round settled: what each player gets back, and the totals (coins).</summary>
public sealed record Settlement(IReadOnlyDictionary<long, long> ReturnedByPlayer, long Staked, long Paid)
{
    /// <summary>What the house keeps (negative when it pays out more than it took).</summary>
    public long HouseNet => Staked - Paid;
}

/// <summary>Hắc Hồng's money rules: every return is a stake times a rate in hundredths, and never leaves a remainder. Pure.</summary>
public static class RoundRules
{
    /// <summary>What <paramref name="bet"/> gets back on <paramref name="outcome"/>, the stake included; 0 when it loses.</summary>
    public static long ReturnOf(PlacedBet bet, Outcome outcome, int version = Paytable.Version)
    {
        if (bet.Amount < 1 || bet.Amount > BetAdmission.MostPerEntry)
        {
            throw new ArgumentOutOfRangeException(nameof(bet), bet.Amount, "A bet's stake is 1 to the entry's limit.");
        }

        var whole = checked(bet.Amount * Paytable.Multiplier(bet.Entry, outcome, version));
        if (whole % Paytable.Scale != 0)
        {
            // Admission takes multiples of BetAdmission.Step only, so every rate divides out; a remainder here means a stake got in
            // past it and some coin would vanish (CLAUDE.md rule 8).
            throw new InvalidOperationException($"A stake of {bet.Amount} on {bet.Entry} does not divide by {Paytable.Scale}.");
        }

        return whole / Paytable.Scale;
    }

    /// <summary>
    /// The round's settlement: each player's return (every bettor has an entry, 0 when all lost), the stakes and the payout. A round
    /// already paid is settled again by the <paramref name="version"/> its row keeps.
    /// </summary>
    public static Settlement Settle(Outcome outcome, IReadOnlyList<PlacedBet> bets, int version = Paytable.Version)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(bets);
        var returned = new Dictionary<long, long>();
        long staked = 0;
        long paid = 0;
        foreach (var bet in bets)
        {
            var back = ReturnOf(bet, outcome, version);
            staked = checked(staked + bet.Amount);
            paid = checked(paid + back);
            returned[bet.PlayerId] = checked(returned.GetValueOrDefault(bet.PlayerId) + back);
        }

        return new Settlement(returned, staked, paid);
    }

    /// <summary>
    /// The most one player's bets on an entry can get back in a round: the entry's limit at the highest rate. Must stay
    /// JavaScript-safe (CLAUDE.md rule 13; <see cref="MoneyLimits.MaxAbsoluteAmount"/>), which the tests hold.
    /// </summary>
    public static long MostReturnedOnAnEntry =>
        checked(BetAdmission.MostPerEntry * Paytable.HighestHundredths) / Paytable.Scale;
}

/// <summary>Why a bet request was refused.</summary>
public enum BetRefusal
{
    /// <summary>The round no longer takes bets (or the request names another round).</summary>
    BettingClosed = 1,

    /// <summary>The login that sent it has ended, or is not the bettor's.</summary>
    SessionEnded = 2,

    /// <summary>An amount is below <see cref="BetAdmission.LeastStake"/> or not a whole number of <see cref="BetAdmission.Step"/>.</summary>
    BelowMinimum = 3,

    /// <summary>An entry's total (what the player would hold with this request in) is over <see cref="BetAdmission.MostPerEntry"/>.</summary>
    OverLimit = 4,

    /// <summary>Not enough in the main wallet.</summary>
    InsufficientFunds = 5,

    /// <summary>No stake, an entry out of 0..8 or named twice, an amount out of range — the client never sends one.</summary>
    Malformed = 6,
}

/// <summary>One entry and an amount a request adds to it.</summary>
public readonly record struct BetStake(BetEntry Entry, long Amount);

/// <summary>
/// What a request may add (docs/cong/go88/HOP-DONG-HAC-HONG.md §5, the lead's 2026-12-27): every amount at least
/// <see cref="LeastStake"/> — the client's smallest chip (assets/subgames/hachong/scripts/T120/HHConfig.ts:11) — and a whole number
/// of them, so every rate of <see cref="Paytable"/> divides out; a player's total on an entry in a round at most
/// <see cref="MostPerEntry"/>. A request (5002: one entry; 5010: several) is taken or refused whole. Pure: funds and the round's
/// phase are the store's to check.
/// </summary>
public static class BetAdmission
{
    /// <summary>The smallest stake, and the step every stake is a whole number of: the client's smallest chip.</summary>
    public const long LeastStake = 500;

    /// <summary>The step: every chip the client offers is a whole number of these, so a total on an entry always is too.</summary>
    public const long Step = 500;

    public const long MostPerEntry = 100_000_000;

    /// <summary>
    /// Why <paramref name="stakes"/> may not go in on top of what the player already holds on each entry
    /// (<paramref name="holding"/>, nine entries by number), or null when they may.
    /// </summary>
    public static BetRefusal? Check(IReadOnlyList<BetStake> stakes, IReadOnlyList<long> holding)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        ArgumentNullException.ThrowIfNull(holding);
        if (holding.Count != Entries.Count)
        {
            throw new ArgumentException("What the player holds on each of the nine entries.", nameof(holding));
        }

        if (stakes.Count == 0 || stakes.Count > Entries.Count
            || stakes.Any(stake => !Entries.IsEntry((int)stake.Entry) || stake.Amount < 1 || stake.Amount > MostPerEntry)
            || stakes.Select(stake => stake.Entry).Distinct().Count() != stakes.Count)
        {
            return BetRefusal.Malformed;
        }

        if (stakes.Any(stake => stake.Amount < LeastStake || stake.Amount % Step != 0))
        {
            return BetRefusal.BelowMinimum;
        }

        if (stakes.Any(stake => holding[(int)stake.Entry] + stake.Amount > MostPerEntry))
        {
            return BetRefusal.OverLimit;
        }

        return null;
    }
}

/// <summary>
/// The admin's "auto thua" (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2; docs/TINH-NANG-CHO-PHEP.md): of the
/// <see cref="Outcome.HandCount"/> hands a fair round may deal, the ones the house keeps most on, one of them drawn evenly — so a
/// round with no bets on some entries does not always deal the same cards. Pure: the draw comes from the source handed in.
/// </summary>
public static class AutoLose
{
    /// <summary>
    /// Whether this round is forced to lose, given the standing percentage and a uniform roll in [0, 100): percent ≤ 0 never strikes
    /// (off), ≥ 100 always; otherwise when roll &lt; percent. The caller draws the roll from a cryptographic source (CLAUDE.md rule 15).
    /// </summary>
    public static bool Strikes(int percent, int roll) => percent > 0 && (percent >= 100 || roll < percent);

    /// <summary>The hands with the most house net on <paramref name="bets"/>, in <see cref="Outcome.Hands"/>' order.</summary>
    public static IReadOnlyList<Outcome> Worst(IReadOnlyList<PlacedBet> bets)
    {
        ArgumentNullException.ThrowIfNull(bets);

        // The payout is linear in the stakes, so an entry's total and its rate are all the house net needs.
        var payoutOnEntry = new long[Entries.Count];
        foreach (var bet in bets)
        {
            if (!Entries.IsEntry((int)bet.Entry))
            {
                throw new ArgumentOutOfRangeException(nameof(bets), bet.Entry, "Not an entry.");
            }

            payoutOnEntry[(int)bet.Entry] = checked(payoutOnEntry[(int)bet.Entry]
                + (bet.Amount * Paytable.HundredthsOf(bet.Entry) / Paytable.Scale));
        }

        var worst = new List<Outcome>();
        var least = long.MaxValue;
        foreach (var hand in Outcome.Hands)
        {
            var mask = hand.WinningMask;
            long paid = 0;
            for (var entry = 0; entry < Entries.Count; entry++)
            {
                paid += (mask & (1 << entry)) != 0 ? payoutOnEntry[entry] : 0;
            }

            if (paid < least)
            {
                least = paid;
                worst.Clear();
            }

            if (paid == least)
            {
                worst.Add(hand);
            }
        }

        return worst;
    }

    /// <summary>
    /// One of <see cref="Worst(IReadOnlyList{PlacedBet})"/>, drawn evenly, its cards in an order drawn evenly too — the stored hands
    /// are sorted, and a round that always dealt them in order would read as rigged.
    /// </summary>
    public static Outcome Worst(IReadOnlyList<PlacedBet> bets, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var worst = Worst(bets);
        var cards = worst[random.NextBelow(worst.Count)].Cards.ToArray();
        for (var at = cards.Length - 1; at > 0; at--)
        {
            var pick = random.NextBelow(at + 1);
            (cards[at], cards[pick]) = (cards[pick], cards[at]);
        }

        return Outcome.Of(cards);
    }
}

/// <summary>
/// A round's rhythm from its open, <c>5005</c> (docs/cong/go88/HOP-DONG-HAC-HONG.md §4; the lead's, 2026-12-27): bets until
/// <see cref="Closes"/> (the client stops itself <c>tFD</c> = 3 s before the countdown runs out), the result and <c>5006</c> at
/// <see cref="Settles"/> (the client's betting countdown, <c>tFB</c> = 15 s), the next round at <see cref="Ends"/>, later by
/// <see cref="JackpotExtra"/> after a pop (the jackpot's show). <c>5022</c> goes out <see cref="ClearsBefore"/> before the next open,
/// so the dealer sweeps the cards away.
/// </summary>
public sealed record RoundSchedule
{
    /// <summary>The game's: close at 12 s, settle at 15 s, next round at 30 s; a pop adds 5 s; the sweep 3 s before the next open.</summary>
    public static RoundSchedule Game { get; } = new(
        TimeSpan.FromSeconds(12),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(3));

    public RoundSchedule(TimeSpan closes, TimeSpan settles, TimeSpan ends, TimeSpan jackpotExtra, TimeSpan clearsBefore)
    {
        if (closes <= TimeSpan.Zero || settles <= closes || ends <= settles || jackpotExtra < TimeSpan.Zero
            || clearsBefore <= TimeSpan.Zero || clearsBefore >= ends - settles)
        {
            throw new ArgumentException(
                $"A round closes after it opens, settles after it closes, ends after it settles, and sweeps between the two: {closes}, {settles}, {ends}, {jackpotExtra}, {clearsBefore}.");
        }

        (Closes, Settles, Ends, JackpotExtra, ClearsBefore) = (closes, settles, ends, jackpotExtra, clearsBefore);
    }

    /// <summary>From the open to the close: how long bets are taken.</summary>
    public TimeSpan Closes { get; }

    /// <summary>From the open to the settlement and the result on the wire: the client's countdown (<c>tFB</c>).</summary>
    public TimeSpan Settles { get; }

    /// <summary>From the open to the next round's.</summary>
    public TimeSpan Ends { get; }

    /// <summary>What a pop adds to the round.</summary>
    public TimeSpan JackpotExtra { get; }

    /// <summary>How long before the next open the dealer is told to sweep the cards (<c>5022</c>).</summary>
    public TimeSpan ClearsBefore { get; }

    /// <summary>What the client is told its countdown lasts (<c>tFB</c>).</summary>
    public TimeSpan Betting => Settles;

    /// <summary>What the client is told it stops betting by (<c>tFD</c>): the gap between the close and the settlement.</summary>
    public TimeSpan Denies => Settles - Closes;

    /// <summary>From the result to the next round: the reveal and the show.</summary>
    public TimeSpan Shows => Ends - Settles;
}
