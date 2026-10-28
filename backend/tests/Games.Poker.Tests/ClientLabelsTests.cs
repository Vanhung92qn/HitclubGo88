using System.Security.Cryptography;
using System.Text;

namespace Games.Poker.Tests;

/// <summary>
/// The server's kind of every five against the label the CLIENT gives it (docs/HOP-DONG-POKER.md §12): the client names its
/// own hand each time the board turns, and the result names it again from the server's <c>rh</c> — the two must agree on
/// every one of the 2,598,960 fives. The client's labels were taken from its shipped code by tools/poker-diff (CI has
/// neither the client repository nor Node) and kept as the SHA-256 of their letters in one string; here the server's
/// letters are made in the same order and must hash the same.
/// </summary>
public sealed class ClientLabelsTests
{
    private static readonly string Corpus = Path.Combine(AppContext.BaseDirectory, "TestData", "client-labels.txt");

    [Fact]
    public void The_server_names_every_five_as_the_client_does()
    {
        var kept = File.ReadAllLines(Corpus).Where(line => line.Length > 0 && !line.StartsWith('#')).ToDictionary(line => line[..line.IndexOf(' ', StringComparison.Ordinal)], line => line[(line.IndexOf(' ', StringComparison.Ordinal) + 1)..]);
        var letters = new StringBuilder(2_598_960);
        var tally = new SortedDictionary<char, int>();
        foreach (var five in TestCards.EveryFive())
        {
            var letter = LetterOf(HandEvaluator.Evaluate(five).Category);
            letters.Append(letter);
            tally[letter] = tally.GetValueOrDefault(letter) + 1;
        }

        Assert.Equal(kept["fives"], letters.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(kept["tally"], string.Join(' ', tally.Select(t => $"{t.Key}:{t.Value}")));
        Assert.Equal(kept["sha256"], Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(letters.ToString()))));
    }

    // tools/poker-diff's letters: the client names a royal flush "THÙNG PHÁ SẢNH" on its own hand (its "TPS Thượng" is the
    // result's, from rh 9).
    private static char LetterOf(HandCategory kind) => kind switch
    {
        HandCategory.HighCard => 'H',
        HandCategory.Pair => 'P',
        HandCategory.TwoPair => 'T',
        HandCategory.Triple => 'X',
        HandCategory.Straight => 'S',
        HandCategory.Flush => 'F',
        HandCategory.FullHouse => 'C',
        HandCategory.FourOfAKind => 'Q',
        _ => 'R',
    };
}
