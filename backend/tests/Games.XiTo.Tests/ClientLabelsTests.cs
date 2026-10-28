using static Games.XiTo.Tests.TestCards;

namespace Games.XiTo.Tests;

/// <summary>
/// The client's label of every hand — "MẬU THẦU" … "THÙNG PHÁ SẢNH", the words its page puts on its own five cards, from
/// its own shipped code (tools/xito-diff, the corpus frozen in TestData) — against <see cref="Hand.Label"/>: the label a
/// result gives a hand (<c>804.rh</c>) is the one the player saw on its own cards. All 201,376 hands; the one difference
/// is a word, not a kind: the page has no words for the highest straight flush, the result says "TPS Thượng" (rh 9).
/// </summary>
public sealed class ClientLabelsTests
{
    private const string Corpus = "TestData/client-labels.txt";

    private const int Hands = 201_376;

    /// <summary>The page's own words for a straight flush, "THÙNG PHÁ SẢNH": what it says of 10-J-Q-K-A of one suit too.</summary>
    private const int StraightFlushWords = (int)HandKind.StraightFlush;

    [Fact]
    public void The_rules_label_every_hand_as_the_client_does()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, Corpus));
        Assert.Equal("# xito-diff corpus v1", lines[0]);
        Assert.Equal($"# end {Hands}", lines[^1]);

        var labels = string.Concat(lines.Where(line => !line.StartsWith('#')));
        Assert.Equal(Hands, labels.Length);

        // The corpus holds what it is known to hold — each kind as many times as there are such hands of 32 cards, the
        // first hand A♠ A♣ A♦ A♥ 7♠ four of a kind —: a check that read nothing passes nothing.
        Assert.Equal(
            "0:53040 1:107520 2:24192 3:10752 4:4080 5:208 6:1344 7:224 8:16",
            string.Join(' ', labels.GroupBy(label => label).OrderBy(group => group.Key).Select(group => $"{group.Key}:{group.Count()}")));
        Assert.Equal('7', labels[0]);

        var differences = new List<string>();
        var royals = 0;
        var at = 0;
        foreach (var cards in EveryFive())
        {
            var hand = new Hand(cards);
            var words = hand.Label == Hand.RoyalLabel ? StraightFlushWords : hand.Label;
            royals += hand.Label == Hand.RoyalLabel ? 1 : 0;
            if (labels[at] - '0' != words)
            {
                differences.Add($"{hand}: the client says {labels[at]}, the rules {hand.Label}");
            }

            at++;
        }

        Assert.Equal(Hands, at);
        Assert.Equal(4, royals);
        Assert.True(differences.Count == 0, $"{differences.Count} hands labelled otherwise:\n{string.Join('\n', differences.Take(40))}");
    }
}
