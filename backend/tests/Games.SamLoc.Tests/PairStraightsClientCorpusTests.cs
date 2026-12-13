using System.Globalization;
using System.Numerics;
using System.Text;
using Games.SamLoc.PairStraights;
using static Games.SamLoc.Tests.TestCards;

namespace Games.SamLoc.Tests;

/// <summary>
/// The PairStraights rules against the gen-B client's own code (Go88, Hitclub: bundle <c>samlocremake</c>), on a corpus that
/// tools/sam-diff/go88-recommend.mjs made by running that code: for each (table, hand), what the client suggests (G), what its
/// PLAY button sends of the cards it leaves lit (B), and, when the seat leads, every pick it sends. The rules' answer (R) is
/// <see cref="Round.CheckPlay"/> on every subset of the hand. Held to:
/// <list type="bullet">
/// <item>G ⊆ R — the rules take every play the client suggests;</item>
/// <item>R ⊆ B — a player can send every play the rules take, so a bot plays nothing a person could not;</item>
/// <item>every play of B the rules refuse is a known one, with its named refusal (<see cref="Expected"/>); any other fails;</item>
/// <item>leading, R = B.</item>
/// </list>
/// The corpus is 8,000 random tables, then 17 built ones: hands that win at the deal, the only ones on which the client sends a
/// pair straight the rules refuse. CI has neither the clients nor Node, so the corpus is frozen in TestData/go88-recommend.txt.
/// A new client build is checked against it with the machine's <c>check</c> mode; Hitclub gives the same lines.
/// </summary>
public sealed class PairStraightsClientCorpusTests
{
    private static readonly string FrozenCorpus = Path.Combine(AppContext.BaseDirectory, "TestData", "go88-recommend.txt");

    private static readonly SamLocRules Rules = PairStraightsRules.Rules;

    /// <summary>The plays the client sends and the rules refuse, each an exact predicate.</summary>
    private enum Expected
    {
        /// <summary>
        /// One card on a single two: against a two the client lights the fours of a kind, and its PLAY button checks nothing when
        /// one card goes on one card (SamLocRemakeController.ts:1162-1164), so a card of a lit four goes alone. The rules refuse it
        /// (<see cref="MoveRefusal.DoesNotBeat"/>).
        /// </summary>
        OneCardOnASingleTwo,

        /// <summary>
        /// Four pairs in a row from the lowest rank of the three pairs on the table, refused
        /// (<see cref="MoveRefusal.FourPairStraightFromTheTablesLowestPair"/>), sent from five pairs in a row from the rank below:
        /// the client suggests the four pairs from the rank below whole, which lights the table's lowest rank. Ten cards of five
        /// pairs win at the deal (<see cref="InstantWinKind.FivePairs"/>), so no such hand reaches a table.
        /// </summary>
        FourPairsFromTheTablesLowestPair,

        /// <summary>
        /// Q-Q-K-K-A-A-2-2 on lower three pairs, refused (<see cref="MoveRefusal.FourPairStraightWithTwosOnLowerThreePairs"/>), sent
        /// from the four twos and the pairs Q, K, A: the client suggests the four twos, which lights them. The four twos win at
        /// the deal (<see cref="InstantWinKind.FourTwos"/>), so no such hand reaches a table.
        /// </summary>
        QueenToTwoWithTheFourTwos,
    }

