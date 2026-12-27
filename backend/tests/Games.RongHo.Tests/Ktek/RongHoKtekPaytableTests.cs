using Games.RongHo.Ktek;

namespace Games.RongHo.Tests.Ktek;

/// <summary>
/// The nineteen gates against the bundle's rules image (subgames/ktek_rng_3919/Sprites/content_info1.png) and the rates the
/// lane proposed (docs/cong/go88/HOP-DONG-RONG-HO-3919.md §2.2), over every one of the one-deck shoe's 2,652 deals. The
/// oracle below is written from the rules, not from the code under test, and the weighted sums pin each gate's
/// return-to-player as an exact fraction — a rate that drifts, or a gate that starts hitting on the wrong card, turns one of
/// these red.
/// </summary>
public sealed class RongHoKtekPaytableTests
{
    [Fact]
    public void Every_gate_on_every_deal_returns_what_the_rules_say()
    {
        var checkedGates = 0;
        foreach (var coup in KtekDeals.All())
        {
            foreach (var gate in RongHoKtekGates.All)
            {
                Assert.Equal(Oracle(gate, coup), RongHoKtekPaytable.ReturnedUnits(gate, coup));
                checkedGates++;
            }
        }

        Assert.Equal(KtekDeals.Count * 19, checkedGates);
    }

    /// <summary>
    /// What each gate returns over the whole shoe, per 2,652 stakes of one unit: the house's edge, to the unit. 26,520,000 is
    /// every stake back (RTP 100 %), so each number below IS the gate's return-to-player.
    /// </summary>
    [Theory]
    [InlineData(RongHoKtekGate.Dragon, 25_740_000L)]
    [InlineData(RongHoKtekGate.Tiger, 25_740_000L)]
    [InlineData(RongHoKtekGate.Tie, 18_720_000L)]
    [InlineData(RongHoKtekGate.DragonBlack, 25_857_000L)]
    [InlineData(RongHoKtekGate.DragonRed, 25_857_000L)]
    [InlineData(RongHoKtekGate.TigerBlack, 25_857_000L)]
    [InlineData(RongHoKtekGate.TigerRed, 25_857_000L)]
    [InlineData(RongHoKtekGate.DragonHigh, 25_704_000L)]
    [InlineData(RongHoKtekGate.DragonLow, 25_704_000L)]
    [InlineData(RongHoKtekGate.TigerHigh, 25_704_000L)]
    [InlineData(RongHoKtekGate.TigerLow, 25_704_000L)]
    [InlineData(RongHoKtekGate.DragonHeart, 25_857_000L)]
    [InlineData(RongHoKtekGate.TigerHeart, 25_857_000L)]
    [InlineData(RongHoKtekGate.DragonDiamond, 25_857_000L)]
    [InlineData(RongHoKtekGate.TigerDiamond, 25_857_000L)]
    [InlineData(RongHoKtekGate.DragonClub, 25_857_000L)]
    [InlineData(RongHoKtekGate.TigerClub, 25_857_000L)]
    [InlineData(RongHoKtekGate.DragonSpade, 25_857_000L)]
    [InlineData(RongHoKtekGate.TigerSpade, 25_857_000L)]
    public void Each_gate_returns_its_exact_share_of_the_shoe(RongHoKtekGate gate, long returnedPerShoe)
    {
        var staked = (long)KtekDeals.Count * RongHoKtekPaytable.Unit;
        Assert.Equal(26_520_000L, staked);
        Assert.Equal(returnedPerShoe, KtekDeals.All().Sum(coup => RongHoKtekPaytable.ReturnedUnits(gate, coup)));

        // Not one gate gives the player the edge: every one of the nineteen returns less than it takes.
        Assert.True(returnedPerShoe < staked);
    }

    /// <summary>A 7 loses Tài AND Xỉu: the one rule of the image that is easy to get wrong, read off the counts.</summary>
    [Fact]
    public void A_seven_loses_both_the_high_gate_and_the_low_gate()
    {
        foreach (var suit in Enum.GetValues<Suit>())
        {
            var coup = new Coup(new Card(7, suit), new Card(2, Suit.Spades));
            Assert.Equal(0, RongHoKtekPaytable.ReturnedUnits(RongHoKtekGate.DragonHigh, coup));
            Assert.Equal(0, RongHoKtekPaytable.ReturnedUnits(RongHoKtekGate.DragonLow, coup));
        }

        // 24 of the 52 cards are Tài, 24 are Xỉu, and the four sevens are neither.
        Assert.Equal(24, Enumerable.Range(0, Card.Kinds).Count(kind => Card.OfKind(kind).Rank >= RongHoKtekGates.HighFrom));
        Assert.Equal(24, Enumerable.Range(0, Card.Kinds).Count(kind => Card.OfKind(kind).Rank <= RongHoKtekGates.LowTo));
    }

