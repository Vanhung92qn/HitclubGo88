using System.Collections.Immutable;
using Games.Poker.Aof;
using static Games.Poker.Tests.TestCards;

namespace Games.Poker.Tests.Aof;

/// <summary>The admin's levers on the cards (docs/THIET-KE-POKER-AOF.md §11): what each gives, and nothing without one.</summary>
public sealed class AofSteeringTests
{
    private static readonly int[] Four = [1, 2, 3, 4];

    [Fact]
    public void Without_a_lever_the_holes_are_the_plain_draw()
    {
        var (holes, steered) = AofDealSteering.Holes(Four, null, null, new SeededShuffleSource(3));

        Assert.False(steered);
        Assert.Equal(AofDeck.Holes(Four, new SeededShuffleSource(3)), holes);
    }

    [Fact]
    public void Named_cards_go_to_their_seat_and_nowhere_else()
    {
        var named = Hole("A♠ A♥");
        var (holes, steered) = AofDealSteering.Holes(Four, new AofHoleOrder(3, AofHoleWish.Named, named), null, new SeededShuffleSource(4));

        Assert.True(steered);
        Assert.Equal(named, holes[3]);
        var cards = holes.Values.SelectMany(h => h.Cards).ToList();
        Assert.Equal(8, cards.Distinct().Count());
    }

    [Fact]
    public void The_strongest_and_the_weakest_are_far_from_the_middle()
    {
        for (var seed = 1; seed <= 20; seed++)
        {
            var strongest = AofDealSteering.Holes(Four, new AofHoleOrder(2, AofHoleWish.Strongest), null, new SeededShuffleSource(seed)).Holes[2];
            var weakest = AofDealSteering.Holes(Four, new AofHoleOrder(2, AofHoleWish.Weakest), null, new SeededShuffleSource(seed)).Holes[2];
            Assert.True(HoleStrength.Preflop(strongest) >= 0.85, $"seed {seed}: {strongest}");
            Assert.True(HoleStrength.Preflop(weakest) <= 0.15, $"seed {seed}: {weakest}");
        }
    }

    [Fact]
    public void Under_the_bias_the_strongest_hole_of_the_draw_goes_to_the_highest_rank()
    {
        var ranks = new Dictionary<int, int> { [1] = 0, [2] = 3, [3] = 2, [4] = 0 };
        var plain = AofDeck.Holes(Four, new SeededShuffleSource(9));
        var (holes, _) = AofDealSteering.Holes(Four, null, ranks, new SeededShuffleSource(9));

        Assert.Equal(plain.Values.OrderBy(h => h.First.Code).ThenBy(h => h.Second.Code), holes.Values.OrderBy(h => h.First.Code).ThenBy(h => h.Second.Code));
        Assert.Equal(plain.Values.Max(HoleStrength.Preflop), HoleStrength.Preflop(holes[2]));
        Assert.True(HoleStrength.Preflop(holes[3]) >= Math.Max(HoleStrength.Preflop(holes[1]), HoleStrength.Preflop(holes[4])));
    }

    [Fact]
    public void A_set_winner_wins_every_pot_alone_when_a_board_lets_it()
    {
        var (hand, holes) = AllIn("7♣ 2♦", "A♠ A♥");

        var board = AofBoardSteering.WonBy(hand, holes, 1, new SeededShuffleSource(5));

        Assert.NotNull(board);
        var outcome = AofSettlement.Settle(hand, holes, board.Value, 200);
        Assert.True(outcome.Seats.Single(s => s.Seat == 1).Net > 0);
        Assert.Null(AofBoardSteering.WonBy(Folded(), holes, 1, new SeededShuffleSource(5)));
    }

    [Fact]
    public void The_auto_lose_board_leaves_the_bots_the_most()
    {
        var (hand, holes) = AllIn("7♣ 2♦", "A♠ A♥");

        var board = AofBoardSteering.BestFor(hand, holes, new HashSet<int> { 1 }, 200, new SeededShuffleSource(6));

        Assert.NotNull(board);
        Assert.True(AofSettlement.Settle(hand, holes, board.Value, 200).Seats.Single(s => s.Seat == 1).Net > 0);
        Assert.Null(AofBoardSteering.BestFor(hand, holes, new HashSet<int> { 3 }, 200, new SeededShuffleSource(6)));
    }

    // Heads-up, both all in: seat 1 the button (first to act), seat 2 the big blind.
    private static (AofHand Hand, ImmutableSortedDictionary<int, Hole> Holes) AllIn(string first, string second)
    {
        var hand = AofHand.Start(new AofSetup(new Dictionary<int, long> { [1] = 4_000, [2] = 4_000 }, 250, button: 1))
            .Act(1, AofMove.AllIn).Act(2, AofMove.AllIn);
        return (hand, new Dictionary<int, Hole> { [1] = Hole(first), [2] = Hole(second) }.ToImmutableSortedDictionary());
    }

    private static AofHand Folded() =>
        AofHand.Start(new AofSetup(new Dictionary<int, long> { [1] = 4_000, [2] = 4_000 }, 250, button: 1)).Act(1, AofMove.Fold);
}
