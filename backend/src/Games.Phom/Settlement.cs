using System.Collections.Immutable;
using Platform.Core.Ledger;

namespace Games.Phom;

/// <summary>
/// Why a seat owes or receives stakes; every line of a settlement carries one, so a screen or an audit can show a seat's
/// sum by its parts. 1 to 6 are what a seat owes the winner at the end of the round; 7 and 8 are eat money, owed whoever
/// wins; 9 is what the winner collects.
/// </summary>
public enum SettlementReason
{
    /// <summary>"Nhì": one stake to the winner.</summary>
    Second = 1,

    /// <summary>"Ba": two stakes.</summary>
    Third = 2,

    /// <summary>"Bét": three stakes.</summary>
    Last = 3,

    /// <summary>"Móm": four stakes, wherever the seat comes.</summary>
    NoMeld = 4,

    /// <summary>A seat declared ("ù", "ù khan"): every other seat pays it <see cref="Round.WinStakes"/>.</summary>
    LostToWin = 5,

    /// <summary>"Đền làng": the seat pays the whole table's share of the win, <see cref="Round.WinStakes"/> for each other seat.</summary>
    CoversTable = 6,

    /// <summary>Cards of the seat were eaten: one line for all of them, their prices added up.</summary>
    EatPaid = 7,

    /// <summary>The seat ate: one line for all its eats.</summary>
    EatReceived = 8,

    /// <summary>The winner: what the end-of-round bills (reasons 1 to 6) add up to — what the rake is taken from.</summary>
    Collected = 9,
}

/// <summary>One line of what a seat owes or of what it receives. Every number of a line is above zero.</summary>
/// <param name="Count">How many of the thing the reason names: eats, bills collected, seats covered for; 1 for a place.</param>
/// <param name="Stakes">What the line is worth, in stakes.</param>
/// <param name="Amount"><paramref name="Stakes"/> times the stake.</param>
public readonly record struct SettlementLine(SettlementReason Reason, int Count, int Stakes, long Amount);

/// <summary>
/// What a finished round does to ONE seat, by its parts. A net may be of either sign whoever the seat is: a seat that ate
/// may end above zero while it lost, the winner whose cards were eaten may end below it.
/// <para>
/// THE GUARD AT THE HOLD is here: a seat that owes more than <see cref="Settlement.MaximumOwedInStakes"/> cannot be built,
/// as a round that does not balance cannot (<see cref="RoundSettlement"/>). What the server held at the deal would not
/// cover it, so it stops here, before any money moves. It cannot fire while that maximum is the maximum (the argument at
/// <see cref="Settlement.MaximumOwedInStakes"/>); it is there for the day a rule changes and the argument was not made again.
/// </para>
/// </summary>
public sealed record SeatSettlement
{
    /// <param name="owes">What the seat pays other seats: its end-of-round line, then its eat line.</param>
    /// <param name="receives">What other seats pay it: for the winner what it collects, then its eat line.</param>
    /// <param name="rakePaid">The house's part of what the seat collects: the round's rake for the winner, 0 for any other seat.</param>
    /// <param name="players">The seats of the round: the most a seat may owe depends on how many it may cover for.</param>
    public SeatSettlement(int seat, ImmutableArray<SettlementLine> owes, ImmutableArray<SettlementLine> receives, long rakePaid, int players)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rakePaid);
        Seat = seat;
        Owes = owes;
        Receives = receives;
        RakePaid = rakePaid;
        if (OwedInStakes > Settlement.MaximumOwedInStakes(players))
        {
            throw new InvalidOperationException(
                $"Seat {seat} owes {OwedInStakes} stakes: above the maximum loss of {Settlement.MaximumOwedInStakes(players)} stakes of a round of {players} seats.");
        }

        Net = checked(AmountOf(receives) - AmountOf(owes) - rakePaid);
    }

    public int Seat { get; }

    public ImmutableArray<SettlementLine> Owes { get; }

    public ImmutableArray<SettlementLine> Receives { get; }

    public long RakePaid { get; }

    /// <summary>What the seat's balance changes by: everything it receives, less everything it owes, less the rake it paid.</summary>
    public long Net { get; }

    /// <summary>Everything the seat owes, in stakes: what the hold taken at the deal has to cover.</summary>
    public int OwedInStakes => Owes.Sum(line => line.Stakes);

    private static long AmountOf(ImmutableArray<SettlementLine> lines)
    {
        long amount = 0;
        foreach (var line in lines)
        {
            amount = checked(amount + line.Amount);
        }

        return amount;
    }
}