    [Fact]
    public void The_rules_take_every_play_the_client_suggests_and_nothing_a_player_cannot_send()
    {
        var report = new StringBuilder();
        var trials = new long[Enum.GetValues<CombinationKind>().Length + 1];
        var suggested = new long[Enum.GetValues<CombinationKind>().Length + 1];
        var taken = new long[Enum.GetValues<CombinationKind>().Length + 1];
        var expected = new long[Enum.GetValues<Expected>().Length];
        var named = new SortedDictionary<MoveRefusal, long>
        {
            [MoveRefusal.ThreePairStraightWithTwos] = 0,
            [MoveRefusal.FourPairStraightWithTwosOnLowerThreePairs] = 0,
            [MoveRefusal.FourPairStraightFromTheTablesLowestPair] = 0,
        };
        var unexpected = new List<string>();
        var lines = 0;
        foreach (var line in File.ReadLines(FrozenCorpus).Where(line => line.StartsWith("T ", StringComparison.Ordinal)))
        {
            lines++;
            var parts = line.Split(' ');
            var onTable = Rules.Classify(CardsOf(parts[1])) ?? throw new InvalidDataException($"A table the rules do not play: {line}");
            var hand = CardsOf(parts[2]).ToArray();
            var lit = int.Parse(parts[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var button = parts[4] == "1";
            var g = MasksOf(parts[6]);
            var b = MasksOf(parts[8]);
            trials[(int)onTable.Kind]++;

            // The client's own bookkeeping, as the corpus says it: the lit cards are those of its suggestions, and the button is on
            // when there is one.
            Assert.Equal(g.Aggregate(0, (all, mask) => all | mask), lit);
            Assert.Equal(g.Count > 0, button);

            foreach (var mask in g)
            {
                var play = Subset(hand, mask);
                if (Round.CheckPlay(Rules, onTable, play) is { } refusal)
                {
                    unexpected.Add($"suggested, refused {refusal}: {Text(play)} on {Text(onTable.Cards)}");
                }

                suggested[(int)Rules.Classify(play)!.Kind]++;
            }

            for (var mask = 1; mask < 1 << hand.Length; mask++)
            {
                var play = Subset(hand, mask);
                var refusal = Round.CheckPlay(Rules, onTable, play);
                var sent = b.Contains(mask);
                if (refusal is null)
                {
                    taken[(int)Rules.Classify(play)!.Kind]++;
                    if (!sent)
                    {
                        unexpected.Add($"taken, not sent: {Text(play)} on {Text(onTable.Cards)} (hand {Text(CardSet.Of(hand))}, lit {Text(Subset(hand, lit))})");
                    }
                }
                else
                {
                    if (named.TryGetValue(refusal.Value, out var count))
                    {
                        named[refusal.Value] = count + 1;
                    }

                    if (!sent)
                    {
                        continue;
                    }

                    if (onTable.IsSingleTwo && play.Count == 1 && refusal == MoveRefusal.DoesNotBeat)
                    {
                        expected[(int)Expected.OneCardOnASingleTwo]++;
                    }
                    else if (refusal == MoveRefusal.FourPairStraightFromTheTablesLowestPair && WinsAtTheDeal(hand, InstantWinKind.FivePairs)
                        && LowerFourPairsIn(CardSet.Of(hand), Rules.Classify(play)!.LowValue))
                    {
                        expected[(int)Expected.FourPairsFromTheTablesLowestPair]++;
                    }
                    else if (refusal == MoveRefusal.FourPairStraightWithTwosOnLowerThreePairs && WinsAtTheDeal(hand, InstantWinKind.FourTwos))
                    {
                        expected[(int)Expected.QueenToTwoWithTheFourTwos]++;
                    }
                    else
                    {
                        unexpected.Add($"sent, refused {refusal}: {Text(play)} on {Text(onTable.Cards)}");
                    }
                }
            }
        }

        report.AppendLine(CultureInfo.InvariantCulture, $"{lines} trials; by table kind {string.Join(", ", trials)}; suggested by kind {string.Join(", ", suggested)}; taken by kind {string.Join(", ", taken)}");
        report.AppendLine(CultureInfo.InvariantCulture, $"expected differences {string.Join(", ", expected)}; refused by name {string.Join(", ", named)}; unexpected {unexpected.Count}");
        foreach (var group in unexpected.GroupBy(Shape).OrderByDescending(group => group.Count()))
        {
            report.AppendLine(CultureInfo.InvariantCulture, $"  {group.Count()} × {group.Key}: {string.Join(" | ", group.Take(3))}");
        }

        Assert.True(unexpected.Count == 0, report.ToString());

        // It saw what it judges: every kind on the table and suggested, every difference, every refusal by name.
        Assert.Equal(8017, lines);
        Assert.All(new[] { CombinationKind.SingleCard, CombinationKind.Pair, CombinationKind.Triple, CombinationKind.FourOfAKind, CombinationKind.Straight, CombinationKind.ThreePairStraight, CombinationKind.FourPairStraight },
            kind => Assert.True(trials[(int)kind] > 500 && suggested[(int)kind] > 300, report.ToString()));
        Assert.True(expected.SequenceEqual([1104L, 8L, 54L]), report.ToString());
        Assert.True(named.Values.SequenceEqual([574L, 167L, 13L]), report.ToString());
    }

    private static bool WinsAtTheDeal(Card[] hand, InstantWinKind kind) => hand.Length == Deal.HandSize && InstantWins.Holds(CardSet.Of(hand), kind);

    // Four pairs in a row from the rank below `low`: what lights the lowest pair of four pairs from `low` for the client.
    private static bool LowerFourPairsIn(CardSet hand, int low) =>
        low > Card.LowestRank && Enumerable.Range(low - 1, 4).All(rank => hand.CountOfRank(rank) >= 2);

    [Fact]
    public void Leading_the_rules_take_exactly_what_the_client_sends()
    {
        var hands = 0;
        var picks = 0L;
        var leads = new long[Enum.GetValues<CombinationKind>().Length + 1];
        var withTwos = 0;
        var differences = new List<string>();
        foreach (var line in File.ReadLines(FrozenCorpus).Where(line => line.StartsWith("L ", StringComparison.Ordinal)))
        {
            hands++;
            var parts = line.Split(' ');
            var hand = CardsOf(parts[1]).ToArray();
            var map = Convert.FromHexString(parts[2]);
            for (var mask = 1; mask < 1 << hand.Length; mask++)
            {
                picks++;
                var play = Subset(hand, mask);
                var sent = (map[mask >> 3] & (1 << (mask & 7))) != 0;
                var refusal = Round.CheckPlay(Rules, null, play);
                if ((refusal is null) != sent)
                {
                    differences.Add($"{(sent ? $"sent, refused {refusal}" : "taken, not sent")}: {Text(play)}");
                }

                if (refusal is null)
                {
                    var kind = Rules.Classify(play)!.Kind;
                    leads[(int)kind]++;
                    withTwos += kind is CombinationKind.ThreePairStraight or CombinationKind.FourPairStraight && play.CountOfRank(Card.TwoRank) > 0 ? 1 : 0;
                }
            }
        }

        Assert.True(differences.Count == 0, $"{differences.Count} differences of {picks} picks: {string.Join(" | ", differences.Take(20))}");
        Assert.Equal(1200, hands);
        Assert.Equal(43983, leads.Sum());
        Assert.All(new[] { CombinationKind.SingleCard, CombinationKind.Pair, CombinationKind.Triple, CombinationKind.FourOfAKind, CombinationKind.Straight, CombinationKind.ThreePairStraight, CombinationKind.FourPairStraight },
            kind => Assert.True(leads[(int)kind] > 50, $"{leads[(int)kind]} leads of {kind}"));
        Assert.True(withTwos > 50, $"{withTwos} leads of pairs in a row with twos");
    }

    // A difference by what it is: the words before the cards.
    private static string Shape(string difference)
    {
        var parts = difference.Split(':');
        return parts[0];
    }

    private static CardSet CardsOf(string hex)
    {
        var bits = ulong.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var cards = new List<Card>();
        for (; bits != 0; bits &= bits - 1)
        {
            cards.Add(new Card(BitOperations.TrailingZeroCount(bits)));
        }

        return CardSet.Of([.. cards]);
    }

    // The hand is in ascending code order: bit i of a mask is the i-th smallest code, as the machine writes it.
    private static CardSet Subset(Card[] byStrength, int mask)
    {
        var byCode = byStrength.OrderBy(card => card.Code).ToArray();
        var cards = new List<Card>();
        for (var bits = (uint)mask; bits != 0; bits &= bits - 1)
        {
            cards.Add(byCode[BitOperations.TrailingZeroCount(bits)]);
        }

        return CardSet.Of([.. cards]);
    }

    private static HashSet<int> MasksOf(string list) =>
        list == "-" ? [] : [.. list.Split(',').Select(mask => int.Parse(mask, NumberStyles.HexNumber, CultureInfo.InvariantCulture))];
}
