namespace Games.TienLen.Tests;

/// <summary>
/// A second, independent oracle for the shapes: 300,114 card sets labelled by ANOTHER client's classifier — the Go88
/// client of the old system (<c>_ke-thua/CardGame-tests/du-lieu/tlmn-phanloai.txt</c>, read where it lies). The rules
/// must give every set the same label. (The port of the inherited <c>Phan_loai_trung_khit_client_Go88</c>; the labels of
/// the client this platform serves are in <see cref="ClientCorpusTests"/>.)
/// </summary>
public sealed class InheritedLabelsTests
{
    private const string DataFile = "_ke-thua/CardGame-tests/du-lieu/tlmn-phanloai.txt";

    /// <summary>The old client's names for the shapes, and how many sets of the file carry each.</summary>
    private static readonly Dictionary<string, (char Label, int Sets)> Labels = new(StringComparer.Ordinal)
    {
        ["KHONG"] = ('-', 258_614),
        ["SINGLE"] = ('1', 37_513),
        ["PAIRS"] = ('2', 2_224),
        ["THREE_OF_A_KIND"] = ('3', 97),
        ["FOUR_OF_A_KIND"] = ('4', 18),
        ["STRAIGHT"] = ('S', 1_626),
        ["THREE_PAIRS_STRAIGHT"] = ('X', 12),
        ["FOUR_PAIRS_STRAGHT"] = ('Y', 10),
    };

    [Fact]
    public void The_rules_give_every_inherited_card_set_the_label_the_Go88_client_gave_it()
    {
        var seen = Labels.Keys.ToDictionary(name => name, _ => 0, StringComparer.Ordinal);
        var differences = new List<string>();

        foreach (var line in File.ReadLines(Path.Combine(RepositoryRoot(), DataFile)))
        {
            if (line.Length == 0)
            {
                continue;
            }

            var separator = line.IndexOf('|', StringComparison.Ordinal);
            var name = line[(separator + 1)..].Trim();
            Assert.True(Labels.ContainsKey(name), $"Unknown label '{name}'.");
            var cards = CardSet.Of([.. line[..separator].Split(',').Select(code => new Card(int.Parse(code, System.Globalization.CultureInfo.InvariantCulture)))]);
            seen[name]++;
            if (ClientCorpus.LabelOf(cards) != Labels[name].Label)
            {
                differences.Add($"[{cards}]: Go88 says {name}, the rules say '{ClientCorpus.LabelOf(cards)}'");
            }
        }

        Assert.True(differences.Count == 0, string.Join('\n', differences.Take(50)));
        // The file was read whole, and every shape is in it.
        Assert.Equal(Labels.ToDictionary(l => l.Key, l => l.Value.Sets, StringComparer.Ordinal), seen);
        Assert.Equal(300_114, seen.Values.Sum());
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, DataFile)))
            {
                return directory.FullName;
            }
        }

        throw new Xunit.Sdk.XunitException($"{DataFile} was not found above {AppContext.BaseDirectory}: the inherited data has moved.");
    }
}