/// <summary>
/// The money of a finished round: one net a seat, of either sign, and the rake. Nothing moves before it — an eat is owed
/// when it is made and paid here. <c>Σ Seats.Net + Rake = 0</c> to the coin: a settlement that does not balance cannot be
/// built.
/// </summary>
public sealed record RoundSettlement
{
    /// <param name="collected">What the end-of-round bills add up to: the base of the rake. Eat money is no part of it.</param>
    /// <param name="rake">The house's part of <paramref name="collected"/>, rounded down.</param>
    public RoundSettlement(int winnerSeat, long stake, int rakeBasisPoints, ImmutableArray<SeatSettlement> seats, ImmutableArray<Eat> eats, long collected, long rake)
    {
        long nets = 0;
        long rakePaid = 0;
        foreach (var seat in seats)
        {
            nets = checked(nets + seat.Net);
            rakePaid = checked(rakePaid + seat.RakePaid);
        }

        if (nets + rake != 0 || rakePaid != rake)
        {
            throw new InvalidOperationException(
                $"The round does not balance: its seats' nets add up to {nets}, they paid {rakePaid} of rake, and the rake is {rake}.");
        }

        WinnerSeat = winnerSeat;
        Stake = stake;
        RakeBasisPoints = rakeBasisPoints;
        Seats = seats;
        Eats = eats;
        Collected = collected;
        Rake = rake;
    }

    public int WinnerSeat { get; }

    public long Stake { get; }

    public int RakeBasisPoints { get; }

    public ImmutableArray<SeatSettlement> Seats { get; }

    public ImmutableArray<Eat> Eats { get; }

    public long Collected { get; }

    public long Rake { get; }
}

/// <summary>
/// The money of a round, in stakes, as decided by the owner on 2026-10-26 (docs/HOP-DONG-PHOM.md §8.3) — the client has
/// no rule sheet:
/// <list type="bullet">
/// <item>a round played out: "Nhì" pays the winner 1, "Ba" 2, "Bét" 3, and a seat that never laid ("móm") 4;</item>
/// <item>a win ("ù", "ù tròn", "ù khan"): every other seat pays the winner <see cref="Round.WinStakes"/> — unless the
///   winner ate three cards of one seat: that seat alone pays the whole table's share ("đền làng");</item>
/// <item>eat money, seat to seat, whoever wins: a card eaten costs its owner <see cref="Round.EatStakes"/>, the card eaten
///   in the eater's laying turn ("cây chốt") <see cref="Round.FinalEatStakes"/>.</item>
/// </list>
/// The rake is taken once, from what the winner collects at the end, rounded down — no rake on eat money, as none on
/// Tiến Lên's chop money. No bill is capped: the server holds <see cref="MaximumLoss"/> at the deal.
/// </summary>
public static class Settlement
{
    /// <summary>The rake the owner decided for the card games: 2% of what the winner collects (as Tiến Lên).</summary>
    public const int DefaultRakeBasisPoints = 200;

    /// <summary>Ratios are integers in basis points (CLAUDE.md rule 8).</summary>
    public const int WholeInBasisPoints = 10_000;

    /// <summary>
    /// The most one seat's cards cost it to ONE eater: a seat eats three cards in a round at the most — each in a meld of
    /// its own, three melds of three in its ten cards, and none once it has laid — and one of them at the most is the
    /// final card, eaten in the laying turn in which the eater then lays.
    /// </summary>
    public const int MostEatenStakesPerEater = (2 * Round.EatStakes) + Round.FinalEatStakes;

    /// <summary>
    /// The most a seat can OWE in a round of <paramref name="players"/> seats, in stakes: every other seat eats three of its
    /// cards, one of them the final card, and it then covers the table for a win, <c>5 × (players − 1)</c> — more than the
    /// four of a seat that never laid. The bound is an argument, not a search: a seat eats at most three cards (one per
    /// meld), never after it laid, and at most one of them final; the winner ate at most three, so one seat at most covers.
    /// MaximumLossTests reaches it exactly at two seats; no random round of RoundPropertyTests goes beyond it.
    /// </summary>
    public static int MaximumOwedInStakes(int players)
    {
        RequirePlayers(players);
        return (players - 1) * (MostEatenStakesPerEater + Round.WinStakes);
    }

    /// <summary>
    /// The most a player can lose in one round at this stake — what the server holds at the deal so that everything a seat
    /// owes is paid. What a seat RECEIVES (eat money) is not counted against it: the hold covers the worst case.
    /// </summary>
    public static long MaximumLoss(long stake, int players)
    {
        RequireStake(stake, players);
        return MaximumOwedInStakes(players) * stake;
    }

