using Platform.Core.Ledger;

namespace Games.LongTu;

/// <summary>
/// The wire's cell ids (contract §1) 🔴: the client only sends a bet whose <c>eid</c> names the turn it is on —
/// <c>⌊eid / 1000⌋ == currentTurn + 1</c> (T595/LongTuController.ts:827-840) — and ignores the tap altogether on a cell whose
/// <c>eid</c> is <see cref="ClosedEid"/>. So an <c>eid</c> is <c>(turn + 1) × <see cref="TurnFactor"/> + 1</c> for blue, <c>+ 2</c> for red:
/// 1001/1002, 2001/2002, 3001/3002.
/// </summary>
public static class Cells
{
    /// <summary>What the turn is multiplied by in an <c>eid</c>: the client divides by it.</summary>
    public const int TurnFactor = 1000;

    /// <summary>The <c>eid</c> of a cell that takes no bets: the client hides the quote and drops the tap.</summary>
    public const int ClosedEid = -1;

    /// <summary>How many cells a round has: a blue and a red one each betting turn.</summary>
    public const int Count = RoundRules.Turns * 2;

    /// <summary>The <c>eid</c> of <paramref name="side"/>'s cell at betting turn <paramref name="turn"/> (0, 1, 2).</summary>
    public static int EidOf(int turn, BetSide side)
    {
        if (turn is < 0 or >= RoundRules.Turns)
        {
            throw new ArgumentOutOfRangeException(nameof(turn), turn, $"A betting turn is 0..{RoundRules.Turns - 1}.");
        }

        return ((turn + 1) * TurnFactor) + (side == BetSide.Blue ? 1 : 2);
    }

    /// <summary>
    /// The turn and side <paramref name="eid"/> names, or false when it names no cell of a round — <see cref="ClosedEid"/> included, so a
    /// client that taps a closed cell anyway is refused rather than taken for another cell.
    /// </summary>
    public static bool TryRead(int eid, out int turn, out BetSide side)
    {
        turn = (eid / TurnFactor) - 1;
        var tail = eid % TurnFactor;
        side = tail == 2 ? BetSide.Red : BetSide.Blue;
        return eid > 0 && turn is >= 0 and < RoundRules.Turns && tail is 1 or 2;
    }
}

/// <summary>
/// What a bet comes back as, the stake included (contract §2, §8.1): the cell's quote is the house's price for the board at that turn
/// (<see cref="Odds"/>), so a winning stake gets <c>stake × quote</c> and a losing one nothing. A DRAW gives every stake back, both sides'
/// alike — that is what holds the return at <see cref="Odds.RtpPercent"/> % for every way of playing (contract §2). There is no rake: the
/// house's margin is inside the quote.
/// </summary>
public static class Paytable
{
    /// <summary>
    /// What <paramref name="amount"/> on <paramref name="side"/>, taken at <paramref name="oddsHundredths"/>, gets back when the round ends
    /// in <paramref name="outcome"/>. A stake is a whole number of <see cref="BetAdmission.Step"/> (500), so it is a whole number of
    /// hundreds: the division is exact, nothing is rounded and nothing is left over (CLAUDE.md rule 8).
    /// </summary>
    public static long ReturnOf(BetSide side, long amount, int oddsHundredths, RoundOutcome outcome)
    {
        if (amount < 0 || amount % BetAdmission.Step != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "A stake is a whole number of steps.");
        }

        if (oddsHundredths <= Odds.Closed || oddsHundredths > Odds.MaxHundredths)
        {
            // A closed cell never holds a bet: the admission refuses one and the reconciliation re-checks. Reaching here means a bet was
            // written against a price that was never published, and there is no honest payout for it — so it is loud (CLAUDE.md rule 10).
            throw new ArgumentOutOfRangeException(
                nameof(oddsHundredths), oddsHundredths, $"A bet's quote is 1..{Odds.MaxHundredths} hundredths; the cell was closed.");
        }

        if (!Enum.IsDefined(outcome))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "Not an outcome.");
        }

        if (outcome == RoundOutcome.Draw)
        {
            return amount;
        }

        var won = outcome == RoundOutcome.Blue ? side == BetSide.Blue : side == BetSide.Red;
        return won ? checked(amount * oddsHundredths) / 100 : 0;
    }
}

