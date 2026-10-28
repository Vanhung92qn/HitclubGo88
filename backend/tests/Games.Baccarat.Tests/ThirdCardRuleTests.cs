namespace Games.Baccarat.Tests;

/// <summary>
/// The tableau, cell by cell, as the client's rules image prints it (3971_version_new/content_helpinfo_2.png,
/// docs/HOP-DONG-BACCARAT.md §9.2) — typed from the image here, apart from the rule under test.
/// </summary>
public sealed class ThirdCardRuleTests
{
    [Fact]
    public void A_natural_on_either_side_stops_everyone()
    {
        for (var other = 0; other <= 9; other++)
        {
            foreach (var natural in new[] { 8, 9 })
            {
                Assert.False(ThirdCardRule.PlayerDraws(natural, other));
                Assert.False(ThirdCardRule.PlayerDraws(other, natural));
                Assert.False(ThirdCardRule.BankerDraws(natural, other, null));
                Assert.False(ThirdCardRule.BankerDraws(other, natural, null));
                Assert.False(ThirdCardRule.BankerDraws(other, natural, Card.Of(5, Suit.Club)));
            }
        }
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(7, false)]
    public void The_player_draws_on_0_to_5_and_stands_on_6_or_7(int player, bool draws)
    {
        for (var banker = 0; banker <= 7; banker++)
        {
            Assert.Equal(draws, ThirdCardRule.PlayerDraws(player, banker));
        }
    }

    [Fact]
    public void A_banker_facing_a_player_who_stood_draws_on_0_to_5()
    {
        foreach (var player in new[] { 6, 7 })
        {
            for (var banker = 0; banker <= 7; banker++)
            {
                Assert.Equal(banker <= 5, ThirdCardRule.BankerDraws(player, banker, null));
            }
        }
    }

    /// <summary>
    /// Banker 0–7 (rows) against the Player's third card counting 0–9 (columns): 1 draws, 0 stands. Row 3 "khác 8", row 4
    /// "2, 3, 4, 5, 6, 7", row 5 "4, 5, 6, 7", row 6 "6, 7", row 7 "Không rút".
    /// </summary>
    private static readonly string[] Tableau =
    [
        "1111111111", // 0
        "1111111111", // 1
        "1111111111", // 2
        "1111111101", // 3
        "0011111100", // 4
        "0000111100", // 5
        "0000001100", // 6
        "0000000000", // 7
    ];

    [Fact]
    public void A_banker_facing_a_player_who_drew_follows_the_tableau_by_the_third_cards_points()
    {
        var checkedCells = 0;
        for (var banker = 0; banker <= 7; banker++)
        {
            for (var rank = 1; rank <= 13; rank++)
            {
                var third = Card.Of(rank, Suit.Spade);
                var expected = Tableau[banker][third.Points] == '1';
                for (var player = 0; player <= 5; player++)
                {
                    Assert.Equal(expected, ThirdCardRule.BankerDraws(player, banker, third));
                    checkedCells++;
                }
            }
        }

        // Guard: the loop saw every cell (8 bankers × 13 ranks × 6 players).
        Assert.Equal(8 * 13 * 6, checkedCells);
    }

    [Fact]
    public void A_ten_or_face_card_drawn_by_the_player_counts_nothing_for_the_banker()
    {
        // Banker 3 draws unless the Player's third counts 8: a king counts 0 — draws. Banker 4 needs 2–7: a queen — stands.
        Assert.True(ThirdCardRule.BankerDraws(0, 3, Card.Of(13, Suit.Heart)));
        Assert.False(ThirdCardRule.BankerDraws(0, 3, Card.Of(8, Suit.Heart)));
        Assert.False(ThirdCardRule.BankerDraws(0, 4, Card.Of(12, Suit.Heart)));
    }

    [Fact]
    public void Points_out_of_0_to_9_cannot_be_asked()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ThirdCardRule.IsNatural(10));
        Assert.Throws<ArgumentOutOfRangeException>(() => ThirdCardRule.PlayerDraws(-1, 0));
    }
}
