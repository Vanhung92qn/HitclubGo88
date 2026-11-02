using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Games.Slots.MiniPoker;

namespace Games.Slots.Tests;

/// <summary>
/// The server's rank of every five against the name the CLIENT gives it (docs/HOP-DONG-MINI-SLOT.md §5.1): the client reads the
/// five cards itself and shows that name beside what the server pays. Taken from its shipped code by tools/minipoker-diff (CI
/// has neither the client repository nor Node) and kept as the SHA-256 of the letters in one string; here the server's letters
/// are made in the same order and must hash the same.
/// </summary>
public sealed class ClientLabelsTests
{
    private static readonly string Corpus = Path.Combine(AppContext.BaseDirectory, "TestData", "minipoker-client-labels.txt");

    [Fact]
    public void The_server_names_every_five_as_the_client_does()
    {
        var kept = File.ReadAllLines(Corpus)
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToDictionary(line => line[..line.IndexOf(' ', StringComparison.Ordinal)], line => line[(line.IndexOf(' ', StringComparison.Ordinal) + 1)..]);
        var letters = new StringBuilder(2_598_960);
        var tally = new SortedDictionary<char, int>();
        foreach (var five in Fives.All())
        {
            var letter = LetterOf(Hand.Rank(five));
            letters.Append(letter);
            tally[letter] = tally.GetValueOrDefault(letter) + 1;
        }

        Assert.Equal(kept["fives"], letters.Length.ToString(CultureInfo.InvariantCulture));
        Assert.Equal(kept["tally"], string.Join(' ', tally.Select(t => $"{t.Key}:{t.Value}")));
        Assert.Equal(kept["sha256"], Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(letters.ToString()))));
    }

    // tools/minipoker-diff's letters. The client has one name for a pair of any rank and for every straight flush.
    private static char LetterOf(HandRank rank) => rank switch
    {
        HandRank.HighCard => 'H',
        HandRank.LowPair or HandRank.JacksOrBetter => 'P',
        HandRank.TwoPair => 'T',
        HandRank.Triple => 'X',
        HandRank.Straight => 'S',
        HandRank.Flush => 'F',
        HandRank.FullHouse => 'C',
        HandRank.FourOfAKind => 'Q',
        _ => 'R',
    };
}
