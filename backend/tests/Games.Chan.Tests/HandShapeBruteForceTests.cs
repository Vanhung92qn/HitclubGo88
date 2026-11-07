namespace Games.Chan.Tests;

/// <summary>
/// <see cref="HandShape"/> against a search that knows nothing about ranks: take the lowest card, pair it with every card it
/// pairs with, recurse. 200,000 hands: half dealt at random from a shuffled deck (almost never complete), half built from
/// random pairs and then one card swapped about half the time (complete or one card off).
/// </summary>
public sealed class HandShapeBruteForceTests
{
    private const int Hands = 200_000;

    // The rule restated here, not read from the code under test (help picture IMG-HD4: 10 pairs, at least 6 same pairs).
    private const int CardsToWin = 20;

    private const int SamePairsToWin = 6;

    [Fact]
    public void Shapes_match_a_blind_search_on_200000_hands()
    {
        var random = new Random(408);
        var complete = 0;
        var wins = 0;
        var waiting = 0;
        for (var i = 0; i < Hands; i++)
        {
            var hand = i % 2 == 0 ? Dealt(random, random.Next(0, 21)) : Built(random);

            var expected = Search(hand.Select(face => face.Value).Order().ToList());
            var actual = HandShape.Arrangements(hand).Select(Key).ToHashSet();
            Assert.True(expected.SetEquals(actual), $"hand {string.Join(',', hand.Order())}: expected {expected.Count} arrangements, got {actual.Count}");

            var mostExpected = expected.Count == 0 ? (int?)null : expected.Max(key => key.Split(' ').Count(pair => pair.Split(':') is [var a, var b] && a == b));
            Assert.Equal(mostExpected, HandShape.MostSamePairs(hand));

            var winExpected = hand.Count == CardsToWin && mostExpected >= SamePairsToWin;
            Assert.Equal(winExpected, HandShape.IsWin(LaidPairs.None, hand));
            complete += expected.Count > 0 ? 1 : 0;
            wins += winExpected ? 1 : 0;

            if (hand.Count == CardsToWin - 1)
            {
                var waits = HandShape.WaitingFor(LaidPairs.None, hand);
                for (var face = 0; face < Face.Count; face++)
                {
                    var withIt = hand.Append(new Face(face)).ToList();
                    var canHold = withIt.Count(card => card.Value == face) <= Card.CopiesPerFace;
                    var shouldWait = canHold && Search(withIt.Select(card => card.Value).Order().ToList()) is { Count: > 0 } found
                                     && found.Max(key => key.Split(' ').Count(pair => pair.Split(':') is [var a, var b] && a == b)) >= SamePairsToWin;
                    Assert.Equal(shouldWait, waits.Contains(new Face(face)));
                }

                waiting += waits.Count > 0 ? 1 : 0;
            }
        }

        // The check saw both sides of every question (a blind spot would pass a wrong shape).
        Assert.True(complete > 10_000, $"only {complete} complete hands");
        Assert.True(wins > 3_000, $"only {wins} winning hands");
        Assert.True(waiting > 3_000, $"only {waiting} waiting hands");
    }

    /// <summary>Every complete pairing of sorted face values, each as a canonical key (pairs sorted, space-joined).</summary>
    private static HashSet<string> Search(List<int> faces)
    {
        var found = new HashSet<string>();
        Recurse(faces, [], found);
        return found;
    }

    private static void Recurse(List<int> left, List<(int, int)> pairs, HashSet<string> found)
    {
        if (left.Count == 0)
        {
            found.Add(string.Join(' ', pairs.Order().Select(pair => $"{pair.Item1}:{pair.Item2}")));
            return;
        }

        var first = left[0];
        var tried = new HashSet<int>();
        for (var i = 1; i < left.Count; i++)
        {
            var other = left[i];
            if (!tried.Add(other) || !BlindPairs(first, other))
            {
                continue;
            }

            var rest = new List<int>(left);
            rest.RemoveAt(i);
            rest.RemoveAt(0);
            pairs.Add((Math.Min(first, other), Math.Max(first, other)));
            Recurse(rest, pairs, found);
            pairs.RemoveAt(pairs.Count - 1);
        }
    }

    /// <summary>The pairing rule restated from the client's numbering alone: same face, or same rank (face % 8) in another suit, never Chi Chi (24).</summary>
    private static bool BlindPairs(int a, int b) => a == b || (a != 24 && b != 24 && a % 8 == b % 8);

    private static string Key(Arrangement arrangement) =>
        string.Join(' ', arrangement.Pairs.Select(pair => (pair.First.Value, pair.Second.Value)).Order().Select(pair => $"{pair.Item1}:{pair.Item2}"));

    private static List<Face> Dealt(Random random, int size) =>
        Card.Deck.OrderBy(_ => random.Next()).Take(size).Select(card => card.Face).ToList();

    private static List<Face> Built(Random random)
    {
        var left = Enumerable.Repeat(Card.CopiesPerFace, Face.Count).ToArray();
        var hand = new List<Face>();
        var pairs = random.Next(8, 11);
        while (hand.Count < 2 * pairs)
        {
            var a = random.Next(Face.Count);
            var b = random.Next(2) == 0 ? a : (a == 24 ? 24 : ((a % 8) + (8 * random.Next(3))));
            if (left[a] == 0 || left[b] == 0 || (a == b && left[a] < 2))
            {
                continue;
            }

            left[a]--;
            left[b]--;
            hand.Add(new Face(a));
            hand.Add(new Face(b));
        }

        // A tenth pair short or one card swapped: complete, one off, or waiting.
        if (random.Next(2) == 0 && hand.Count > 0)
        {
            hand.RemoveAt(random.Next(hand.Count));
        }

        if (random.Next(2) == 0 && hand.Count > 0)
        {
            var at = random.Next(hand.Count);
            left[hand[at].Value]++;
            var replacement = Enumerable.Range(0, Face.Count).Where(face => left[face] > 0).OrderBy(_ => random.Next()).First();
            left[replacement]--;
            hand[at] = new Face(replacement);
        }

        return hand;
    }
}
