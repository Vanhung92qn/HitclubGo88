namespace Games.Baccarat.Tests;

/// <summary>
/// The exact odds of one coup off a fresh shoe, counted over every way the tableau can deal it — through the production
/// rules (<see cref="Coup"/>, <see cref="ThirdCardRule"/>, <see cref="Paytable"/>), by rank (a suit changes no point and no
/// pair). Every ordered 6-card sequence of the shoe is one way, so a count over N·(N−1)·…·(N−5) is exact.
/// <para>
/// 🔴 Counted for EVERY deck count a version deals (<see cref="BaccaratVariants.DecksOf"/>), because the deck count moves the
/// odds and therefore what a rate returns: a pair is 7.4699 % of coups out of eight decks but 5.8824 % out of one. Kim Tài's
/// eight-deck counts are pinned as they were when the contract was written (docs/HOP-DONG-BACCARAT.md §9.2); Classic's
/// one-deck ones were counted independently (Python, fractions) on 2026-12-28 and agree with the lead's table.
/// </para>
/// </summary>
public sealed class OddsTests
{
    private const int EightDecks = 8;
    private const int OneDeck = 1;

    private static readonly Dictionary<int, Lazy<Dictionary<OutcomeClass, long>>> ByDecks = new()
    {
        [EightDecks] = new(() => Count(EightDecks)),
        [OneDeck] = new(() => Count(OneDeck)),
    };

    /// <summary>Every ordered six of a fresh shoe of <paramref name="decks"/> decks.</summary>
    private static long WaysOf(int decks)
    {
        long ways = 1;
        for (var taken = 0; taken < 6; taken++)
        {
            ways *= Shoe.SizeOf(decks) - taken;
        }

        return ways;
    }

