using Platform.Core.Ledger;

namespace Games.LoDe;

/// <summary>One ticket as it was sold: its numbers in the order the player picked them, and the price it was sold at.</summary>
public sealed record Ticket(long TicketId, long PlayerId, BetKind Kind, IReadOnlyList<string> Numbers, long UnitStake, Price Price, long Cost);

/// <summary>What one ticket got from a sheet.</summary>
/// <param name="Hits">Its matches ("nháy"): every one of them for a per-match kind; 1 or 0 for a Xiên, Đá or trượt ticket.</param>
/// <param name="NumbersOut">Its numbers that came out ("số về"), in ticket order — for a trượt ticket, the ones that sank it.</param>
/// <param name="Matched">The sheet's numbers its numbers matched, in sheet order: what the client's history highlights.</param>
public sealed record TicketResult(
    long TicketId,
    long PlayerId,
    long Cost,
    int Hits,
    bool Won,
    long Returned,
    IReadOnlyList<string> NumbersOut,
    IReadOnlyList<SheetPosition> Matched);

/// <summary>One player's draw: everything their tickets cost, and everything they got back.</summary>
public readonly record struct PlayerOutcome(long PlayerId, long Cost, long Returned)
{
    public long Net => Returned - Cost;
}

/// <param name="Tickets">Every ticket, in sale order.</param>
/// <param name="Players">Every player of the draw, by player id.</param>
public sealed record DrawOutcome(
    PrizeSheet Sheet,
    IReadOnlyList<TicketResult> Tickets,
    IReadOnlyList<PlayerOutcome> Players,
    long TotalCost,
    long TotalReturned)
{
    /// <summary>What the house keeps: negative when the draw pays out more than its tickets cost.</summary>
    public long HouseNet => TotalCost - TotalReturned;
}

/// <summary>
/// Settles a draw against the house. Every ticket stands alone; a winner gets back ⌊stake × rate × matches⌋ (the rate in
/// ten-thousandths, <see cref="Price.RateScale"/>) — what is cut off stays with the house in the same entry, since the
/// house's share is <c>Σ cost − Σ returned</c> and the draw balances to the coin (CLAUDE.md rule 8). Pure and
/// deterministic: the driver, the reconciler and the history all call it on the stored sheet and get the same answer.
/// </summary>
public static class Settlement
{
    /// <param name="tickets">In sale order (ascending <see cref="Ticket.TicketId"/>, each once).</param>
    public static DrawOutcome Settle(PrizeSheet sheet, IReadOnlyList<Ticket> tickets)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(tickets);
        var results = new List<TicketResult>(tickets.Count);
        var players = new SortedDictionary<long, (long Cost, long Returned)>();
        long totalCost = 0;
        long totalReturned = 0;
        var previousId = long.MinValue;
        foreach (var ticket in tickets)
        {
            if (ticket.TicketId <= previousId)
            {
                throw new ArgumentException("Tickets must be in sale order, each id once.", nameof(tickets));
            }

            previousId = ticket.TicketId;
            var result = SettleOne(sheet, ticket);
            results.Add(result);
            players.TryGetValue(ticket.PlayerId, out var player);
            players[ticket.PlayerId] = (checked(player.Cost + result.Cost), checked(player.Returned + result.Returned));
            totalCost = checked(totalCost + result.Cost);
            totalReturned = checked(totalReturned + result.Returned);
        }

        // Every sum travels to the ledger and to a JavaScript client: keep them all exactly representable.
        if (totalCost > MoneyLimits.MaxAbsoluteAmount || totalReturned > MoneyLimits.MaxAbsoluteAmount)
        {
            throw new ArgumentException("The draw's costs or returns exceed the JavaScript-safe range.", nameof(tickets));
        }

        return new DrawOutcome(
            sheet,
            results,
            [.. players.Select(pair => new PlayerOutcome(pair.Key, pair.Value.Cost, pair.Value.Returned))],
            totalCost,
            totalReturned);
    }

    /// <summary>
    /// One ticket against <paramref name="sheet"/>. A stored ticket that would not be sold today — wrong digits, a repeated
    /// number, a cost that is not its own sum — is corrupt: it throws instead of settling (CLAUDE.md rule 20).
    /// </summary>
    public static TicketResult SettleOne(PrizeSheet sheet, Ticket ticket)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(ticket);
        var layout = sheet.Layout;
        var verdict = TicketAdmission.Decide(ticket.Kind, layout, ticket.Numbers, ticket.UnitStake, ticket.Price, ticket.Cost);
        if (!verdict.IsTaken)
        {
            throw new ArgumentException($"Ticket {ticket.TicketId} is not a valid {ticket.Kind} ticket on a {layout} sheet: {verdict.Refusal}.", nameof(ticket));
        }

        var picked = new HashSet<string>(ticket.Numbers, StringComparer.Ordinal);
        var came = new HashSet<string>(StringComparer.Ordinal);
        var matched = new List<SheetPosition>();
        foreach (var position in sheet.Positions)
        {
            if (BetKinds.FaceOf(ticket.Kind, layout, position) is { } face && picked.Contains(face))
            {
                matched.Add(position);
                came.Add(face);
            }
        }

        var numbersOut = ticket.Numbers.Where(came.Contains).ToList();
        var (won, hits) = BetKinds.MatchOf(ticket.Kind) switch
        {
            TicketMatch.PerMatch => (matched.Count > 0, matched.Count),
            TicketMatch.AllAppear => numbersOut.Count == ticket.Numbers.Count ? (true, 1) : (false, 0),
            TicketMatch.NoneAppear => numbersOut.Count == 0 ? (true, 1) : (false, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(ticket), ticket.Kind, "Not a bet kind of Lô Đề."),
        };

        return new TicketResult(ticket.TicketId, ticket.PlayerId, ticket.Cost, hits, won, Returned(ticket, hits), numbersOut, matched);
    }

    /// <summary>What <paramref name="ticket"/> gets back for <paramref name="hits"/> matches (<see cref="Exposure"/> tells a lô number's per match).</summary>
    internal static long Returned(Ticket ticket, int hits)
    {
        var returned = (Int128)ticket.UnitStake * ticket.Price.RateBp * hits / Price.RateScale;
        return returned <= MoneyLimits.MaxAbsoluteAmount
            ? (long)returned
            : throw new ArgumentException($"Ticket {ticket.TicketId} would get back more than the JavaScript-safe range.", nameof(ticket));
    }
}
