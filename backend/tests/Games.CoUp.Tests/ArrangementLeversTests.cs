namespace Games.CoUp.Tests;

/// <summary>The admin's levers on a round's arrangement (docs/THIET-KE-CO-UP.md §11.1, Q19): the strength, and the choices among the draws.</summary>
public sealed class ArrangementLeversTests
{
    [Fact]
    public void The_standard_arrangement_gives_both_sides_the_same_strength_as_the_weights_say()
    {
        var standard = Arrangement.Standard();
        var expected = 2 * 491 * 900 + 2 * 419 * 400 + 2 * 368 * 250 + 2 * 228 * 250 + 2 * 948 * 450 + 5 * 278 * 100;

        Assert.Equal(expected, ArrangementLevers.Strength(standard, Side.Red));
        Assert.Equal(expected, ArrangementLevers.Strength(standard, Side.Black));
        Assert.Equal(0, ArrangementLevers.Edge(standard, Side.Red));
    }

    [Fact]
    public void A_chariot_where_a_cannon_starts_is_stronger_than_one_where_a_pawn_starts()
    {
        // Red's left chariot (a0) swapped with the cannon of b2, then with the pawn of a3: the chariot on the square left first is worth more.
        var onCannon = Positions.Swapped("a0", "b2");
        var onPawn = Positions.Swapped("a0", "a3");

        Assert.True(ArrangementLevers.Edge(onCannon, Side.Red) > 0);
        Assert.True(ArrangementLevers.Edge(onPawn, Side.Red) < 0);
        Assert.Equal(-ArrangementLevers.Edge(onCannon, Side.Red), ArrangementLevers.Edge(onCannon, Side.Black));
    }

    [Fact]
    public void The_strongest_and_the_weakest_are_the_extremes_of_exactly_the_draws_made()
    {
        foreach (var seed in Enumerable.Range(1, 20))
        {
            var replay = new SeededRandom(seed);
            var drawn = Enumerable.Range(0, ArrangementLevers.Candidates).Select(_ => Arrangement.Shuffle(replay)).ToList();
            foreach (var side in new[] { Side.Red, Side.Black })
            {
                var strongest = ArrangementLevers.Strongest(side, new SeededRandom(seed));
                var weakest = ArrangementLevers.Weakest(side, new SeededRandom(seed));

                Assert.Equal(drawn.Max(a => ArrangementLevers.Edge(a, side)), ArrangementLevers.Edge(strongest, side));
                Assert.Equal(drawn.Min(a => ArrangementLevers.Edge(a, side)), ArrangementLevers.Edge(weakest, side));
                Assert.Contains(strongest.Encode(), drawn.Select(a => a.Encode()));
                Assert.Equal(strongest.Encode(), Arrangement.Parse(strongest.Encode()).Encode());
            }
        }
    }

    [Fact]
    public void Among_sixty_four_draws_the_strongest_always_favours_its_side_and_the_weakest_never_does()
    {
        foreach (var seed in Enumerable.Range(100, 200))
        {
            Assert.True(ArrangementLevers.Edge(ArrangementLevers.Strongest(Side.Black, new SeededRandom(seed)), Side.Black) > 0);
            Assert.True(ArrangementLevers.Edge(ArrangementLevers.Weakest(Side.Red, new SeededRandom(seed)), Side.Red) < 0);
        }
    }

    [Theory]
    [InlineData(3, 0, Side.Red)]
    [InlineData(0, 3, Side.Black)]
    [InlineData(2, 3, Side.Black)]
    [InlineData(2, 2, null)]
    [InlineData(0, 0, null)]
    public void The_bias_favours_the_higher_rank_and_nobody_between_equals(int red, int black, Side? favoured) =>
        Assert.Equal(favoured, ArrangementLevers.Favoured(red, black));
}