    /// <summary>A refund is not a win: Rồng and Hổ get half back on a tie, and only the tie gate lights up.</summary>
    [Fact]
    public void A_tie_refunds_half_of_a_main_stake_and_wins_only_the_tie_gate()
    {
        var tie = new Coup(new Card(9, Suit.Hearts), new Card(9, Suit.Clubs));
        Assert.Equal(Winner.Tie, tie.Winner);
        Assert.Equal(5_000, RongHoKtekPaytable.ReturnedUnits(RongHoKtekGate.Dragon, tie));
        Assert.Equal(5_000, RongHoKtekPaytable.ReturnedUnits(RongHoKtekGate.Tiger, tie));
        Assert.Equal(500L, RongHoKtekPaytable.Returned(RongHoKtekGate.Dragon, tie, 1_000));

        var winning = RongHoKtekGates.Winning(tie);
        Assert.DoesNotContain((int)RongHoKtekGate.Dragon, winning);
        Assert.DoesNotContain((int)RongHoKtekGate.Tiger, winning);
        Assert.Contains((int)RongHoKtekGate.Tie, winning);
    }

    /// <summary>What the client prints after "1 ăn ": the rate string of every gate (its <c>gr</c>).</summary>
    [Fact]
    public void The_rate_string_is_what_the_gate_box_prints()
    {
        Assert.Equal("2", RongHoKtekPaytable.Rate(RongHoKtekPaytable.MainReturn));
        Assert.Equal("12", RongHoKtekPaytable.Rate(RongHoKtekPaytable.TieReturn));
        Assert.Equal("1.95", RongHoKtekPaytable.Rate(RongHoKtekPaytable.ColourReturn));
        Assert.Equal("2.1", RongHoKtekPaytable.Rate(RongHoKtekPaytable.HighLowReturn));
        Assert.Equal("3.9", RongHoKtekPaytable.Rate(RongHoKtekPaytable.SuitReturn));
    }

    /// <summary>A win pays the stake back and more; a loss pays nothing. The oracle reads the image, gate by gate.</summary>
    private static long Oracle(RongHoKtekGate gate, Coup coup)
    {
        var dragon = coup.DragonCard;
        var tiger = coup.TigerCard;
        var tie = dragon.Rank == tiger.Rank;
        var hit = gate switch
        {
            RongHoKtekGate.Dragon => dragon.Rank > tiger.Rank,
            RongHoKtekGate.Tiger => tiger.Rank > dragon.Rank,
            RongHoKtekGate.Tie => tie,
            RongHoKtekGate.DragonBlack => dragon.Suit is Suit.Spades or Suit.Clubs,
            RongHoKtekGate.DragonRed => dragon.Suit is Suit.Hearts or Suit.Diamonds,
            RongHoKtekGate.TigerBlack => tiger.Suit is Suit.Spades or Suit.Clubs,
            RongHoKtekGate.TigerRed => tiger.Suit is Suit.Hearts or Suit.Diamonds,
            RongHoKtekGate.DragonHigh => dragon.Rank is >= 8 and <= 13,
            RongHoKtekGate.DragonLow => dragon.Rank is >= 1 and <= 6,
            RongHoKtekGate.TigerHigh => tiger.Rank is >= 8 and <= 13,
            RongHoKtekGate.TigerLow => tiger.Rank is >= 1 and <= 6,
            RongHoKtekGate.DragonHeart => dragon.Suit == Suit.Hearts,
            RongHoKtekGate.TigerHeart => tiger.Suit == Suit.Hearts,
            RongHoKtekGate.DragonDiamond => dragon.Suit == Suit.Diamonds,
            RongHoKtekGate.TigerDiamond => tiger.Suit == Suit.Diamonds,
            RongHoKtekGate.DragonClub => dragon.Suit == Suit.Clubs,
            RongHoKtekGate.TigerClub => tiger.Suit == Suit.Clubs,
            RongHoKtekGate.DragonSpade => dragon.Suit == Suit.Spades,
            RongHoKtekGate.TigerSpade => tiger.Suit == Suit.Spades,
            _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate id is 1 to 19."),
        };

        if (tie && gate is RongHoKtekGate.Dragon or RongHoKtekGate.Tiger)
        {
            return 5_000;
        }

        if (!hit)
        {
            return 0;
        }

        return gate switch
        {
            RongHoKtekGate.Dragon or RongHoKtekGate.Tiger => 20_000,
            RongHoKtekGate.Tie => 120_000,
            RongHoKtekGate.DragonBlack or RongHoKtekGate.DragonRed or RongHoKtekGate.TigerBlack or RongHoKtekGate.TigerRed => 19_500,
            RongHoKtekGate.DragonHigh or RongHoKtekGate.DragonLow or RongHoKtekGate.TigerHigh or RongHoKtekGate.TigerLow => 21_000,
            _ => 39_000,
        };
    }
}
