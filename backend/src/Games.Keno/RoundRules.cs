using Platform.Core.Ledger;

namespace Games.Keno;

/// <summary>One side bet as it was taken: <see cref="BetId"/> orders bets by placement.</summary>
public readonly record struct PlacedBet(long BetId, long PlayerId, int GateId, long Amount);

/// <summary>One ticket as it was bought: its numbers rising (<see cref="TicketNumbers.Normalize"/>), <see cref="TicketId"/> orders tickets by purchase.</summary>
public sealed record PlacedTicket(long TicketId, long PlayerId, int Index, IReadOnlyList<int> Numbers, long Amount);

/// <summary>What one side bet got back: 0 when its gate lost.</summary>
public readonly record struct BetResult(long BetId, long PlayerId, int GateId, long Amount, long Returned);

/// <summary>What one ticket hit and got back: <see cref="Matched"/> are its numbers that fell, rising; a jackpot is paid apart, never in <see cref="Returned"/>.</summary>
public sealed record TicketResult(PlacedTicket Ticket, IReadOnlyList<int> Matched, long Returned, JackpotTier? Jackpot)
{
    public int Hits => Matched.Count;
}

/// <summary>One player's round: everything they staked, gates and tickets, and everything the round gives back.</summary>
public readonly record struct PlayerOutcome(long PlayerId, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <param name="Draw">The ten balls.</param>
/// <param name="WinningGates">Every side gate the draw wins, ascending — whether anyone bet on it or not.</param>
/// <param name="Bets">Every side bet, in placement order.</param>
/// <param name="Tickets">Every ticket, in purchase order.</param>
/// <param name="Players">Every player of the round, by player id.</param>
public sealed record RoundOutcome(
    Draw Draw,
    IReadOnlyList<int> WinningGates,
    IReadOnlyList<BetResult> Bets,
    IReadOnlyList<TicketResult> Tickets,
    IReadOnlyList<PlayerOutcome> Players,
    long TotalStake,
    long TotalReturned)
{
    /// <summary>What the house keeps: negative when the round pays out more than it took.</summary>
    public long HouseNet => TotalStake - TotalReturned;
}

/// <summary>A ticket's numbers as the rules allow them: 2 to 8 different balls.</summary>
public static class TicketNumbers
{
    /// <summary>The numbers rising, or none when they are not a ticket's: fewer than 2, more than 8, a repeat, a number that is not a ball.</summary>
    public static IReadOnlyList<int>? Normalize(IEnumerable<int> numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        int[] rising = [.. numbers.Order()];
        return TicketPaytable.IsTicketSize(rising.Length) && rising.All(Balls.IsBall) && rising.Distinct().Count() == rising.Length
            ? rising
            : null;
    }

    /// <summary>Of <paramref name="numbers"/>, those the draw holds, rising.</summary>
    public static IReadOnlyList<int> Matched(IReadOnlyList<int> numbers, Draw draw)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        ArgumentNullException.ThrowIfNull(draw);
        return [.. numbers.Where(draw.Contains).Order()];
    }
}

/// <summary>
/// Settles a round against the house. Every bet and every ticket stands alone — no balancing, no rake: a winning side bet gets back
/// stake × N, a ticket stake × its line's multiple, the stake included both times; the rest nothing. The multiples are hundredths and every
/// stake a whole number of chips, so every return is a whole number of coins — asserted, never rounded (CLAUDE.md rule 8). The house's
/// share is <c>Σ stake − Σ returned</c>, so the round balances to the coin. Pure and deterministic.
/// </summary>
public static class RoundRules
{
    /// <summary>The smallest chip, and what every stake is a whole number of (the wire's <c>rob</c> and <c>ron</c> are written in thousands).</summary>
    public const long StakeUnit = 1_000;

    /// <summary>The least a ticket may cost: the smallest step of the ticket panel ("+10K", the owner's table).</summary>
    public const long LeastTicket = 10_000;

