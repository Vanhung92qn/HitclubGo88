using System.Security.Cryptography;
using System.Text.Json;
using Games.MauBinh.FlatScoops;

namespace Games.MauBinh.Tests;

/// <summary>
/// The rules against the CLIENT's own rule code. The client prints the label of every row from its own score, says
/// "Binh Lủng" and shows BÁO BINH from its own code: a server one branch off contradicts the screen, and no error says so.
/// tools/maubinh-diff runs the shipped <c>binh</c> bundle headless and freezes its verdicts into <c>TestData</c> (CI has
/// neither the client nor Node):
/// <list type="bullet">
/// <item>the score of EVERY row there is — 2,598,960 five-card and 22,100 three-card sets — as a SHA-256 and a histogram;</item>
/// <item>the comparisons and the hand verdicts on seeded streams this test rebuilds bit for bit (<see cref="TestGenerator"/>);</item>
/// <item>hands built to be, or nearly be, a Mậu Binh, judged line by line.</item>
/// </list>
/// Re-freeze after a client change with <c>node tools/maubinh-diff/maubinh-diff.mjs freeze …</c>: the module hashes
/// below change with it — on purpose, so re-baselining is a decision somebody reads in a diff.
/// </summary>
public sealed class ClientOracleTests
{
    /// <summary>The view module and the card module the frozen verdicts were made from (client commit 4efa9553).</summary>
    private const string FrozenViewModuleSha256 = "87879c7cec5761f19eb28d71e02204bd6b12ffd2481e9f8137bdc06f902027b2";
    private const string FrozenCardModuleSha256 = "c1a83452d0e259d001a47aab13fe1c405e133465f1c4fbfd9e460bd936e5a510";

    private static readonly string Directory = Path.Combine(AppContext.BaseDirectory, "TestData");

