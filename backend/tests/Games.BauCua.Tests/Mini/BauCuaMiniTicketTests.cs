using Games.BauCua.Mini;

namespace Games.BauCua.Tests.Mini;

/// <summary>
/// Bầu Cua Mini's jackpot tickets (4012, docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §6), against the rules board the client draws:
/// one ticket per 1,000 coins staked, and the block a popped round writes holds that round's lucky number — the client reads a
/// win out of the block alone (HIS:287-296), so a block that missed its number would show a win the ledger never paid, and a
/// block that held one on a round nobody popped would show a win out of nothing.
/// </summary>
public sealed class BauCuaMiniTicketTests
{
    [Fact]
    public void One_ticket_for_each_whole_thousand_and_none_for_the_remainder()
    {
        Assert.Equal(1_000L, BauCuaMiniTickets.CoinsPerTicket);
        Assert.Equal(0, BauCuaMiniTickets.CountFor(0));
        Assert.Equal(0, BauCuaMiniTickets.CountFor(999));
        Assert.Equal(1, BauCuaMiniTickets.CountFor(1_000));
        Assert.Equal(1, BauCuaMiniTickets.CountFor(1_999));
        Assert.Equal(2, BauCuaMiniTickets.CountFor(2_000));
        Assert.Equal(50, BauCuaMiniTickets.CountFor(50_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaMiniTickets.CountFor(-1));
    }

    /// <summary>The most one player may hold in a round is 1,000,000,000 coins (CFG:12): a million tickets, the whole range.</summary>
    [Fact]
    public void The_most_a_round_can_earn_one_player_is_the_whole_range()
    {
        Assert.Equal(999_999, BauCuaMiniTickets.Most);
        Assert.Equal(1_000_000, BauCuaMiniTickets.Count);
        Assert.Equal(BauCuaMiniTickets.Count, BauCuaMiniTickets.CountFor(1_000_000_000));
        Assert.Equal(BauCuaMiniTickets.Count, BauCuaMiniTickets.CountFor(long.MaxValue));
    }

    [Fact]
    public void A_block_ends_at_the_lucky_number()
    {
        Assert.Equal(new BauCuaMiniTicketBlock(42, 42), BauCuaMiniTickets.BlockEndingAt(42, 1));
        Assert.Equal(new BauCuaMiniTicketBlock(33, 42), BauCuaMiniTickets.BlockEndingAt(42, 10));
        Assert.Equal(new BauCuaMiniTicketBlock(999_000, 999_999), BauCuaMiniTickets.BlockEndingAt(999_999, 1_000));
        Assert.Null(BauCuaMiniTickets.BlockEndingAt(42, 0));
    }

    /// <summary>
    /// Where the tickets reach past the start of the range the block begins at 0. It holds the number even so, because a count
    /// above the number is what put it there.
    /// </summary>
    [Fact]
    public void A_block_too_long_for_its_number_begins_at_zero_and_still_holds_it()
    {
        Assert.Equal(new BauCuaMiniTicketBlock(0, 99), BauCuaMiniTickets.BlockEndingAt(10, 100));
        Assert.Equal(new BauCuaMiniTicketBlock(0, 0), BauCuaMiniTickets.BlockEndingAt(0, 1));
        Assert.Equal(new BauCuaMiniTicketBlock(0, BauCuaMiniTickets.Most), BauCuaMiniTickets.BlockEndingAt(0, BauCuaMiniTickets.Count));
    }

    /// <summary>
    /// Every lucky number against every ticket count that can reach it: the block always holds its number, always stays inside
    /// the range, and always has the count it was asked for. The sweep is over the ends and the middles of both, so a block
    /// that slid one too far shows up.
    /// </summary>
    [Fact]
    public void A_block_always_holds_its_number_and_stays_in_the_range()
    {
        int[] numbers = [0, 1, 2, 9, 10, 500, 999, 1_000, 499_999, 500_000, 999_997, 999_998, 999_999];
        int[] counts = [1, 2, 9, 10, 1_000, 50_000, 999_999, BauCuaMiniTickets.Count];
        var seen = 0;
        foreach (var number in numbers)
        {
            foreach (var tickets in counts)
            {
                var block = BauCuaMiniTickets.BlockEndingAt(number, tickets)!.Value;
                Assert.True(block.Holds(number), $"ticket {number} is outside {block.From}..{block.To}");
                Assert.InRange(block.From, 0, BauCuaMiniTickets.Most);
                Assert.InRange(block.To, 0, BauCuaMiniTickets.Most);
                Assert.True(block.From <= block.To);
                Assert.Equal(tickets, block.Count);
                Assert.False(block.Holds(block.From - 1));
                Assert.False(block.Holds(block.To + 1));
                seen++;
            }
        }

        Assert.Equal(numbers.Length * counts.Length, seen);
    }

    [Fact]
    public void A_number_outside_six_digits_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaMiniTickets.BlockEndingAt(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaMiniTickets.BlockEndingAt(BauCuaMiniTickets.Count, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaMiniTickets.BlockEndingAt(0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaMiniTickets.BlockEndingAt(0, BauCuaMiniTickets.Count + 1));
    }
}
