namespace Games.XiDach.Tests;

/// <summary>The cards as the client names and draws them (docs/lich-su/HOP-DONG-XI-HOANG-GIA.md §2).</summary>
public sealed class CardTests
{
    /// <summary>The client's CARDS_CODE, copied from Config3966.ts:393: its index is the card's.</summary>
    private static readonly string[] ClientCodes =
    [
        "AC", "2C", "3C", "4C", "5C", "6C", "7C", "8C", "9C", "MC", "JC", "QC", "KC",
        "AR", "2R", "3R", "4R", "5R", "6R", "7R", "8R", "9R", "MR", "JR", "QR", "KR",
        "AH", "2H", "3H", "4H", "5H", "6H", "7H", "8H", "9H", "MH", "JH", "QH", "KH",
        "AB", "2B", "3B", "4B", "5B", "6B", "7B", "8B", "9B", "MB", "JB", "QB", "KB",
    ];

    [Fact]
    public void Every_index_has_the_code_the_client_reads_at_that_index()
    {
        Assert.Equal(Card.Count, ClientCodes.Length);
        for (var index = 0; index < Card.Count; index++)
        {
            var card = new Card(index);
            Assert.Equal(ClientCodes[index], card.Code);
            Assert.Equal(card, Card.Parse(ClientCodes[index]));
        }
    }

    /// <summary>The skins of anim_nanbai.json: card_00 heart_a, card_12 heart_k, card_13 diamond_a, card_26 club_a, card_39 spade_a, card_51 spade_k.</summary>
    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(12, 13, 0)]
    [InlineData(13, 1, 1)]
    [InlineData(26, 1, 2)]
    [InlineData(39, 1, 3)]
    [InlineData(51, 13, 3)]
    public void The_index_is_the_suit_times_thirteen_plus_the_rank_less_one(int index, int rank, int suit)
    {
        var card = new Card(index);
        Assert.Equal((rank, suit), (card.Rank, card.Suit));
        Assert.Equal(card, Card.Of(rank, suit));
    }

    [Fact]
    public void Ten_jack_queen_and_king_count_ten_and_are_ten_valued()
    {
        for (var rank = 2; rank <= 9; rank++)
        {
            Assert.Equal(rank, Card.Of(rank, 0).FacePoints);
            Assert.False(Card.Of(rank, 0).IsTenValued);
        }

        foreach (var rank in new[] { 10, 11, 12, 13 })
        {
            Assert.Equal(10, Card.Of(rank, 1).FacePoints);
            Assert.True(Card.Of(rank, 1).IsTenValued);
        }

        Assert.True(Card.Parse("AB").IsAce);
        Assert.Throws<InvalidOperationException>(() => Card.Parse("AB").FacePoints);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("10C")]
    [InlineData("ac")]
    [InlineData("TC")]
    [InlineData("AX")]
    [InlineData("1C")]
    public void Anything_else_is_no_card(string? code)
    {
        Assert.False(Card.TryParse(code, out _));
        Assert.Throws<FormatException>(() => Card.Parse(code ?? string.Empty));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(52)]
    public void An_index_outside_the_deck_is_refused(int index) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Card(index));
}

/// <summary>One deck, each card drawn when needed among those not out.</summary>
public sealed class DeckTests
{
    [Fact]
    public void A_draw_takes_the_pick_th_card_left_in_index_order()
    {
        var used = new[] { new Card(0), new Card(1), new Card(5) };
        Assert.Equal(new Card(2), Deck.Draw(used, new ScriptedRandom(0)));
        Assert.Equal(new Card(6), Deck.Draw(used, new ScriptedRandom(3)));
        Assert.Equal(new Card(51), Deck.Draw(used, new ScriptedRandom(48)));
    }

    [Fact]
    public void Fifty_two_draws_empty_the_deck_with_every_card_once()
    {
        var used = new List<Card>();
        var draw = Deck.Drawer(used, new SeededRandom(7));
        for (var i = 0; i < Card.Count; i++)
        {
            draw(used);
        }

        Assert.Equal(Card.Count, used.Distinct().Count());
        Assert.Throws<InvalidOperationException>(() => Deck.Draw(used, new SeededRandom(1)));
    }

    [Fact]
    public void A_card_out_twice_or_a_pick_outside_the_cards_left_is_refused()
    {
        Assert.Throws<InvalidOperationException>(() => Deck.Draw([new Card(3), new Card(3)], new ScriptedRandom(0)));
        Assert.Throws<InvalidOperationException>(() => Deck.Draw([new Card(3)], new ScriptedRandom(51)));
        Assert.Throws<InvalidOperationException>(() => Deck.Draw([], new ScriptedRandom(-1)));
    }

    [Fact]
    public void Each_card_left_is_drawn_about_as_often()
    {
        var counts = new int[Card.Count];
        var used = new[] { new Card(0), new Card(13) };
        var random = new SeededRandom(11);
        const int Draws = 50_000;
        for (var i = 0; i < Draws; i++)
        {
            counts[Deck.Draw(used, random).Index]++;
        }

        Assert.Equal(0, counts[0]);
        Assert.Equal(0, counts[13]);
        var expected = Draws / 50.0;
        Assert.All(counts.Where((_, index) => index is not 0 and not 13), count => Assert.InRange(count, expected * 0.85, expected * 1.15));
    }
}
