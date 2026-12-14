using Games.MauBinh.FlatScoops;
using static Games.MauBinh.Tests.TestCards;

namespace Games.MauBinh.Tests;

/// <summary>Rounds worked out by hand, one rule each (docs/THIET-KE-MAU-BINH.md §3).</summary>
public sealed class SettlementTests
{
    private const long Stake = 100;

    // Three hands where A scoops B and C, and B beats C in one row. The same shape as the three-player round measured on
    // Go88's wire (24, −13, −11 — docs/THIET-KE-MAU-BINH.md §3.2).
    private const string A = "As Ks Qs Js 9s | Ac Ad Kc Kd 2c | Qh Qd 4s";
    private const string B = "Ts Tc 5d 5h 6s | Jc Jd 3c 4c 7d | Kh 9h 2d";
    private const string C = "8s 8c 8d 2h 3h | 7s 7c 6d 6h 4h | Jh Th 5c";

    // From the thirteen cards A, B and C leave: wins the middle from A, so A no longer scoops everybody.
    private const string D = "6c 7h 8h 9c Td | Ah 2s 3s 4d 5s | Qc 9d 3d";

    [Fact]
    public void Each_row_is_one_chi_to_its_winner_and_the_winner_pays_the_rake()
    {
        var s = Settlement.Settle([Play(0, "As Ac 7d 7h 2s | Ks Kd 9c 8h 3s | Qs Jd 4c"), Play(1, "Ts Tc 5d 5h 6s | Qc Qd 2c 3c 4d | Ad Kc 9s")], FlatScoopsRules.Rules, Stake);
        var (p0, p1) = (s.Seats[0], s.Seats[1]);

        Assert.Equal([1, 1, -1], p0.Rows.Select(row => row.Single().Chi));
        Assert.All(p0.Rows, row => Assert.Equal(1, row.Single().Opponent));
        Assert.Equal((1, -1), (p0.Total, p1.Total));
        Assert.Equal((100L, 2L, 98L), (p0.Gross, p0.Rake, p0.Net));
        Assert.Equal((-100L, 0L, -100L), (p1.Gross, p1.Rake, p1.Net)); // a loser pays it whole
        Assert.Equal((100L, 2L), (s.Collected, s.Rake));
        Assert.Equal((true, false, false, false), (s.AnyCompared, s.AnyScoop, s.AnyScoopAll, s.AnyShowdown));
        Assert.Null(p0.Code);
    }

    [Fact]
    public void A_row_won_pays_the_winners_own_bonus_never_the_losers()
    {
        var s = Settlement.Settle(
        [
            Play(0, "9s 9c 9d 9h 2s | 6s 6c 6d 5s 5c | 7s 7c 2d"),
            Play(1, "Th Jh Qh Kh Ah | 8s 8c 8d 8h 3s | 2c 3c 4c"),
        ], FlatScoopsRules.Rules, Stake);

        // Chi 1: the straight flush wins 5. Middle: the four of a kind wins 7 — the full house it beats would have won 2.
        // The three-card row: a pair is worth 1.
        Assert.Equal([-5, -7, 1], s.Seats[0].Rows.Select(row => row.Single().Chi));
        Assert.Equal((-11, 11), (s.Seats[0].Total, s.Seats[1].Total));
        Assert.Equal((1100L, 22L, 1078L), (s.Seats[1].Gross, s.Seats[1].Rake, s.Seats[1].Net));
    }

    [Fact]
    public void A_triple_in_the_three_card_row_wins_three_and_a_higher_one_takes_its_three()
    {
        var s = Settlement.Settle(
        [
            Play(0, "2s 3s 5s 7s 9s | Tc Jc Qd Kh 9h | 8s 8c 8d"),
            Play(1, "2c 3c 5c 7c 9c | Ts Js Qs Kd 9d | Qc Qh Kc"),
            Play(2, "4s 4c 4d 4h 6c | 2d 3d 5d 7d Td | Ac Ad Ah"),
        ], FlatScoopsRules.Rules, Stake);

        Assert.Equal(3, s.Seats[0].Rows[(int)RowPosition.Front].Single(c => c.Opponent == 1).Chi); // triple over a pair
        Assert.Equal(-3, s.Seats[0].Rows[(int)RowPosition.Front].Single(c => c.Opponent == 2).Chi); // the aces' three
        Assert.Equal(3, s.Seats[2].Rows[(int)RowPosition.Front].Single(c => c.Opponent == 0).Chi);
    }