/// <summary>One bet as the settlement reads it: its player, the cell it went on and its stake in coins.</summary>
/// <param name="PlayerId">Whose it is.</param>
/// <param name="Turn">The betting turn whose cell it went on, 0..2.</param>
/// <param name="Side">The side it backs.</param>
/// <param name="Amount">The stake, in coins.</param>
public readonly record struct PlacedBet(long PlayerId, int Turn, BetSide Side, long Amount);

/// <summary>A round settled: what each player gets back, and the totals (coins). A draw's refunds are part of what is paid.</summary>
public sealed record Settlement(IReadOnlyDictionary<long, long> ReturnedByPlayer, long Staked, long Paid)
{
    /// <summary>What the house keeps (negative when it pays out more than it took; exactly 0 on a draw).</summary>
    public long HouseNet => Staked - Paid;
}

/// <summary>
/// Long Tu's money rules: every return is a stake times the cell's published quote, exact (contract §2). Pure — the quotes come from the
/// round, which fixed them when it opened, so a lever that swaps the last cards does not move them.
/// </summary>
public static class RoundRules
{
    /// <summary>
    /// How many betting turns a round has (contract §1): three. Turn <c>k</c> turns over card <c>k</c> of each side and then takes bets; the
    /// fourth card of each side is turned over at the result and has no cell.
    /// </summary>
    public const int Turns = 3;

    /// <summary>What <paramref name="bet"/> gets back when the round ends in <paramref name="outcome"/>, priced at <paramref name="quotes"/>.</summary>
    public static long ReturnOf(PlacedBet bet, RoundOutcome outcome, IReadOnlyList<TurnOdds> quotes)
    {
        ArgumentNullException.ThrowIfNull(quotes);
        if (quotes.Count != Turns)
        {
            throw new ArgumentException($"A round is quoted {Turns} turns.", nameof(quotes));
        }

        if (bet.Turn is < 0 or >= Turns)
        {
            throw new ArgumentOutOfRangeException(nameof(bet), bet.Turn, $"A betting turn is 0..{Turns - 1}.");
        }

        if (bet.Amount < 1 || bet.Amount > BetAdmission.MostPerCell)
        {
            throw new ArgumentOutOfRangeException(nameof(bet), bet.Amount, "A bet's stake is 1 to the cell's limit.");
        }

        return Paytable.ReturnOf(bet.Side, bet.Amount, quotes[bet.Turn].Of(bet.Side), outcome);
    }

    /// <summary>
    /// The round's settlement: each player's return (every bettor has an entry, 0 when all their bets lost), the stakes and the payout.
    /// </summary>
    public static Settlement Settle(RoundOutcome outcome, IReadOnlyList<PlacedBet> bets, IReadOnlyList<TurnOdds> quotes)
    {
        ArgumentNullException.ThrowIfNull(bets);

        var returned = new Dictionary<long, long>();
        long staked = 0;
        long paid = 0;
        foreach (var bet in bets)
        {
            var back = ReturnOf(bet, outcome, quotes);
            staked = checked(staked + bet.Amount);
            paid = checked(paid + back);
            returned[bet.PlayerId] = checked(returned.GetValueOrDefault(bet.PlayerId) + back);
        }

        return new Settlement(returned, staked, paid);
    }

    /// <summary>
    /// What the house pays out of a round that ends in <paramref name="outcome"/> — the whole payout, refunds included. Used to weigh the
    /// levers' candidates (<see cref="AutoLose"/>): the payout is linear in the stakes, so nothing but the totals matters.
    /// </summary>
    public static long PaidOn(RoundOutcome outcome, IReadOnlyList<PlacedBet> bets, IReadOnlyList<TurnOdds> quotes) =>
        Settle(outcome, bets, quotes).Paid;

    /// <summary>
    /// The most one player gets back in a round: only one side wins, so their three cells of that side, each at the limit and the highest
    /// quote — 3 × 100,000,000 × 100 = 30,000,000,000. (A draw gives back all six stakes, 600,000,000: far less.) Must stay JavaScript-safe
    /// (CLAUDE.md rule 13; <see cref="MoneyLimits.MaxAbsoluteAmount"/>), which the tests hold.
    /// </summary>
    public static long MostReturnedInARound => checked(Turns * BetAdmission.MostPerCell * Odds.MaxHundredths) / 100;
}

/// <summary>Why a bet request was refused.</summary>
public enum BetRefusal
{
    /// <summary>The round no longer takes bets on that turn (or the request names another round or another turn).</summary>
    BettingClosed = 1,

