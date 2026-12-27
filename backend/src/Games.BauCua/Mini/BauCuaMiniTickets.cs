namespace Games.BauCua.Mini;

/// <summary>
/// A block of jackpot tickets one player holds in a round, both ends included — what the history calls <c>jpTns</c>,
/// "from|to|ticket" (docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §6). The client reads the round as a jackpot win exactly when the
/// round's lucky number lies between the two ends, so a block is written only for the round an operator popped.
/// </summary>
/// <param name="From">The first ticket, 0 at the least.</param>
/// <param name="To">The last ticket, <see cref="BauCuaMiniTickets.Most"/> at the most.</param>
public readonly record struct BauCuaMiniTicketBlock(int From, int To)
{
    /// <summary>How many tickets it holds.</summary>
    public int Count => To - From + 1;

    /// <summary>Whether <paramref name="ticket"/> is one of them — the client's own test (HIS:287-296).</summary>
    public bool Holds(int ticket) => ticket >= From && ticket <= To;
}

/// <summary>
/// Bầu Cua Mini's jackpot tickets (4012), from the rules board the client draws (<c>Panel_Info.png</c>): "Giá trị hũ sẽ tăng
/// lên mỗi khi người chơi đặt cược… Với mỗi 1,000đ cược, người chơi sẽ được nhận 1 'Vé Nổ Hũ'… Sau mỗi lần mở bát, hệ thống sẽ
/// công bố một con số may mắn, nếu vé của người chơi trùng với con số may mắn sẽ nhận được toàn bộ tiền trong hũ."
/// <para>
/// 🔴 The board describes a pool that pops itself. No game on this platform does (docs/THIET-KE-HU.md §2, the owner's decision
/// of 2026-12-26; the lead chose the platform's rule for this game on 2026-12-27): the pool is a number until an operator asks
/// for a pop. The board is kept true the other way round — the round's lucky number is drawn and kept whatever happens, and on
/// the round an operator pops, the paid player's block is the one <see cref="BlockEndingAt"/> gives, which holds that number.
/// A round nobody popped carries no block at all, so the client never labels one a win on its own.
/// </para>
/// </summary>
public static class BauCuaMiniTickets
{
    /// <summary>The coins one ticket costs, from the board: "Với mỗi 1,000đ cược".</summary>
    public const long CoinsPerTicket = 1_000;

    /// <summary>
    /// The highest ticket: six digits, as the client pads a lucky number (RNGBaseUtil:214-222) and as the round's column allows
    /// (V910_baucua_mini.sql).
    /// </summary>
    public const int Most = 999_999;

    /// <summary>How many tickets there are.</summary>
    public const int Count = Most + 1;

    /// <summary>
    /// The tickets <paramref name="stake"/> earns: one per <see cref="CoinsPerTicket"/>, the remainder earning none — the board
    /// gives a ticket for each whole thousand. Never more than <see cref="Count"/>, so a block always fits the range.
    /// </summary>
    public static int CountFor(long stake)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(stake);
        var tickets = stake / CoinsPerTicket;
        return tickets >= Count ? Count : (int)tickets;
    }

    /// <summary>
    /// The block of <paramref name="tickets"/> whose last is <paramref name="luckyNumber"/> — the tickets a winner bought, the
    /// last of them the one that won. Where the count reaches past the start of the range the block begins at 0 instead, and it
    /// still holds the number, because then the number is below the count. Null where the stake earned no ticket.
    /// </summary>
    public static BauCuaMiniTicketBlock? BlockEndingAt(int luckyNumber, int tickets)
    {
        if (luckyNumber is < 0 or > Most)
        {
            throw new ArgumentOutOfRangeException(nameof(luckyNumber), luckyNumber, "A lucky number runs from 0 to 999999.");
        }

        if (tickets is < 0 or > Count)
        {
            throw new ArgumentOutOfRangeException(nameof(tickets), tickets, "A round hands out 0 to 1000000 tickets.");
        }

        if (tickets == 0)
        {
            return null;
        }

        var from = luckyNumber - tickets + 1;
        return from >= 0
            ? new BauCuaMiniTicketBlock(from, luckyNumber)
            : new BauCuaMiniTicketBlock(0, tickets - 1);
    }
}