    [Fact]
    public void Scooping_everyone_compared_adds_sap_ham_and_sap_lang_on_top()
    {
        var s = Settlement.Settle([Play(0, A), Play(1, B), Play(2, C)], FlatScoopsRules.Rules, Stake);
        var (a, b, c) = (s.Seats[0], s.Seats[1], s.Seats[2]);

        Assert.Equal(6, a.Rows.Sum(row => row.Sum(cell => cell.Chi)));
        Assert.Equal((6, 12, 24), (a.Scoop, a.ScoopAll, a.Total));
        Assert.Equal((-3, -6, -13), (b.Scoop, b.ScoopAll, b.Total));
        Assert.Equal((-3, -6, -11), (c.Scoop, c.ScoopAll, c.Total));
        Assert.Equal((2352L, -1300L, -1100L), (a.Net, b.Net, c.Net)); // Go88's numbers for this shape
        Assert.Equal((true, true, true, false), (s.AnyCompared, s.AnyScoop, s.AnyScoopAll, s.AnyShowdown));
    }

    [Fact]
    public void Scooping_two_of_three_is_sap_ham_twice_and_no_sap_lang()
    {
        var s = Settlement.Settle([Play(0, A), Play(1, B), Play(2, C), Play(3, D)], FlatScoopsRules.Rules, Stake);
        var a = s.Seats[0];

        Assert.Equal(-1, a.Rows[(int)RowPosition.Middle].Single(cell => cell.Opponent == 3).Chi);
        Assert.Equal((6, 0), (a.Scoop, a.ScoopAll));
        Assert.Equal(0, s.Seats.Sum(seat => seat.ScoopAll));
    }

    [Fact]
    public void Two_players_can_scoop_but_never_sap_lang()
    {
        var s = Settlement.Settle([Play(0, A), Play(1, B)], FlatScoopsRules.Rules, Stake);
        Assert.Equal((3, 0, 6), (s.Seats[0].Scoop, s.Seats[0].ScoopAll, s.Seats[0].Total));
        Assert.Equal((-3, 0, -6), (s.Seats[1].Scoop, s.Seats[1].ScoopAll, s.Seats[1].Total));
    }

    [Fact]
    public void A_mau_binh_takes_its_payout_from_everyone_without_one_and_a_foul_pays_six()
    {
        const string dragon = "As 2c 3d 4h 5s | 6s 7c 8d 9h Ts | Jc Qd Kh";
        var rest = Others(dragon);
        var b = AutoArrange.Best(rest[..13], FlatScoopsRules.Rules);
        var c = AutoArrange.Best(rest[13..26], FlatScoopsRules.Rules);
        var d = Fouled(rest[26..]);

        var s = Settlement.Settle([Play(0, dragon, NaturalKind.Dragon), new(1, b, null), new(2, c, null), new(3, d, null)], FlatScoopsRules.Rules, Stake);
        var (pa, pb, pc, pd) = (s.Seats[0], s.Seats[1], s.Seats[2], s.Seats[3]);

        Assert.Equal((SeatStanding.Natural, 150, 10), (pa.Standing, pa.Showdown, pa.Code));
        Assert.Equal((SeatStanding.Fouled, -50 - 6 - 6, 1), (pd.Standing, pd.Showdown, pd.Code));
        Assert.Equal((-50 + 6, -50 + 6), (pb.Showdown, pc.Showdown));
        Assert.All(pa.Rows.Concat(pd.Rows), row => Assert.All(row, cell => Assert.Equal(0, cell.Chi)));
        // b and c compare their rows; their cells against a and d are 0.
        Assert.All(pb.Rows, row => Assert.All(row.Where(cell => cell.Opponent != 2), cell => Assert.Equal(0, cell.Chi)));
        Assert.Equal((true, true), (s.AnyCompared, s.AnyShowdown));
    }

    [Fact]
    public void Two_fouled_hands_draw_and_each_pays_six_to_the_hand_compared()
    {
        var s = Settlement.Settle([Play(0, A), new(1, Fouled(Hand(B).Cards), null), new(2, Fouled(Hand(C).Cards), null)], FlatScoopsRules.Rules, Stake);

        Assert.Equal((SeatStanding.Compared, 12), (s.Seats[0].Standing, s.Seats[0].Showdown));
        Assert.Equal((SeatStanding.Fouled, -6, 1), (s.Seats[1].Standing, s.Seats[1].Showdown, s.Seats[1].Code));
        Assert.Equal((SeatStanding.Fouled, -6), (s.Seats[2].Standing, s.Seats[2].Showdown));
        Assert.False(s.AnyCompared); // one compared seat compares with nobody
        Assert.Equal(0, s.Seats[0].Scoop);
    }

    [Fact]
    public void Between_two_mau_binh_the_higher_payout_takes_its_own_and_equal_ones_draw()
    {
        var s = Settlement.Settle(
        [
            Play(0, "2s 3s 4s 5s 6s | 7s 8s 9s Ts Js | Qs Ks As", NaturalKind.DragonOneSuit),
            Play(1, "Ac Ad Kc Kd Qc | Qd Jc Jd Tc Td | 9c 9d 2h", NaturalKind.SixPairs),
            Play(2, "3h 4h 5h 6h 7c | 8h 9h Th Jh Qh | 4c 5c 6c", NaturalKind.ThreeStraights),
        ], FlatScoopsRules.Rules, Stake);

        Assert.Equal((200, -100, -100), (s.Seats[0].Showdown, s.Seats[1].Showdown, s.Seats[2].Showdown));
        Assert.Equal((11, 4, 2), (s.Seats[0].Code, s.Seats[1].Code, s.Seats[2].Code));
        Assert.False(s.AnyCompared);
    }

