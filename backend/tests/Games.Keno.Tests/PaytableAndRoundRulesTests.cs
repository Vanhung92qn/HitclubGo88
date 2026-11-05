namespace Games.Keno.Tests;

/// <summary>The paytables, and settling a round against the house to the coin.</summary>
public sealed class PaytableAndRoundRulesTests
{
    private static long Choose(int n, int k)
    {
        long result = 1;
        for (var i = 1; i <= k; i++)
        {
            result = result * (n - k + i) / i;
        }

        return result;
    }

    [Fact]
    public void The_ticket_table_is_the_clients_eighteen_lines_in_er_order()
    {
        // PopupHelp3995.prefab ListNumberRate, bottom up: 2win2, 3win2, 3win3, 4win2 … 8win7 — numbers rising, hits rising.
        (int Numbers, int Hits)[] lines = [(2, 2), (3, 2), (3, 3), (4, 2), (4, 3), (4, 4), (5, 3), (5, 4), (5, 5), (6, 4), (6, 5),
            (7, 4), (7, 5), (7, 6), (7, 7), (8, 5), (8, 6), (8, 7)];
        Assert.Equal(lines, TicketPaytable.Tiers.Select(tier => (tier.Numbers, tier.Hits)));
        Assert.Equal(40_000, TicketPaytable.ReturnHundredths(5, 5)); // the rules image's "x400"
        Assert.Equal(0, TicketPaytable.ReturnHundredths(6, 6));
        Assert.Equal(0, TicketPaytable.ReturnHundredths(8, 8));
        Assert.Equal(JackpotTier.Six, TicketPaytable.JackpotOf(6, 6));
        Assert.Equal(JackpotTier.Eight, TicketPaytable.JackpotOf(8, 8));
        Assert.Null(TicketPaytable.JackpotOf(7, 7));
        Assert.Throws<ArgumentOutOfRangeException>(() => TicketPaytable.ReturnHundredths(9, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => TicketPaytable.ReturnHundredths(5, 6));
    }

    [Fact]
    public void A_tickets_threshold_is_its_fewest_paying_hits()
    {
        Assert.Equal([2, 2, 2, 3, 4, 4, 5], Enumerable.Range(2, 7).Select(TicketPaytable.Threshold));
    }

    [Fact]
    public void Every_kind_of_ticket_returns_exactly_what_the_owners_table_was_approved_at()
    {
        // Σ over hits of C(10, h)·C(30, k − h) × hundredths: per C(40, k) tickets, in hundredths (docs/THIET-KE-KENO.md §4.1, 94–96 %).
        Dictionary<int, long> pinned = new()
        {
            [2] = 74_250, [3] = 945_000, [4] = 8_696_250, [5] = 63_450_000, [6] = 361_305_000, [7] = 1_757_760_000, [8] = 7_348_356_000,
        };
        for (var numbers = 2; numbers <= 8; numbers++)
        {
            long returned = 0;
            for (var hits = 0; hits <= numbers; hits++)
            {
                returned += Choose(10, hits) * Choose(30, numbers - hits) * TicketPaytable.ReturnHundredths(numbers, hits);
            }

            Assert.Equal(pinned[numbers], returned);
            var share = (double)returned / (Choose(40, numbers) * 100);
            Assert.InRange(share, 0.94, 0.965);
        }
    }

    [Fact]
    public void Every_side_gate_returns_about_ninety_six_per_cent_and_one_row_pays_alike()
    {
        foreach (var gate in Gates.All)
        {
            long wins = 0;
            for (var low = 0; low <= 10; low++)
            {
                for (var total = 55; total <= 355; total++)
                {
                    if (Gates.Wins(gate, total, low))
                    {
                        wins += AllDraws.Counts[low, total];
                    }
                }
            }

            var share = (double)wins * Paytable.ReturnHundredths(gate) / (AllDraws.Total * 100.0);
            // Rồng shares its row with Hổ, which comes more often (docs/THIET-KE-KENO.md §4.1): 91.8 %.
            Assert.InRange(share, gate == GateKind.Dragon ? 0.915 : 0.955, 0.976);
        }

        (GateKind, GateKind)[] rows = [(GateKind.Tai, GateKind.Xiu), (GateKind.Even, GateKind.Odd), (GateKind.Dragon, GateKind.Tiger), (GateKind.Up, GateKind.Down),
            (GateKind.Metal, GateKind.Earth), (GateKind.Wood, GateKind.Fire), (GateKind.TaiOdd, GateKind.XiuOdd), (GateKind.TaiEven, GateKind.XiuEven)];
        Assert.All(rows, row => Assert.Equal(Paytable.ReturnHundredths(row.Item1), Paytable.ReturnHundredths(row.Item2)));
        Assert.Equal(195, Paytable.ReturnHundredths(GateKind.Tai));
        Assert.Equal(7_800, Paytable.ReturnHundredths(GateKind.Exact205));
    }

    [Fact]
    public void A_round_pays_side_gates_and_tickets_to_the_coin()
    {
        // 13 2 27 5 33 18 40 3 21 9: Xỉu, Rồng, Dưới, Lẻ, Mộc, Lẻ Xỉu win.
        var draw = Draw.Of([13, 2, 27, 5, 33, 18, 40, 3, 21, 9]);
        PlacedBet[] bets = [new(1, 7, 2, 100_000), new(2, 7, 1, 50_000), new(3, 8, 13, 10_000), new(4, 8, 19, 3_000)];
        PlacedTicket[] tickets =
        [
            new(1, 7, 1, [1, 2, 3, 4, 5], 100_000), // 2, 3, 5: three of five, ×6
            new(2, 7, 2, [6, 12, 18, 24, 30, 36], 200_000), // 18: one of six
            new(3, 8, 1, [2, 9], 20_000), // both: ×16.5
        ];
        var outcome = RoundRules.Settle(draw, bets, tickets);
        Assert.Equal([2, 4, 8, 11, 13, 19], outcome.WinningGates);
        Assert.Equal([195_000, 0, 49_000, 11_850], outcome.Bets.Select(bet => bet.Returned));
        Assert.Equal([600_000, 0, 330_000], outcome.Tickets.Select(ticket => ticket.Returned));
        Assert.Equal([2, 3, 5], outcome.Tickets[0].Matched);
        Assert.Equal(3, outcome.Tickets[0].Hits);
        Assert.Equal([new PlayerOutcome(7, 450_000, 795_000), new PlayerOutcome(8, 33_000, 390_850)], outcome.Players);
        Assert.Equal(483_000, outcome.TotalStake);
        Assert.Equal(1_185_850, outcome.TotalReturned);
        Assert.Equal(-702_850, outcome.HouseNet);
    }

    [Fact]
    public void A_ticket_hit_in_full_on_six_or_eight_gets_its_jackpot_not_a_multiple()
    {
        var draw = Draw.Of([1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
        PlacedTicket[] tickets = [new(1, 7, 1, [1, 2, 3, 4, 5, 6], 10_000), new(2, 7, 2, [3, 4, 5, 6, 7, 8, 9, 10], 10_000), new(3, 7, 3, [4, 5, 6, 7, 8, 9, 10], 10_000)];
        var outcome = RoundRules.Settle(draw, [], tickets);
        Assert.Equal([JackpotTier.Six, JackpotTier.Eight, (JackpotTier?)null], outcome.Tickets.Select(ticket => ticket.Jackpot));
        Assert.Equal([0L, 0L, 20_000_000L], outcome.Tickets.Select(ticket => ticket.Returned));
        Assert.Equal(2, Jackpots.Hit(draw, tickets).Count);
    }

    [Fact]
    public void Settling_refuses_what_no_admission_lets_in()
    {
        var draw = Draw.Of([1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
        Assert.Throws<ArgumentException>(() => RoundRules.Settle(draw, [new(1, 7, 1, 1_500)], []));
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundRules.Settle(draw, [new(1, 7, 21, 1_000)], []));
        Assert.Throws<ArgumentException>(() => RoundRules.Settle(draw, [new(2, 7, 1, 1_000), new(1, 7, 2, 1_000)], []));
        Assert.Throws<ArgumentException>(() => RoundRules.Settle(draw, [], [new(1, 7, 1, [5, 4], 10_000)]));
        Assert.Throws<ArgumentException>(() => RoundRules.Settle(draw, [], [new(1, 7, 1, [1, 2, 3, 4, 5, 6, 7, 8, 9], 10_000)]));
        Assert.Throws<ArgumentException>(() => RoundRules.Times(1, 195));
    }

    [Fact]
    public void Over_a_hundred_thousand_rounds_what_comes_back_and_what_the_house_keeps_add_up_to_every_stake()
    {
        var source = new SeededSource(4150);
        for (var round = 0; round < 100_000; round++)
        {
            var draw = Draw.Random(source);
            var bets = new List<PlacedBet>();
            var tickets = new List<PlacedTicket>();
            var betCount = 1 + source.NextBelow(6);
            for (var i = 0; i < betCount; i++)
            {
                bets.Add(new PlacedBet(i + 1, 1 + source.NextBelow(3), 1 + source.NextBelow(20), RoundRules.StakeUnit * (1 + source.NextBelow(500))));
            }

            var ticketCount = source.NextBelow(4);
            for (var i = 0; i < ticketCount; i++)
            {
                var size = 2 + source.NextBelow(7);
                var numbers = Draw.Random(source).Order.Take(size).Order().ToArray();
                tickets.Add(new PlacedTicket(i + 1, 1 + source.NextBelow(3), i + 1, numbers, RoundRules.StakeUnit * (10 + source.NextBelow(500))));
            }

            var outcome = RoundRules.Settle(draw, bets, tickets);
            Assert.Equal(bets.Sum(bet => bet.Amount) + tickets.Sum(ticket => ticket.Amount), outcome.TotalStake);
            Assert.Equal(outcome.TotalStake, outcome.TotalReturned + outcome.HouseNet);
            Assert.Equal(outcome.TotalReturned, outcome.Players.Sum(player => player.Returned));
            Assert.Equal(outcome.TotalStake, outcome.Players.Sum(player => player.Stake));
        }
    }
}
