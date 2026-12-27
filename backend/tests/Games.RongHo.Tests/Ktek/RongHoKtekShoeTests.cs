using Games.RongHo.Ktek;

namespace Games.RongHo.Tests.Ktek;

/// <summary>
/// One deck, reshuffled every round: the shoe's deals are the 52 × 51 ordered pairs of two different cards, each exactly
/// once, so a draw over the indices is a draw over the deals. The tie probability this gives — 3/51, not the Dual bundle's
/// 31/415 — is what every rate in the paytable is priced off.
/// </summary>
public sealed class RongHoKtekShoeTests
{
    [Fact]
    public void The_shoe_deals_each_ordered_pair_of_two_different_cards_exactly_once()
    {
        Assert.Equal(2_652, RongHoKtekShoe.Deals);
        var seen = new HashSet<(int Dragon, int Tiger)>();
        for (var index = 0; index < RongHoKtekShoe.Deals; index++)
        {
            var coup = RongHoKtekShoe.DealAt(index);
            Assert.NotEqual(coup.DragonCard.Kind, coup.TigerCard.Kind);
            Assert.True(seen.Add((coup.DragonCard.Kind, coup.TigerCard.Kind)), $"Deal {index} came up twice.");
        }

        Assert.Equal(KtekDeals.All().Select(coup => (coup.DragonCard.Kind, coup.TigerCard.Kind)).ToHashSet(), seen);
    }

    [Fact]
    public void A_deal_index_outside_the_shoe_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoKtekShoe.DealAt(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoKtekShoe.DealAt(RongHoKtekShoe.Deals));
    }

    /// <summary>One deck: two cards of the same rank tie, and that is 156 of the 2,652 deals — 3 in 51.</summary>
    [Fact]
    public void Three_deals_in_fifty_one_are_a_tie()
    {
        var ties = KtekDeals.All().Count(coup => coup.Winner == Winner.Tie);
        Assert.Equal(156, ties);
        Assert.Equal(1_248, KtekDeals.All().Count(coup => coup.Winner == Winner.Dragon));
        Assert.Equal(1_248, KtekDeals.All().Count(coup => coup.Winner == Winner.Tiger));
        Assert.Equal(RongHoKtekShoe.Deals * 3, ties * 51);
    }

    /// <summary>The draw asks for one number below the number of deals, and deals that one.</summary>
    [Fact]
    public void A_deal_is_one_draw_over_the_deals()
    {
        Assert.Equal(RongHoKtekShoe.DealAt(0), RongHoKtekShoe.Deal(new Scripted(0)));
        Assert.Equal(RongHoKtekShoe.DealAt(2_651), RongHoKtekShoe.Deal(new Scripted(2_651)));
        Assert.Throws<InvalidOperationException>(() => RongHoKtekShoe.Deal(new Scripted(2_652)));
    }

    [Fact]
    public void A_draw_among_a_subset_takes_one_of_that_subset()
    {
        int[] indices = [7, 19, 2_000];
        Assert.Equal(RongHoKtekShoe.DealAt(19), RongHoKtekShoe.DealAmong(indices, new Scripted(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoKtekShoe.DealAmong([], new Scripted(0)));
    }
}