    /// <summary>The login that sent it has ended, or is not the bettor's.</summary>
    SessionEnded = 2,

    /// <summary>The amount is below <see cref="BetAdmission.LeastStake"/>.</summary>
    BelowMinimum = 3,

    /// <summary>The cell's total (what the player would hold with this request in) is over <see cref="BetAdmission.MostPerCell"/>.</summary>
    OverLimit = 4,

    /// <summary>Not enough in the main wallet.</summary>
    InsufficientFunds = 5,

    /// <summary>
    /// No cell of this round (<see cref="Cells.TryRead"/>), or an amount out of range or not a whole number of
    /// <see cref="BetAdmission.Step"/> — the client's chips never send one.
    /// </summary>
    Malformed = 6,

    /// <summary>
    /// The cell takes no bets: its side cannot win, or its quote came out at <see cref="Odds.LeastHundredths"/> or less (contract §2). The
    /// client is sent <see cref="Cells.ClosedEid"/> for it and drops the tap, so only a hand-made frame gets this.
    /// </summary>
    CellClosed = 7,
}

/// <summary>
/// What a request may add (contract §1, §16 Q3): at least <see cref="LeastStake"/> and a whole number of <see cref="Step"/> — the client's
/// chips, 500..10M (T595/LongTuController.ts:177), so × a quote in hundredths is always whole — and a player's total on ONE cell in a round
/// at most <see cref="MostPerCell"/>. A request (<c>15002</c>) names one cell and is taken or refused whole. Pure: the funds, the round's
/// phase and the login are the store's to check.
/// </summary>
public static class BetAdmission
{
    /// <summary>The smallest stake: the client's smallest chip.</summary>
    public const long LeastStake = 500;

    /// <summary>What every stake is a whole number of: the client's smallest chip, so a win pays out whole coins.</summary>
    public const long Step = 500;

    /// <summary>The most one player may hold on one cell in one round (six cells ⇒ 600,000,000 a round).</summary>
    public const long MostPerCell = 100_000_000;

    /// <summary>
    /// Why <paramref name="amount"/> may not go on <paramref name="side"/>'s cell of turn <paramref name="turn"/> on top of the
    /// <paramref name="holding"/> the player already has there, priced at <paramref name="quote"/> — or null when it may.
    /// </summary>
    public static BetRefusal? Check(int turn, BetSide side, long amount, long holding, TurnOdds quote)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(holding);
        if (turn is < 0 or >= RoundRules.Turns || !Enum.IsDefined(side) || amount < 1 || amount > MostPerCell)
        {
            return BetRefusal.Malformed;
        }

        if (!quote.Takes(side))
        {
            return BetRefusal.CellClosed;
        }

        if (amount < LeastStake)
        {
            return BetRefusal.BelowMinimum;
        }

        if (amount % Step != 0)
        {
            return BetRefusal.Malformed;
        }

        return checked(holding + amount) > MostPerCell ? BetRefusal.OverLimit : null;
    }
}

/// <summary>
/// The admin's "auto thua" (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2; docs/TINH-NANG-CHO-PHEP.md; contract §8.3): of the outcomes the round can
/// still be MADE to end in — only the last card of each side may be swapped, so not every outcome is reachable — the ones the house keeps
/// most on, one of them drawn evenly, so a round with no bets does not always end the same way. A draw counts: it refunds every stake, so
/// the house keeps nothing but pays nothing either, which often beats paying a winner. Pure: the draw comes from the source handed in.
/// </summary>
public static class AutoLose
{
    /// <summary>
    /// Whether this round is forced to lose, given the standing percentage and a uniform roll in [0, 100): percent ≤ 0 never strikes (off),
    /// ≥ 100 always; otherwise when roll &lt; percent. The caller draws the roll from a cryptographic source (CLAUDE.md rule 15).
    /// </summary>
    public static bool Strikes(int percent, int roll) => percent > 0 && (percent >= 100 || roll < percent);

    /// <summary>
    /// The <paramref name="reachable"/> outcomes the house keeps most on, in the order they were handed in. Keeping most is paying least:
    /// the stakes are the same whichever way the round ends.
    /// </summary>
    public static IReadOnlyList<RoundOutcome> Worst(
        IReadOnlyList<PlacedBet> bets, IReadOnlyList<TurnOdds> quotes, IReadOnlyList<RoundOutcome> reachable)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(reachable);
        if (reachable.Count == 0)
        {
            throw new ArgumentException("A round always ends some way: at least one outcome is reachable.", nameof(reachable));
        }