    [Fact]
    public void A_mau_binh_nobody_declared_plays_as_rows()
    {
        const string dragon = "6s 7c 8d 9h Ts | As 2c 3d 4h 5s | Jc Qd Kh";
        var rest = Others(dragon);
        var s = Settlement.Settle([Play(0, dragon), new(1, AutoArrange.Best(rest[..13], FlatScoopsRules.Rules), null)], FlatScoopsRules.Rules, Stake);
        Assert.Equal(SeatStanding.Compared, s.Seats[0].Standing);
        Assert.Null(s.Seats[0].Code);
        Assert.Equal(0, s.Seats[0].Showdown);
    }

    [Fact]
    public void A_seat_is_never_paid_as_a_mau_binh_it_is_not()
    {
        Assert.Throws<ArgumentException>(() => Settlement.Settle([Play(0, A, NaturalKind.Dragon), Play(1, B)], FlatScoopsRules.Rules, Stake));
        Assert.Throws<ArgumentException>(() => Settlement.Settle([Play(0, A), Play(0, B)], FlatScoopsRules.Rules, Stake));
        Assert.Throws<ArgumentException>(() => Settlement.Settle([Play(0, A), Play(1, A)], FlatScoopsRules.Rules, Stake));
        Assert.Throws<ArgumentException>(() => Settlement.Settle([Play(0, A)], FlatScoopsRules.Rules, Stake));
    }

    [Fact]
    public void The_hold_is_the_most_a_seat_can_lose_and_a_round_can_take_all_of_it()
    {
        Assert.Equal((100L, 200L, 300L), (Settlement.MaximumLoss(FlatScoopsRules.Rules, 1, 2), Settlement.MaximumLoss(FlatScoopsRules.Rules, 1, 3), Settlement.MaximumLoss(FlatScoopsRules.Rules, 1, 4)));
        Assert.Equal(300_000_000L, Settlement.MaximumLoss(FlatScoopsRules.Rules, 1_000_000, 4));

        // Thirteen of a suit each; three declare, the fourth does not: it loses 100 to each of three.
        var suits = new[] { Suit.Spades, Suit.Clubs, Suit.Diamonds, Suit.Hearts }
            .Select(suit => Arrangement.Of(Enumerable.Range(2, 13).Select(rank => Card.Of(rank, suit)))).ToArray();
        var s = Settlement.Settle(
        [
            new(0, suits[0], NaturalKind.DragonOneSuit),
            new(1, suits[1], NaturalKind.DragonOneSuit),
            new(2, suits[2], NaturalKind.DragonOneSuit),
            new(3, suits[3], null),
        ], FlatScoopsRules.Rules, 7);

        Assert.Equal(-Settlement.MaximumLoss(FlatScoopsRules.Rules, 7, 4), s.Seats[3].Net);
        Assert.All(s.Seats.Take(3), seat => Assert.Equal((100, 700L, 14L), (seat.Total, seat.Gross, seat.Rake)));
    }

    [Theory]
    [InlineData(1, 0)] // 2% of 1, rounded down
    [InlineData(49, 0)]
    [InlineData(50, 1)]
    [InlineData(99, 1)] // the winner keeps the rounding
    [InlineData(1_000_000, 20_000)]
    public void The_rake_rounds_down_and_the_round_still_balances(long stake, long rake)
    {
        var s = Settlement.Settle([Play(0, "As Ac 7d 7h 2s | Ks Kd 9c 8h 3s | Qs Jd 4c"), Play(1, "Ts Tc 5d 5h 6s | Qc Qd 2c 3c 4d | Ad Kc 9s")], FlatScoopsRules.Rules, stake);
        Assert.Equal(rake, s.Seats[0].Rake);
        Assert.Equal(0, s.Seats.Sum(seat => seat.Net) + s.Rake);
        Assert.True(s.Rake <= Settlement.RakeOf(s.Collected, s.RakeBasisPoints));
    }

    private static Card[] Others(string hand)
    {
        var used = Hand(hand).Cards.ToHashSet();
        return [.. Enumerable.Range(0, 52).Select(c => new Card(c)).Where(c => !used.Contains(c))];
    }

    // The first shuffle of these cards (seeded) that the client calls "Binh Lủng".
    private static Arrangement Fouled(IReadOnlyList<Card> cards)
    {
        var rnd = new TestGenerator(1);
        for (var attempt = 0; attempt < 1_000; attempt++)
        {
            var layout = Arrangement.Of(cards.OrderBy(_ => rnd.Next()));
            if (FlatScoopsRules.Rules.IsFouled(layout))
            {
                return layout;
            }
        }

        throw new InvalidOperationException("No fouled layout found.");
    }
}