    /// <param name="stake">The table's stake.</param>
    /// <param name="rakeBasisPoints">The house's part of what the winner collects, in basis points.</param>
    public static RoundSettlement Settle(RoundOutcome outcome, long stake, int rakeBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var players = outcome.Seats.Length;
        RequireStake(stake, players);
        if (rakeBasisPoints is < 0 or > WholeInBasisPoints)
        {
            throw new ArgumentOutOfRangeException(nameof(rakeBasisPoints), rakeBasisPoints, "The rake is 0 to 10,000 basis points.");
        }

        RequireOutcome(outcome);

        // The end of the round: what each seat owes the winner, and what that adds up to.
        var endLines = new ImmutableArray<SettlementLine>[players];
        var collectedStakes = 0;
        var payers = 0;
        for (var i = 0; i < players; i++)
        {
            endLines[i] = EndLines(outcome, outcome.Seats[i], stake);
            collectedStakes += endLines[i].Sum(line => line.Stakes);
            payers += endLines[i].IsEmpty ? 0 : 1;
        }

        // The rake is taken from this and from nothing else: no eat money is in it.
        var collected = checked(collectedStakes * stake);
        var rake = RakeOf(collected, rakeBasisPoints);

        var seats = ImmutableArray.CreateBuilder<SeatSettlement>(players);
        for (var i = 0; i < players; i++)
        {
            var seat = outcome.Seats[i].Seat;
            var isWinner = seat == outcome.WinnerSeat;
            var owes = WithEatLine(endLines[i], SettlementReason.EatPaid, outcome.Eats.Where(e => e.VictimSeat == seat), stake);
            ImmutableArray<SettlementLine> collects = isWinner && collectedStakes > 0 ? [Line(SettlementReason.Collected, payers, collectedStakes, stake)] : [];
            var receives = WithEatLine(collects, SettlementReason.EatReceived, outcome.Eats.Where(e => e.EaterSeat == seat), stake);

            // Building the seat is where the hold is guarded (SeatSettlement).
            seats.Add(new SeatSettlement(seat, owes, receives, isWinner ? rake : 0, players));
        }

        return new RoundSettlement(outcome.WinnerSeat, stake, rakeBasisPoints, seats.MoveToImmutable(), outcome.Eats, collected, rake);
    }

    /// <summary>⌊<paramref name="collected"/> × <paramref name="basisPoints"/> / 10,000⌋, exact for every JavaScript-safe amount.</summary>
    public static long RakeOf(long collected, int basisPoints) =>
        (long)((Int128)collected * basisPoints / WholeInBasisPoints);

    private static ImmutableArray<SettlementLine> EndLines(RoundOutcome outcome, SeatResult seat, long stake)
    {
        if (seat.Seat == outcome.WinnerSeat)
        {
            return [];
        }

        if (outcome.Ending == RoundEnding.Played)
        {
            return seat.Place switch
            {
                ResultPlace.Second => [Line(SettlementReason.Second, 1, 1, stake)],
                ResultPlace.Third => [Line(SettlementReason.Third, 1, 2, stake)],
                ResultPlace.Last => [Line(SettlementReason.Last, 1, 3, stake)],
                ResultPlace.NoMeld => [Line(SettlementReason.NoMeld, 1, 4, stake)],
                var place => throw new InvalidOperationException($"Seat {seat.Seat} lost a round played out as {place}."),
            };
        }

        var others = outcome.Seats.Length - 1;
        return outcome.CoveringSeat switch
        {
            null => [Line(SettlementReason.LostToWin, 1, Round.WinStakes, stake)],
            var covering when covering == seat.Seat => [Line(SettlementReason.CoversTable, others, others * Round.WinStakes, stake)],
            _ => [],
        };
    }

    private static ImmutableArray<SettlementLine> WithEatLine(ImmutableArray<SettlementLine> lines, SettlementReason reason, IEnumerable<Eat> eats, long stake)
    {
        var count = 0;
        var stakes = 0;
        foreach (var eat in eats)
        {
            count++;
            stakes += eat.PriceInStakes;
        }

        return count == 0 ? lines : lines.Add(Line(reason, count, stakes, stake));
    }

    private static SettlementLine Line(SettlementReason reason, int count, int stakes, long stake) =>
        new(reason, count, stakes, checked(stakes * stake));

    // An outcome is made by the rules alone; these are the facts the money stands on, checked again before any of it moves.
    private static void RequireOutcome(RoundOutcome outcome)
    {
        var seats = outcome.Seats.Select(s => s.Seat).ToHashSet();
        if (seats.Count != outcome.Seats.Length || !seats.Contains(outcome.WinnerSeat))
        {
            throw new InvalidOperationException("The winner is not one seat of the round, or a seat is there twice.");
        }

        if (outcome.CoveringSeat is { } covering && (covering == outcome.WinnerSeat || !seats.Contains(covering) || outcome.Ending != RoundEnding.Win))
        {
            throw new InvalidOperationException($"Seat {covering} cannot cover the table for this round.");
        }

        foreach (var eat in outcome.Eats)
        {
            if (eat.EaterSeat == eat.VictimSeat || !seats.Contains(eat.EaterSeat) || !seats.Contains(eat.VictimSeat)
                || eat.PriceInStakes != (eat.IsFinal ? Round.FinalEatStakes : Round.EatStakes))
            {
                throw new InvalidOperationException($"An eat that is not one of this round: {eat}.");
            }
        }
    }

    private static void RequirePlayers(int players)
    {
        if (players is < Deal.MinimumPlayers or > Deal.MaximumPlayers)
        {
            throw new ArgumentOutOfRangeException(nameof(players), players, $"A round has {Deal.MinimumPlayers} to {Deal.MaximumPlayers} players.");
        }
    }

    private static void RequireStake(long stake, int players)
    {
        RequirePlayers(players);
        if (stake < 1 || stake > MoneyLimits.MaxAbsoluteAmount / (MaximumOwedInStakes(players) * (players - 1)))
        {
            throw new ArgumentOutOfRangeException(
                nameof(stake), stake, $"The stake is at least 1 and small enough for {players - 1} bills of {MaximumOwedInStakes(players)} stakes to stay JavaScript-safe.");
        }
    }
}