        var worst = new List<RoundOutcome>();
        var least = long.MaxValue;
        foreach (var outcome in reachable)
        {
            var paid = RoundRules.PaidOn(outcome, bets, quotes);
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

    /// <summary>One of <see cref="Worst(IReadOnlyList{PlacedBet}, IReadOnlyList{TurnOdds}, IReadOnlyList{RoundOutcome})"/>, drawn evenly.</summary>
    public static RoundOutcome Worst(
        IReadOnlyList<PlacedBet> bets, IReadOnlyList<TurnOdds> quotes, IReadOnlyList<RoundOutcome> reachable, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var worst = Worst(bets, quotes, reachable);
        return worst[random.NextBelow(worst.Count)];
    }
}

/// <summary>
/// A round's rhythm from its open, <c>15005</c> (contract §4; no client defaults to copy — the client reads the whole schedule off the
/// wire): <see cref="RoundRules.Turns"/> betting turns of <see cref="Turn"/> each (the wire's <c>tFB</c> is all three together, which the
/// client divides itself, T595/LongTuController.ts:307), the settlement and <c>15006</c> at <see cref="Settles"/>, the result shown for
/// <see cref="Shows"/>, <c>15022</c> for <see cref="Waits"/>, and the next round at <see cref="Ends"/>.
/// </summary>
public sealed record RoundSchedule
{
    /// <summary>The game's (the lead's, 2026-12-27): 15 s a turn with the last 2 s denied, 10 s of result, 5 s of wait — a round of 60 s.</summary>
    public static RoundSchedule Game { get; } = new(
        TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(5));

    public RoundSchedule(TimeSpan turn, TimeSpan denies, TimeSpan shows, TimeSpan waits)
    {
        if (turn <= TimeSpan.Zero || denies <= TimeSpan.Zero || denies >= turn || shows <= TimeSpan.Zero || waits <= TimeSpan.Zero)
        {
            throw new ArgumentException(
                $"A turn lasts longer than its denied tail, and the result and the wait both last: {turn}, {denies}, {shows}, {waits}.");
        }

        (Turn, Denies, Shows, Waits) = (turn, denies, shows, waits);
    }

    /// <summary>How long one betting turn lasts, the card it turns over included.</summary>
    public TimeSpan Turn { get; }

    /// <summary>The tail of each turn that takes no bets (the wire's <c>tFD</c>): the client stops itself there too.</summary>
    public TimeSpan Denies { get; }

    /// <summary>From the result on the wire to <c>15022</c>: the client's last-cards show.</summary>
    public TimeSpan Shows { get; }

    /// <summary>From <c>15022</c> to the next round's open (the wire's <c>tfS</c>).</summary>
    public TimeSpan Waits { get; }

    /// <summary>All three betting turns together: the wire's <c>tFB</c>, which the client divides by three.</summary>
    public TimeSpan Betting => Turn * RoundRules.Turns;

    /// <summary>From the open to the last bet taken: the end of the last turn, less its denied tail.</summary>
    public TimeSpan Closes => ClosesTurn(RoundRules.Turns - 1);

    /// <summary>From the open to the settlement and the result on the wire.</summary>
    public TimeSpan Settles => Betting;

    /// <summary>From the open to the next round's.</summary>
    public TimeSpan Ends => Settles + Shows + Waits;

    /// <summary>From the open to the moment turn <paramref name="turn"/> starts and its card is turned over.</summary>
    public TimeSpan OpensTurn(int turn) => turn is >= 0 and < RoundRules.Turns
        ? Turn * turn
        : throw new ArgumentOutOfRangeException(nameof(turn), turn, $"A betting turn is 0..{RoundRules.Turns - 1}.");

    /// <summary>From the open to the last bet taken on turn <paramref name="turn"/>.</summary>
    public TimeSpan ClosesTurn(int turn) => OpensTurn(turn) + Turn - Denies;

    /// <summary>
    /// Which betting turn is running <paramref name="since"/> after the open, or null once they are all over. The store decides with the
    /// database's clock; this is the arithmetic.
    /// </summary>
    public int? TurnAt(TimeSpan since)
    {
        if (since < TimeSpan.Zero || since >= Betting)
        {
            return null;
        }

        return (int)(since.Ticks / Turn.Ticks);
    }
}