    private static readonly Lazy<JsonElement> Oracle = new(() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(Directory, "client-oracle.json"))).RootElement);

    [Fact]
    public void The_frozen_verdicts_are_of_the_client_code_this_test_names()
    {
        var modules = Oracle.Value.GetProperty("modules");
        Assert.Equal(FrozenViewModuleSha256, modules.GetProperty("AloneBinhFullScreenGameView.ts").GetString());
        Assert.Equal(FrozenCardModuleSha256, modules.GetProperty("MauBinh_CardLib.ts").GetString());
        Assert.Equal("maubinh-diff oracle v1", Oracle.Value.GetProperty("format").GetString());
    }

    [Fact]
    public void Every_five_card_row_scores_as_the_client_scores_it()
    {
        var digest = new Digest();
        var row = new Card[5];
        foreach (var set in Combinations(Card.DeckSize, 5))
        {
            for (var i = 0; i < 5; i++)
            {
                row[i] = new Card(set[i]);
            }

            digest.AddMark(ClientRules.Mark(row));
        }

        digest.AssertIs(Oracle.Value.GetProperty("fiveCardMarks"), expectedCount: 2_598_960);
        // It saw real data: the eight straight flushes the client scores 558 (A-2-3-4-5 and 10-J-Q-K-A of each suit).
        Assert.Equal(8, digest.CountOf(558));
    }

    [Fact]
    public void Every_three_card_row_scores_as_the_client_scores_it()
    {
        var digest = new Digest();
        var row = new Card[3];
        foreach (var set in Combinations(Card.DeckSize, 3))
        {
            for (var i = 0; i < 3; i++)
            {
                row[i] = new Card(set[i]);
            }

            digest.AddMark(ClientRules.Mark(row));
        }

        digest.AssertIs(Oracle.Value.GetProperty("threeCardMarks"), expectedCount: 22_100);
        Assert.Equal(4, digest.CountOf(218)); // three aces
    }

    /// <summary>One generator, consumed in the tool's order: pairs of five, pairs of three, shuffled hands, nearly sorted hands.</summary>
    [Fact]
    public void The_client_comparisons_and_hand_verdicts_on_the_seeded_streams()
    {
        var sizes = Oracle.Value.GetProperty("sizes");
        var rnd = new TestGenerator(Oracle.Value.GetProperty("seed").GetInt32());

        var fives = new Digest();
        for (var i = 0; i < sizes.GetProperty("fivePairs").GetInt32(); i++)
        {
            var deck = rnd.Deck();
            fives.AddSign(ClientRules.CompareFive(Keys(deck[..5]), Keys(deck[5..10])));
        }

        var threes = new Digest();
        for (var i = 0; i < sizes.GetProperty("threePairs").GetInt32(); i++)
        {
            var deck = rnd.Deck();
            threes.AddSign(ClientRules.CompareThree(Keys(deck[..3]), Keys(deck[3..6])));
        }

        var shuffled = new Digest();
        for (var i = 0; i < sizes.GetProperty("shuffledHands").GetInt32(); i++)
        {
            shuffled.AddHand(HandVerdict(rnd.Deck()[..13]));
        }

        var nearlySorted = new Digest();
        for (var i = 0; i < sizes.GetProperty("nearlySortedHands").GetInt32(); i++)
        {
            var cs = rnd.Deck()[..13].OrderByDescending(c => new Card(c).Rank).ThenByDescending(c => c).ToArray();
            var swaps = rnd.NextBelow(4);
            for (var s = 0; s < swaps; s++)
            {
                var a = rnd.NextBelow(13);
                var b = rnd.NextBelow(13);
                (cs[a], cs[b]) = (cs[b], cs[a]);
            }

            nearlySorted.AddHand(HandVerdict(cs));
        }

        fives.AssertIs(Oracle.Value.GetProperty("fivePairs"), sizes.GetProperty("fivePairs").GetInt32());
        threes.AssertIs(Oracle.Value.GetProperty("threePairs"), sizes.GetProperty("threePairs").GetInt32());
        shuffled.AssertIs(Oracle.Value.GetProperty("shuffledHands"), sizes.GetProperty("shuffledHands").GetInt32());
        nearlySorted.AssertIs(Oracle.Value.GetProperty("nearlySortedHands"), sizes.GetProperty("nearlySortedHands").GetInt32());
    }

    [Fact]
    public void Hands_built_to_be_a_mau_binh_get_the_client_verdict_line_by_line()
    {
        var mismatches = new List<string>();
        var kinds = new Dictionary<string, int>();
        var seen = 0;
        foreach (var line in File.ReadLines(Path.Combine(Directory, "client-naturals.txt")))
        {
            if (line.StartsWith('#'))
            {
                continue;
            }

            var p = line.Split('|');
            var cs = p[1].Split(',').Select(Int).ToArray();
            var (natural, middleOverFront, backOverMiddle) = HandVerdict(cs);
            var expected = (Int(p[2]), Int(p[3]), Int(p[4]));
            if ((natural, Math.Sign(middleOverFront), Math.Sign(backOverMiddle)) != (expected.Item1, Math.Sign(expected.Item2), Math.Sign(expected.Item3)))
            {
                mismatches.Add($"{line} → server {natural}|{middleOverFront}|{backOverMiddle}");
            }

            // The public face of the same verdicts.
            var arrangement = Arrangement.Of(cs.Select(c => new Card(c)));
            Assert.Equal(expected.Item2 < 0 || expected.Item3 < 0, FlatScoopsRules.Rules.IsFouled(arrangement));
            Assert.Equal(expected.Item1 != 0, Naturals.Of(arrangement) is not null);

            kinds[$"{p[0]}:{p[2]}"] = kinds.GetValueOrDefault($"{p[0]}:{p[2]}") + 1;
            seen++;
        }

        Assert.True(mismatches.Count == 0, $"{mismatches.Count} hands differ from the client:\n{string.Join('\n', mismatches.Take(20))}");
        // It saw every kind it was built to see.
        Assert.True(seen > 30_000, $"Only {seen} hands judged.");
        foreach (var kind in new[] { "sixPairs:12", "fivePairsAndTriple:16", "oneColour:13", "dragon:14", "dragonOneSuit:14", "threeStraights:10", "threeFlushes:11" })
        {
            Assert.True(kinds.GetValueOrDefault(kind) > 0, $"No {kind} in the corpus.");
        }
    }

    private static (int Natural, int MiddleOverFront, int BackOverMiddle) HandVerdict(IReadOnlyList<int> cs)
    {
        var arrangement = Arrangement.Of(cs.Select(c => new Card(c)));
        var front = arrangement.Front.Reverse().ToArray();
        var middle = arrangement.Middle.Reverse().ToArray();
        var back = arrangement.Back.Reverse().ToArray();
        return (
            ClientRules.LocalNatural(front, middle, back),
            ClientRules.CompareFiveWithThree(ClientRules.Keys(middle), ClientRules.Keys(front)),
            ClientRules.CompareFive(ClientRules.Keys(back), ClientRules.Keys(middle)));
    }

    private static int Int(string text) => int.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    private static List<int> Keys(IEnumerable<int> codes) => ClientRules.Keys(codes.Select(c => new Card(c)));

    private static IEnumerable<int[]> Combinations(int n, int k)
    {
        var c = Enumerable.Range(0, k).ToArray();
        while (true)
        {
            yield return c;
            var i = k - 1;
            while (i >= 0 && c[i] == n - k + i)
            {
                i--;
            }

            if (i < 0)
            {
                yield break;
            }

            c[i]++;
            for (var j = i + 1; j < k; j++)
            {
                c[j] = c[j - 1] + 1;
            }
        }
    }

    // The tool's digest: the answers' bytes into one SHA-256, and a count of each answer.
    private sealed class Digest
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly SortedDictionary<int, int> _counts = [];
        private int _total;

        // One byte per hand: the local verdict's index (0, 10 … 16 → 0 … 7), then the two comparisons as 0, 1, 2.
        private static readonly int[] NaturalIndex = [0, -1, -1, -1, -1, -1, -1, -1, -1, -1, 1, 2, 3, 4, 5, 6, 7];

        public void AddMark(int mark)
        {
            Span<byte> two = stackalloc byte[2];
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(two, (short)mark);
            Add(two, mark);
        }

        public void AddSign(int value)
        {
            var b = SignByte(value);
            Add([(byte)b], b);
        }

        public void AddHand((int Natural, int MiddleOverFront, int BackOverMiddle) verdict)
        {
            var index = NaturalIndex[verdict.Natural];
            Assert.True(index >= 0, $"Unknown local verdict {verdict.Natural}.");
            var b = (index * 9) + (SignByte(verdict.MiddleOverFront) * 3) + SignByte(verdict.BackOverMiddle);
            Add([(byte)b], b);
        }

        public int CountOf(int answer) => _counts.GetValueOrDefault(answer);

        public void AssertIs(JsonElement frozen, int expectedCount)
        {
            Assert.Equal(expectedCount, _total);
            Assert.Equal(frozen.GetProperty("count").GetInt32(), _total);
            var histogram = frozen.GetProperty("histogram").EnumerateObject().ToDictionary(p => Int(p.Name), p => p.Value.GetInt32());
            var differences = histogram.Keys.Union(_counts.Keys).Order()
                .Where(k => histogram.GetValueOrDefault(k) != _counts.GetValueOrDefault(k))
                .Select(k => $"{k}: client {histogram.GetValueOrDefault(k)}, server {_counts.GetValueOrDefault(k)}")
                .ToList();
            Assert.True(differences.Count == 0, $"Answers differ from the client's:\n{string.Join('\n', differences.Take(30))}");
            Assert.Equal(frozen.GetProperty("sha256").GetString(), Convert.ToHexStringLower(_hash.GetHashAndReset()));
        }

        private static int SignByte(int value) => value > 0 ? 2 : value < 0 ? 0 : 1;

        private void Add(ReadOnlySpan<byte> bytes, int answer)
        {
            _hash.AppendData(bytes);
            _counts[answer] = _counts.GetValueOrDefault(answer) + 1;
            _total++;
        }
    }
}
