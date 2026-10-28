namespace Games.Baccarat.Tests;

/// <summary>
/// The exact odds of one coup off a fresh eight-deck shoe, counted over every way the tableau can deal it — through the
/// production rules (<see cref="Coup"/>, <see cref="ThirdCardRule"/>, <see cref="Paytable"/>), by rank (a suit changes no
/// point and no pair). Pinned to counts made independently when the contract was written (docs/HOP-DONG-BACCARAT.md §9.2):
/// every ordered 6-card sequence of 416 cards is one way, so the counts are over 416·415·414·413·412·411 and exact.
/// </summary>
public sealed class OddsTests
{
    private const long Ways = 416L * 415 * 414 * 413 * 412 * 411;

    private static readonly Lazy<Dictionary<OutcomeClass, long>> ByClass = new(Count);

    [Fact]
    public void Every_way_is_counted_once()
    {
        Assert.Equal(4_998_398_275_503_360L, Ways);
        Assert.Equal(Ways, ByClass.Value.Values.Sum());
        Assert.Equal(12, ByClass.Value.Count);
    }

    [Theory]
    // Counted independently (Python, fractions) on 2026-10-28.
    [InlineData(Winner.Player, false, false, 1_906_634_336_174_080L)]
    [InlineData(Winner.Player, false, true, 177_294_219_300_864L)]
    [InlineData(Winner.Player, true, false, 134_327_962_841_088L)]
    [InlineData(Winner.Player, true, true, 12_261_764_276_224L)]
    [InlineData(Winner.Banker, false, false, 1_961_806_209_310_720L)]
    [InlineData(Winner.Banker, false, true, 136_819_378_110_464L)]
    [InlineData(Winner.Banker, true, false, 181_199_148_797_952L)]
    [InlineData(Winner.Banker, true, true, 12_427_830_218_752L)]
    [InlineData(Winner.Tie, false, false, 411_103_725_690_880L)]
    [InlineData(Winner.Tie, false, true, 31_366_077_902_848L)]
    [InlineData(Winner.Tie, true, false, 29_952_563_675_136L)]
    [InlineData(Winner.Tie, true, true, 3_205_059_204_352L)]
    public void Each_class_has_its_exact_count(Winner winner, bool playerPair, bool bankerPair, long ways)
    {
        Assert.Equal(ways, ByClass.Value[new OutcomeClass(winner, playerPair, bankerPair)]);
    }

    [Fact]
    public void The_known_eight_deck_odds_come_out()
    {
        long Sum(Func<OutcomeClass, bool> which) => ByClass.Value.Where(pair => which(pair.Key)).Sum(pair => pair.Value);

        Assert.Equal(2_230_518_282_592_256L, Sum(o => o.Winner == Winner.Player)); // 44.6247 %
        Assert.Equal(2_292_252_566_437_888L, Sum(o => o.Winner == Winner.Banker)); // 45.8597 %
        Assert.Equal(475_627_426_473_216L, Sum(o => o.Winner == Winner.Tie)); // 9.5156 %
        // A pair of the first two cards: 31 of the 415 cards left match the first one's rank.
        Assert.Equal(Ways / 415 * 31, Sum(o => o.PlayerPair));
        Assert.Equal(Ways / 415 * 31, Sum(o => o.BankerPair));
    }

    [Theory]
    // What each gate returns per coin staked, to a millionth (docs/THIET-KE-BACCARAT.md §4.1): all under 1.
    [InlineData(Gate.Player, 0.987649)]
    [InlineData(Gate.Banker, 0.989421)]
    [InlineData(Gate.Tie, 0.856404)]
    [InlineData(Gate.PlayerPair, 0.896386)]
    [InlineData(Gate.BankerPair, 0.896386)]
    public void Every_gate_returns_less_than_it_takes(Gate gate, double expected)
    {
        Int128 returned = 0;
        foreach (var (outcome, ways) in ByClass.Value)
        {
            returned += (Int128)ways * Paytable.ReturnOf(gate, outcome);
        }

        var perCoin = (double)returned / ((double)Ways * Paytable.Unit);
        Assert.Equal(expected, perCoin, 6);
        Assert.True(returned < (Int128)Ways * Paytable.Unit);
    }

    private static Dictionary<OutcomeClass, long> Count()
    {
        var left = Enumerable.Repeat(4 * Shoe.Decks, 13).ToArray();
        var counts = new Dictionary<OutcomeClass, long>();
        var card = Enumerable.Range(1, 13).Select(rank => Card.Of(rank, Suit.Club)).ToArray();

        for (var p1 = 0; p1 < 13; p1++)
        {
            var w1 = Take(p1);
            for (var b1 = 0; b1 < 13; b1++)
            {
                var w2 = Take(b1);
                for (var p2 = 0; p2 < 13; p2++)
                {
                    var w3 = Take(p2);
                    for (var b2 = 0; b2 < 13; b2++)
                    {
                        var w4 = Take(b2);
                        var four = w1 * w2 * w3 * w4;
                        var playerTwo = ThirdCardRule.PointsOf([card[p1], card[p2]]);
                        var bankerTwo = ThirdCardRule.PointsOf([card[b1], card[b2]]);
                        if (ThirdCardRule.PlayerDraws(playerTwo, bankerTwo))
                        {
                            for (var p3 = 0; p3 < 13; p3++)
                            {
                                var w5 = Take(p3);
                                if (ThirdCardRule.BankerDraws(playerTwo, bankerTwo, card[p3]))
                                {
                                    for (var b3 = 0; b3 < 13; b3++)
                                    {
                                        Add([card[p1], card[p2], card[p3]], [card[b1], card[b2], card[b3]], four * w5 * left[b3]);
                                    }
                                }
                                else
                                {
                                    Add([card[p1], card[p2], card[p3]], [card[b1], card[b2]], four * w5 * (Shoe.Size - 5));
                                }

                                left[p3]++;
                            }
                        }
                        else if (ThirdCardRule.BankerDraws(playerTwo, bankerTwo, null))
                        {
                            for (var b3 = 0; b3 < 13; b3++)
                            {
                                Add([card[p1], card[p2]], [card[b1], card[b2], card[b3]], four * left[b3] * (Shoe.Size - 5));
                            }
                        }
                        else
                        {
                            Add([card[p1], card[p2]], [card[b1], card[b2]], four * (Shoe.Size - 4) * (Shoe.Size - 5));
                        }

                        left[b2]++;
                    }

                    left[p2]++;
                }

                left[b1]++;
            }

            left[p1]++;
        }

        return counts;

        long Take(int rank) => left[rank]--;

        // A coup the tableau would not deal throws here: every way counted is one the rules deal.
        void Add(Card[] player, Card[] banker, long ways)
        {
            var outcome = OutcomeClass.Of(new Coup(player, banker));
            counts[outcome] = counts.GetValueOrDefault(outcome) + ways;
        }
    }
}
