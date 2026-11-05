using Platform.Core.Ledger;

namespace Games.Keno;

/// <summary>One ticket of an order, as the client sends it (<c>bet-number-request</c>, docs/HOP-DONG-KENO.md §3.2): its number in the round, its numbers, its whole price, whether to keep its numbers.</summary>
public sealed record TicketLine(int Index, IReadOnlyList<int> Numbers, long Amount, bool Save);

/// <summary>
/// One <c>bet-number-request</c>: every ticket the client is buying in it, taken or refused WHOLE — the client marks every ticket of a refused
/// command failed (GameState3995.ts:241-263). A ticket is never changed once bought: the client always opens its panel on the NEXT index
/// (GateTicketBox3995.ts:309-327), so an index already bought, asked again, is the same ticket resent (<see cref="TicketVerdict.Replay"/>) or
/// another (<see cref="TicketRefusal.TicketTaken"/>).
/// </summary>
/// <param name="RequestId">Chosen by the host when it arrives: the ledger's key, the same when an unknown outcome is retried.</param>
public sealed record TicketOrder(Guid RequestId, long LoginId, long PlayerId, IReadOnlyList<TicketLine> Lines);

/// <summary>A ticket the player already holds in the round.</summary>
public readonly record struct HeldTicket(int Index, IReadOnlyList<int> Numbers, long Amount);

/// <summary>Why an order was refused.</summary>
public enum TicketRefusal
{
    /// <summary>The round no longer takes tickets.</summary>
    BettingClosed = 1,

    /// <summary>The login that sent it has ended, or is not the buyer's.</summary>
    SessionEnded = 2,

    /// <summary>A ticket costs less than <see cref="RoundRules.LeastTicket"/>.</summary>
    BelowMinimum = 3,

    /// <summary>The tickets of one set of numbers would cost more than the limit (<see cref="GateLimits.Tickets"/>).</summary>
    OverLimit = 4,

    /// <summary>Not enough in the main wallet.</summary>
    InsufficientFunds = 5,

    /// <summary>No ticket, an index below 1 or twice in the order, numbers that are not 2 to 8 different balls, a price that is not a whole number of chips.</summary>
    Malformed = 6,

    /// <summary>The player would hold more than <see cref="TicketAdmission.MostTicketsInARound"/> tickets in the round.</summary>
    TooManyTickets = 7,

    /// <summary>An index of the order is already a different ticket of the player's, or only some of the order's indexes are bought.</summary>
    TicketTaken = 8,
}

/// <summary>What becomes of an order.</summary>
public enum TicketVerdict
{
    /// <summary>Its tickets are bought now.</summary>
    Buy,

    /// <summary>Every ticket of it is already the player's, the same: it was bought before (a resend); nothing to take.</summary>
    Replay,

    /// <summary>Nothing is bought.</summary>
    Refuse,
}

/// <param name="Buying">The tickets to buy, numbers rising: empty unless <see cref="TicketVerdict.Buy"/>.</param>
public sealed record TicketDecision(TicketVerdict Verdict, TicketRefusal? Refusal, IReadOnlyList<TicketLine> Buying)
{
    /// <summary>The money it takes from the player's main account.</summary>
    public long Cost => Buying.Sum(line => line.Amount);
}

/// <summary>
/// Whether an order of tickets is bought — decided inside its ledger transaction, on what it read under its locks: whether the round still
/// takes tickets, whether the login is live and the buyer's, the tickets the player already holds in the round, the player's main balance.
/// Pure: the transaction feeds it and writes what it decides (docs/THIET-KE-KENO.md §4.6).
/// </summary>
public static class TicketAdmission
{
    /// <summary>The most tickets one player holds in a round (the owner's table, 2026-11-05: the rules image says "không giới hạn", the wire would grow without end).</summary>
    public const int MostTicketsInARound = 100;

    private static readonly IReadOnlyList<TicketLine> Nothing = [];

    public static TicketDecision Decide(
        TicketOrder order,
        bool bettingOpen,
        bool loginIsTheBuyers,
        IReadOnlyList<HeldTicket> held,
        long balance,
        GateLimits limits)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(limits);

        // The tickets as the rules have them: numbers rising, each price a whole number of chips.
        var lines = new List<TicketLine>(order.Lines.Count);
        foreach (var line in order.Lines)
        {
            if (line.Index < 1 || line.Amount is < 1 or > MoneyLimits.MaxAbsoluteAmount || line.Amount % RoundRules.StakeUnit != 0
                || TicketNumbers.Normalize(line.Numbers) is not { } numbers)
            {
                return Refused(TicketRefusal.Malformed);
            }

            lines.Add(line with { Numbers = numbers });
        }

        if (lines.Count == 0 || lines.Select(line => line.Index).Distinct().Count() != lines.Count)
        {
            return Refused(TicketRefusal.Malformed);
        }

        // Bought before? All of it the same: a resend, answered as taken. Any of it otherwise: not this order's to buy.
        var holding = held.ToDictionary(ticket => ticket.Index);
        var already = lines.Count(line => holding.ContainsKey(line.Index));
        if (already > 0)
        {
            var same = already == lines.Count && lines.All(line =>
                holding[line.Index].Amount == line.Amount && holding[line.Index].Numbers.SequenceEqual(line.Numbers));
            return same ? new TicketDecision(TicketVerdict.Replay, null, Nothing) : Refused(TicketRefusal.TicketTaken);
        }

        if (!bettingOpen)
        {
            return Refused(TicketRefusal.BettingClosed);
        }

        if (!loginIsTheBuyers)
        {
            return Refused(TicketRefusal.SessionEnded);
        }

        if (lines.Any(line => line.Amount < RoundRules.LeastTicket))
        {
            return Refused(TicketRefusal.BelowMinimum);
        }

        if (held.Count + lines.Count > MostTicketsInARound)
        {
            return Refused(TicketRefusal.TooManyTickets);
        }

        // The limit is on the tickets of one set of numbers, bought before and now (as the client adds them up).
        var bySet = held.Select(ticket => (Key: string.Join(',', ticket.Numbers), ticket.Amount))
            .Concat(lines.Select(line => (Key: string.Join(',', line.Numbers), line.Amount)))
            .GroupBy(entry => entry.Key, entry => entry.Amount);
        if (bySet.Any(set => set.Sum() > limits.Tickets))
        {
            return Refused(TicketRefusal.OverLimit);
        }

        var cost = lines.Sum(line => line.Amount);
        if (balance < cost)
        {
            return Refused(TicketRefusal.InsufficientFunds);
        }

        return new TicketDecision(TicketVerdict.Buy, null, lines);

        static TicketDecision Refused(TicketRefusal refusal) => new(TicketVerdict.Refuse, refusal, Nothing);
    }
}
