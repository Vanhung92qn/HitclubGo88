namespace Games.Keno;

/// <summary>
/// One jackpot's line of the "soi số" board (the client's <c>hn</c>, docs/HOP-DONG-KENO.md §9.2): how many tickets of its size the table holds
/// in the round, and the numbers chosen most on them in three bands — the client paints each band its own colour (TicketInfo3995.ts:141-154;
/// three pictures, six slots for JACKPOT 6 and eight for JACKPOT 8 in scene R3995L).
/// </summary>
public sealed record TicketBoardLine(JackpotTier Tier, int Tickets, IReadOnlyList<IReadOnlyList<int>> Bands);

/// <summary>
/// The board, from the numbers of the round's tickets [the server's choice: the client lays down no rule]: of the tickets of six numbers
/// (eight for JACKPOT 8), the numbers on most of them, ties to the smaller number, as many as the board has slots, banded 2-2-2 (3-3-2).
/// Pure.
/// </summary>
public static class TicketBoard
{
    public static TicketBoardLine Of(JackpotTier tier, IEnumerable<IReadOnlyList<int>> tickets)
    {
        ArgumentNullException.ThrowIfNull(tickets);
        var size = (int)tier;
        var mine = tickets.Where(numbers => numbers.Count == size).ToList();
        var counts = new int[Balls.Count + 1];
        foreach (var numbers in mine)
        {
            foreach (var number in numbers)
            {
                counts[number]++;
            }
        }

        var top = Enumerable.Range(1, Balls.Count)
            .Where(ball => counts[ball] > 0)
            .OrderByDescending(ball => counts[ball])
            .ThenBy(ball => ball)
            .Take(size)
            .ToList();
        int[] widths = tier == JackpotTier.Six ? [2, 2, 2] : [3, 3, 2];
        var bands = new List<IReadOnlyList<int>>(widths.Length);
        var taken = 0;
        foreach (var width in widths)
        {
            bands.Add([.. top.Skip(taken).Take(width)]);
            taken += width;
        }

        return new TicketBoardLine(tier, mine.Count, bands);
    }
}
