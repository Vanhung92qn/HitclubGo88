using System.Globalization;

namespace Games.Lieng.Tests;

/// <summary>
/// The client's label of every hand — "SÁP", "LIÊNG", "BỘ ĐỘI", "n Điểm", from its own shipped code (tools/lieng-diff, the
/// corpus frozen in TestData) — against <see cref="Hand.Label"/>: the label a result gives a hand is the one the player
/// saw on its own cards. All 22,100 hands, no difference expected.
/// </summary>
public sealed class ClientLabelsTests
{
    private const string Corpus = "TestData/client-labels.txt";

    [Fact]
    public void The_rules_label_every_hand_as_the_client_does()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, Corpus));
        Assert.Equal("# lieng-diff corpus v1", lines[0]);
        Assert.Equal("# end 22100", lines[^1]);

        var hands = lines.Where(line => !line.StartsWith('#')).ToList();
        Assert.Equal(22_100, hands.Count);
        Assert.Equal(22_100, hands.Select(line => line[..line.LastIndexOf(' ')]).Distinct().Count());

        // The corpus holds what it is known to hold (A♠ A♣ A♦; Q♦ K♦ A♦; K♠ A♠ 2♠): a check that read nothing passes nothing.
        Assert.Contains("0 1 2 S", hands);
        Assert.Contains("2 46 50 L", hands);
        Assert.Contains("0 4 48 3", hands);

        var differences = new List<string>();
        foreach (var line in hands)
        {
            var parts = line.Split(' ');
            var hand = Hand.Of(Card(parts[0]), Card(parts[1]), Card(parts[2]));
            var label = hand.Label switch
            {
                Hand.TripleLabel => "S",
                Hand.StraightLabel => "L",
                Hand.PicturesLabel => "B",
                var points => points.ToString(CultureInfo.InvariantCulture),
            };
            if (label != parts[3])
            {
                differences.Add($"{hand}: the client says {parts[3]}, the rules {label}");
            }
        }

        Assert.True(differences.Count == 0, $"{differences.Count} hands labelled otherwise:\n{string.Join('\n', differences.Take(40))}");
    }

    private static Card Card(string code) => new(int.Parse(code, CultureInfo.InvariantCulture));
}
