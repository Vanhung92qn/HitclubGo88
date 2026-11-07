using System.Collections.Immutable;
using Games.Poker.Aof;
using static Games.Poker.Tests.TestCards;

namespace Games.Poker.Tests.Aof;

/// <summary>The chances the client shows (docs/THIET-KE-POKER-AOF.md §4.4).</summary>
public sealed class AofOddsTests
{
    private static SeatHole[] Shown(params string[] holes) => [.. holes.Select((h, i) => new SeatHole(i + 1, Hole(h)))];

    [Fact]
    public void At_the_showdown_aces_beat_kings_about_four_times_in_five_and_the_shares_add_up()
    {
        var odds = AofOdds.AtShowdown(Shown("A♠ A♥", "K♣ K♦"), AofOdds.ShowdownDraws, new SeededShuffleSource(7));

        Assert.InRange(odds[1], 0.80, 0.84);
        Assert.Equal(1, odds.Values.Sum(), 9);
    }

    [Fact]
    public void On_a_whole_board_the_best_hand_takes_all_and_a_tie_splits()
    {
        var won = AofOdds.OnBoard(Shown("A♠ A♥", "K♣ K♦"), [.. Cs("2♣ 7♦ 9♠ J♥ 3♣")]);
        var tied = AofOdds.OnBoard(Shown("2♣ 3♦", "2♦ 3♣", "4♣ 4♦"), [.. Cs("A♠ K♠ Q♠ J♠ 10♠")]);

        Assert.Equal(1, won[1]);
        Assert.Equal(0, won[2]);
        Assert.Equal([1.0 / 3, 1.0 / 3, 1.0 / 3], tied.Values);
    }

    [Fact]
    public void On_the_flop_and_the_turn_every_way_the_board_can_end_is_counted()
    {
        // After a missed turn, ace-king of hearts against queens wins on 15 of the 44 rivers: the 9 hearts left, and the 3
        // aces and 3 kings that pair it above the queens.
        var turn = AofOdds.OnBoard(Shown("A♥ K♥", "Q♣ Q♦"), [.. Cs("2♥ 7♥ 9♠ 3♣")]);
        var flop = AofOdds.OnBoard(Shown("A♥ K♥", "Q♣ Q♦"), [.. Cs("2♥ 7♥ 9♠")]);

        Assert.Equal(15.0 / 44, turn[1], 9);
        Assert.Equal(1, flop.Values.Sum(), 9);
        Assert.InRange(flop[1], 0.35, 0.60);
    }

    [Fact]
    public void At_the_deal_a_hole_is_measured_against_unknown_holes_only()
    {
        var aces = AofOdds.AtDeal(Hole("A♠ A♥"), 1, AofOdds.DealDraws, new SeededShuffleSource(11));
        var sevenTwo = AofOdds.AtDeal(Hole("7♠ 2♥"), 3, AofOdds.DealDraws, new SeededShuffleSource(11));

        Assert.InRange(aces, 0.82, 0.88);
        Assert.InRange(sevenTwo, 0.05, 0.20);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.004, 0.5)]
    [InlineData(0.006, 1)]
    [InlineData(0.5, 50)]
    [InlineData(0.996, 100)]
    [InlineData(1, 100)]
    public void A_share_is_shown_as_a_whole_percent_or_below_one(double share, double percent)
    {
        Assert.Equal((decimal)percent, AofOdds.Percent(share));
    }

    [Fact]
    public void Chances_need_two_hands()
    {
        Assert.Throws<ArgumentException>(() => AofOdds.OnBoard(Shown("A♠ A♥"), [.. Cs("2♣ 7♦ 9♠")]));
        Assert.Throws<ArgumentException>(() => AofOdds.OnBoard(Shown("A♠ A♥", "K♣ K♦"), ImmutableArray<Card>.Empty));
    }
}
