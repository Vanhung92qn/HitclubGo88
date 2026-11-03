using System.Globalization;

namespace Games.Blackjack.Tests;

/// <summary>
/// The rules against what the client's own shipped code said of every hand (tools/blackjack-diff, corpus TestData/client-hands.txt): the
/// count, the label (0 bust, 1 "21", 3 blackjack, -1 a plain count; AloneBlackJackPointIndicator.ts:173-180), before and after a split,
/// and the Split button. CI has neither the client nor Node; the tool's <c>check</c> says whether the corpus still speaks for a build.
/// </summary>
public sealed class ClientHandsTests
{
    private static readonly string Corpus = Path.Combine(AppContext.BaseDirectory, "TestData", "client-hands.txt");

    [Fact]
    public void Every_hand_is_counted_and_labelled_as_the_client_does()
    {
        var hands = 0;
        var pairs = 0;
        foreach (var line in File.ReadLines(Corpus))
        {
            if (line.StartsWith('#'))
            {
                continue;
            }

            var parts = line.Split(' ');
            if (parts[0] == "H")
            {
                var cards = parts[1].Split(',').Select(code => new Card(int.Parse(code, CultureInfo.InvariantCulture))).ToArray();
                Check(line, cards, parts[2], parts[3], parts[4], parts[5]);
                hands++;
            }
            else
            {
                Card[] cards = [new(int.Parse(parts[1], CultureInfo.InvariantCulture)), new(int.Parse(parts[2], CultureInfo.InvariantCulture))];
                Check(line, cards, parts[3], parts[4], parts[5], parts[6]);
                Assert.True((parts[7] == "1") == Hand.CanSplit(cards), line);
                pairs++;
            }
        }

        // It saw the file: all 52 × 52 pairs and the reachable hands, one of which is known to be there.
        Assert.Equal(2_704, pairs);
        Assert.True(hands > 1_000, $"{hands} hands");
        Assert.Contains(File.ReadLines(Corpus), line => line.StartsWith("P 0 48 21 3 1 1 0", StringComparison.Ordinal));
    }

    private static void Check(string line, Card[] cards, string points, string label, string labelAfterSplit, string blackjack)
    {
        Assert.Equal(points, Hand.Points(cards).ToString(CultureInfo.InvariantCulture));
        Assert.Equal(label, LabelOf(cards, split: false).ToString(CultureInfo.InvariantCulture));
        Assert.Equal(labelAfterSplit, LabelOf(cards, split: true).ToString(CultureInfo.InvariantCulture));
        Assert.True((blackjack == "1") == Hand.IsBlackjack(cards), line);
    }

    private static int LabelOf(Card[] cards, bool split)
    {
        var points = Hand.Points(cards);
        return points > Hand.Best ? 0 : points < Hand.Best ? -1 : Hand.IsBlackjack(cards, split) ? 3 : 1;
    }
}
