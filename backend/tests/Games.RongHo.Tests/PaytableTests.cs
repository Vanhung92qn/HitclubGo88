namespace Games.RongHo.Tests;

/// <summary>
/// The paytable against the client's rules image (rongho/sprites/BigImages/Ig_hd.png: Rồng/Hổ 1:2, Hòa 1:10 "hoàn tiền cửa
/// khác thì hoà", colour gates 1:4) and the owner's Q1 (2026-10-28), over every pair of cards weighted by how often the shoe
/// deals it. The oracle is written from the rules, not from the code under test; the weighted sums pin each gate's
/// return-to-player as an exact fraction of the 172,640 deals (docs/THIET-KE-RONG-HO.md §3.3).
/// </summary>
public sealed class PaytableTests
{
    [Fact]
    public void Every_gate_on_every_pair_of_cards_returns_what_the_rules_say()
    {
        var checkedPairs = 0;
        foreach (var (coup, _) in Deals.AllWeighted())
        {
            foreach (var gate in Gates.All)
            {
                Assert.Equal(Oracle(gate, coup), Paytable.ReturnMultiple(gate, coup));
                checkedPairs++;
            }
        }

        Assert.Equal(52 * 52 * 7, checkedPairs);
    }

    /// <summary>Dragon, Tiger and the four colour gates return exactly what was staked over the shoe (RTP 100%); the tie
    /// gate returns 10 × 12,896 = 128,960 per 172,640 coins = 62/83.</summary>
    [Theory]
    [InlineData(Gate.Dragon, 172_640L)]
    [InlineData(Gate.Tiger, 172_640L)]
    [InlineData(Gate.DragonBlack, 172_640L)]
    [InlineData(Gate.TigerBlack, 172_640L)]
    [InlineData(Gate.DragonRed, 172_640L)]
    [InlineData(Gate.TigerRed, 172_640L)]
    [InlineData(Gate.Tie, 128_960L)]
    public void Each_gate_returns_its_exact_share_of_the_shoe(Gate gate, long returnedPer172640)
    {
        long returned = Deals.AllWeighted().Sum(deal => (long)deal.Weight * Paytable.ReturnMultiple(gate, deal.Coup));
        Assert.Equal(returnedPer172640, returned);
        Assert.Equal(172_640L, Deals.AllWeighted().Sum(deal => (long)deal.Weight));
    }

    [Fact]
    public void A_tie_pays_the_tie_gate_ten_and_hands_every_other_gate_its_stake_back()
    {
        var tie = new Coup(Card.FromWire("7s"), Card.FromWire("7h"));
        Assert.Equal(10, Paytable.ReturnMultiple(Gate.Tie, tie));
        foreach (var gate in Gates.All.Where(gate => gate != Gate.Tie))
        {
            Assert.Equal(1, Paytable.ReturnMultiple(gate, tie));
        }
    }

    [Fact]
    public void The_dragon_winning_on_a_red_card_pays_the_dragon_and_the_dragon_red_gate_only()
    {
        var coup = new Coup(Card.FromWire("kd"), Card.FromWire("as"));
        Assert.Equal(Winner.Dragon, coup.Winner);
        Assert.Equal(2, Paytable.ReturnMultiple(Gate.Dragon, coup));
        Assert.Equal(4, Paytable.ReturnMultiple(Gate.DragonRed, coup));
        foreach (var gate in new[] { Gate.Tiger, Gate.Tie, Gate.DragonBlack, Gate.TigerBlack, Gate.TigerRed })
        {
            Assert.Equal(0, Paytable.ReturnMultiple(gate, coup));
        }
    }

    [Fact]
    public void The_losers_colour_never_pays()
    {
        // The Tiger's card is black, but the Tiger lost: Hổ Đen loses (RHAnim.ts:270-271 dims both Tiger colour gates).
        var coup = new Coup(Card.FromWire("9h"), Card.FromWire("2c"));
        Assert.Equal(0, Paytable.ReturnMultiple(Gate.TigerBlack, coup));
        Assert.Equal(4, Paytable.ReturnMultiple(Gate.DragonRed, coup));
    }

    [Fact]
    public void The_highest_return_is_the_tie_gate_on_a_tie()
    {
        var most = Deals.AllWeighted().SelectMany(deal => Gates.All.Select(gate => Paytable.ReturnMultiple(gate, deal.Coup))).Max();
        Assert.Equal(Paytable.HighestReturn, most);
    }

    private static int Oracle(Gate gate, Coup coup)
    {
        var dragon = coup.DragonCard.Rank;
        var tiger = coup.TigerCard.Rank;
        if (dragon == tiger)
        {
            return gate == Gate.Tie ? 10 : 1;
        }

        var dragonWins = dragon > tiger;
        var winnerBlack = dragonWins
            ? coup.DragonCard.Suit is Suit.Spades or Suit.Clubs
            : coup.TigerCard.Suit is Suit.Spades or Suit.Clubs;
        return gate switch
        {
            Gate.Dragon => dragonWins ? 2 : 0,
            Gate.Tiger => dragonWins ? 0 : 2,
            Gate.DragonBlack => dragonWins && winnerBlack ? 4 : 0,
            Gate.DragonRed => dragonWins && !winnerBlack ? 4 : 0,
            Gate.TigerBlack => !dragonWins && winnerBlack ? 4 : 0,
            Gate.TigerRed => !dragonWins && !winnerBlack ? 4 : 0,
            _ => 0,
        };
    }
}