    [Theory]
    [InlineData(EightDecks, 4_998_398_275_503_360L)]
    [InlineData(OneDeck, 14_658_134_400L)]
    public void Every_way_is_counted_once(int decks, long ways)
    {
        Assert.Equal(ways, WaysOf(decks));
        Assert.Equal(ways, ByDecks[decks].Value.Values.Sum());
        Assert.Equal(12, ByDecks[decks].Value.Count);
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
    public void Each_class_has_its_exact_count_out_of_eight_decks(Winner winner, bool playerPair, bool bankerPair, long ways)
    {
        Assert.Equal(ways, ByDecks[EightDecks].Value[new OutcomeClass(winner, playerPair, bankerPair)]);
    }

    [Fact]
    public void The_known_eight_deck_odds_come_out()
    {
        var byClass = ByDecks[EightDecks].Value;
        var ways = WaysOf(EightDecks);
        long Sum(Func<OutcomeClass, bool> which) => byClass.Where(pair => which(pair.Key)).Sum(pair => pair.Value);

        Assert.Equal(2_230_518_282_592_256L, Sum(o => o.Winner == Winner.Player)); // 44.6247 %
        Assert.Equal(2_292_252_566_437_888L, Sum(o => o.Winner == Winner.Banker)); // 45.8597 %
        Assert.Equal(475_627_426_473_216L, Sum(o => o.Winner == Winner.Tie)); // 9.5156 %
        // A pair of the first two cards: 31 of the 415 cards left match the first one's rank.
        Assert.Equal(ways / 415 * 31, Sum(o => o.PlayerPair));
        Assert.Equal(ways / 415 * 31, Sum(o => o.BankerPair));
    }

    [Fact]
    public void One_deck_moves_every_gate_and_the_pairs_most()
    {
        var byClass = ByDecks[OneDeck].Value;
        var ways = WaysOf(OneDeck);
        long Sum(Func<OutcomeClass, bool> which) => byClass.Where(pair => which(pair.Key)).Sum(pair => pair.Value);

        // A pair of the first two cards: 3 of the 51 cards left match the first one's rank — against 31 of 415.
        Assert.Equal(ways / 51 * 3, Sum(o => o.PlayerPair));
        Assert.Equal(ways / 51 * 3, Sum(o => o.BankerPair));
        Assert.Equal(0.058824, (double)Sum(o => o.PlayerPair) / ways, 6);
        Assert.Equal(0.093615, (double)Sum(o => o.Winner == Winner.Tie) / ways, 6);
    }

    [Theory]
    // Kim Tài, eight decks, its rates (docs/THIET-KE-BACCARAT.md §4.1): all under 1.
    [InlineData(EightDecks, Gate.Player, 0.987649)]
    [InlineData(EightDecks, Gate.Banker, 0.989421)]
    [InlineData(EightDecks, Gate.Tie, 0.856404)]
    [InlineData(EightDecks, Gate.PlayerPair, 0.896386)]
    [InlineData(EightDecks, Gate.BankerPair, 0.896386)]
    public void Kim_Tai_returns_less_than_it_takes(int decks, Gate gate, double expected) =>
        Returns(decks, Paytable.KimTai, gate, expected);

    [Theory]
    // 🔴 Classic, ONE deck, the rates of its rules image. The deck count is what keeps the pair gates under 1: the same
    // "1 ăn 15" returns 1.195181 out of eight decks and 1.087379 out of two (lead 2026-12-28, the reason 3997 deals one).
    [InlineData(OneDeck, Gate.Player, 0.987136)]
    [InlineData(OneDeck, Gate.Banker, 0.989883)]
    [InlineData(OneDeck, Gate.Tie, 0.936154)]
    [InlineData(OneDeck, Gate.PlayerPair, 0.941176)]
    [InlineData(OneDeck, Gate.BankerPair, 0.941176)]
    public void Classic_returns_less_than_it_takes(int decks, Gate gate, double expected) =>
        Returns(decks, Paytable.Classic, gate, expected);

    /// <summary>
    /// What Classic's rates would return out of more decks: both pair gates pay out MORE than they take. The mutation this
    /// pins is the one that would cost real money — Classic quietly dealing the family's eight decks.
    /// </summary>
    [Fact]
    public void Classics_rates_lose_the_house_money_out_of_eight_decks()
    {
        Assert.True(PerCoin(EightDecks, Paytable.Classic, Gate.PlayerPair) > 1);
        Assert.True(PerCoin(EightDecks, Paytable.Classic, Gate.BankerPair) > 1);
        Assert.Equal(1.195181, PerCoin(EightDecks, Paytable.Classic, Gate.PlayerPair), 6);
    }

    private static void Returns(int decks, Paytable paytable, Gate gate, double expected)
    {
        var perCoin = PerCoin(decks, paytable, gate);
        Assert.Equal(expected, perCoin, 6);
        Assert.True(perCoin < 1);
    }

    private static double PerCoin(int decks, Paytable paytable, Gate gate)
    {
        Int128 returned = 0;
        foreach (var (outcome, ways) in ByDecks[decks].Value)
        {
            returned += (Int128)ways * paytable.ReturnOf(gate, outcome);
        }

        return (double)returned / ((double)WaysOf(decks) * Paytable.Unit);
    }

    private static Dictionary<OutcomeClass, long> Count(int decks)
    {
        var size = Shoe.SizeOf(decks);
        var left = Enumerable.Repeat(4 * decks, 13).ToArray();
        var counts = new Dictionary<OutcomeClass, long>();
        var card = Enumerable.Range(1, 13).Select(rank => Card.Of(rank, Suit.Club)).ToArray();

        for (var p1 = 0; p1 < 13; p1++)
        {
            long w1 = Take(p1);
            for (var b1 = 0; b1 < 13; b1++)
            {
                long w2 = Take(b1);
                for (var p2 = 0; p2 < 13; p2++)
                {
                    long w3 = Take(p2);
                    for (var b2 = 0; b2 < 13; b2++)
                    {
                        long w4 = Take(b2);
                        var four = w1 * w2 * w3 * w4;
                        var playerTwo = ThirdCardRule.PointsOf([card[p1], card[p2]]);
                        var bankerTwo = ThirdCardRule.PointsOf([card[b1], card[b2]]);
                        if (ThirdCardRule.PlayerDraws(playerTwo, bankerTwo))
                        {
                            for (var p3 = 0; p3 < 13; p3++)
                            {
                                long w5 = Take(p3);
                                if (ThirdCardRule.BankerDraws(playerTwo, bankerTwo, card[p3]))
                                {
                                    for (var b3 = 0; b3 < 13; b3++)
                                    {
                                        Add([card[p1], card[p2], card[p3]], [card[b1], card[b2], card[b3]], four * w5 * left[b3]);
                                    }
                                }
                                else
                                {
                                    Add([card[p1], card[p2], card[p3]], [card[b1], card[b2]], four * w5 * (size - 5));
                                }

                                left[p3]++;
                            }
                        }
                        else if (ThirdCardRule.BankerDraws(playerTwo, bankerTwo, null))
                        {
                            for (var b3 = 0; b3 < 13; b3++)
                            {
                                Add([card[p1], card[p2]], [card[b1], card[b2], card[b3]], four * left[b3] * (size - 5));
                            }
                        }
                        else
                        {
                            Add([card[p1], card[p2]], [card[b1], card[b2]], four * (size - 4) * (size - 5));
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

        int Take(int rank) => left[rank]--;

        // A coup the tableau would not deal throws here: every way counted is one the rules deal. A way with a card the shoe
        // no longer holds weighs nothing, so a one-deck count never deals the same card twice.
        void Add(Card[] player, Card[] banker, long ways)
        {
            if (ways == 0)
            {
                return;
            }

            var outcome = OutcomeClass.Of(new Coup(player, banker));
            counts[outcome] = counts.GetValueOrDefault(outcome) + ways;
        }
    }
}