    /// <param name="bets">In placement order (ascending <see cref="PlacedBet.BetId"/>).</param>
    /// <param name="tickets">In purchase order (ascending <see cref="PlacedTicket.TicketId"/>).</param>
    public static RoundOutcome Settle(Draw draw, IReadOnlyList<PlacedBet> bets, IReadOnlyList<PlacedTicket> tickets)
    {
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(tickets);
        var winning = Gates.Winning(draw);
        var wins = winning.ToHashSet();
        var players = new SortedDictionary<long, (long Stake, long Returned)>();
        long totalStake = 0;
        long totalReturned = 0;

        var betResults = new List<BetResult>(bets.Count);
        var previousBet = long.MinValue;
        foreach (var bet in bets)
        {
            if (bet.BetId <= previousBet)
            {
                throw new ArgumentException("Bets must be in placement order, each id once.", nameof(bets));
            }

            previousBet = bet.BetId;
            Whole(bet.Amount, $"Bet {bet.BetId}", nameof(bets));
            // Of asks first: a bet on a gate that does not exist is a bug in the caller, not a loss.
            var gate = Gates.Of(bet.GateId);
            var returned = wins.Contains(bet.GateId) ? Times(bet.Amount, Paytable.ReturnHundredths(gate)) : 0;
            betResults.Add(new BetResult(bet.BetId, bet.PlayerId, bet.GateId, bet.Amount, returned));
            Add(bet.PlayerId, bet.Amount, returned);
        }

        var ticketResults = new List<TicketResult>(tickets.Count);
        var previousTicket = long.MinValue;
        foreach (var ticket in tickets)
        {
            if (ticket.TicketId <= previousTicket)
            {
                throw new ArgumentException("Tickets must be in purchase order, each id once.", nameof(tickets));
            }

            previousTicket = ticket.TicketId;
            Whole(ticket.Amount, $"Ticket {ticket.TicketId}", nameof(tickets));
            if (TicketNumbers.Normalize(ticket.Numbers) is not { } numbers || !numbers.SequenceEqual(ticket.Numbers))
            {
                throw new ArgumentException($"Ticket {ticket.TicketId} does not hold 2 to 8 different balls, rising.", nameof(tickets));
            }

            var matched = TicketNumbers.Matched(numbers, draw);
            var returned = Times(ticket.Amount, TicketPaytable.ReturnHundredths(numbers.Count, matched.Count));
            ticketResults.Add(new TicketResult(ticket, matched, returned, TicketPaytable.JackpotOf(numbers.Count, matched.Count)));
            Add(ticket.PlayerId, ticket.Amount, returned);
        }

        // Every sum travels to the ledger and to a JavaScript client: keep them all exactly representable.
        if (totalStake > MoneyLimits.MaxAbsoluteAmount || totalReturned > MoneyLimits.MaxAbsoluteAmount)
        {
            throw new ArgumentException("The round's stakes or returns exceed the JavaScript-safe range.", nameof(bets));
        }

        return new RoundOutcome(
            draw,
            winning,
            betResults,
            ticketResults,
            [.. players.Select(pair => new PlayerOutcome(pair.Key, pair.Value.Stake, pair.Value.Returned))],
            totalStake,
            totalReturned);

        void Add(long playerId, long stake, long returned)
        {
            players.TryGetValue(playerId, out var player);
            players[playerId] = (checked(player.Stake + stake), checked(player.Returned + returned));
            totalStake = checked(totalStake + stake);
            totalReturned = checked(totalReturned + returned);
        }
    }

    /// <summary><paramref name="amount"/> × <paramref name="hundredths"/> / 100, which must come out whole.</summary>
    public static long Times(long amount, int hundredths)
    {
        var product = checked(amount * hundredths);
        if (product % 100 != 0)
        {
            throw new ArgumentException($"{amount} × {hundredths}/100 is not a whole number of coins.", nameof(amount));
        }

        return product / 100;
    }

    private static void Whole(long amount, string what, string parameter)
    {
        if (amount is < 1 or > MoneyLimits.MaxAbsoluteAmount || amount % StakeUnit != 0)
        {
            throw new ArgumentException($"{what} has an amount that is not a whole number of chips: {amount}.", parameter);
        }
    }
}
