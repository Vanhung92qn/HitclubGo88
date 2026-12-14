using System.Security.Cryptography;
using System.Text.Json;
using Games.MauBinh.FlatScoops;
using Games.MauBinh.ScaledScoops;
using static Games.MauBinh.Tests.TestCards;

namespace Games.MauBinh.Tests;

/// <summary>
/// The Go88 version's "Binh Lủng" (<see cref="ScaledScoopsRules.IsFouled"/>) against the Go88 CLIENT's own test: the client
/// writes "Binh lủng" over the rows while the player arranges (MauBinhController.ts:811), and the server pays a fouled hand
/// exactly when the screen said so. tools/maubinh-diff/go88-labels.mjs runs the client's MauBinhCheckCard headless and, with
/// <c>--freeze</c>, writes its verdicts into <c>TestData/go88-fouls.json</c> (CI has neither the client nor Node):
/// <list type="bullet">
/// <item>every pair of row shapes that fits in one deck — 455 three-card and 7,462 five-card shapes; the three-card row under
/// the middle, the middle under "Chi 1" — as a SHA-256 and a histogram, and the pairs where Go88 and Sunwin part, by group;</item>
/// <item>whole hands: client-naturals.txt and two seeded streams this test rebuilds bit for bit (<see cref="TestGenerator"/>),
/// the Mậu Binh the client sees and its "Binh lủng".</item>
/// </list>
/// Re-freeze after a client change with the tool's <c>--freeze</c>: the hashes below change with it, on purpose.
/// <para>
/// One place the version leaves the client on purpose (lead, 2026-12-14; docs/cong/SO-LUAT-NHOM-A.md §13.1): the help image puts
/// A-2-3-4-5 of one suit below every other straight flush, the client scores it 558 (<see cref="ScaledScoopsRules.Mark"/>). The
/// verdicts above are the client's test on the client's scores (<see cref="ScaledScoopsRules.Fouls"/>), and hold; where the image's
/// order moves one, <see cref="The_image_parts_from_the_unpatched_client_on_sixteen_pairs_of_row_shapes_and_no_more"/> counts it.
/// Re-frozen from a patched client — after its build ships, not before — that count becomes zero.
/// </para>
/// </summary>
public sealed class Go88ClientOracleTests
{
    /// <summary>The Go88 class that scores rows (scripts/T071) and the controller holding the test (subgames/maubinh/scripts/T598).</summary>
    private const string FrozenCheckCardSha256 = "2e5d2ed7be3d5822b0feb3786264520658b6219ee297850c013816df6e3aae59";
    private const string FrozenControllerSha256 = "d6402a231cf591c565f4497c36c4ff9dc640e4f3996fb32b0bc740b3a9cb41d1";

    // Four bits a rank (2 … 14): two shapes fit in one deck when no rank sums past four.
    private const ulong Threes = 0x3333333333333;
    private const ulong Eights = 0x8888888888888;

    private static readonly string Directory = Path.Combine(AppContext.BaseDirectory, "TestData");

    private static readonly Lazy<JsonElement> Oracle = new(() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(Directory, "go88-fouls.json"))).RootElement);

    // The client's local verdict (0, 10 … 16) as one digit 0 … 7, as the tool writes it.
    private static readonly int[] NaturalIndex = [0, -1, -1, -1, -1, -1, -1, -1, -1, -1, 1, 2, 3, 4, 5, 6, 7];

    [Fact]
    public void The_frozen_verdicts_are_of_the_go88_client_code_this_test_names()
    {
        var modules = Oracle.Value.GetProperty("modules");
        Assert.Equal(FrozenCheckCardSha256, modules.GetProperty("MauBinhCheckCard.ts").GetString());
        Assert.Equal(FrozenControllerSha256, modules.GetProperty("MauBinhController.ts").GetString());
        Assert.Equal("go88-labels fouls v1", Oracle.Value.GetProperty("format").GetString());
    }

    [Fact]
    public void Every_three_card_row_under_every_middle_fouls_as_the_go88_client_says()
    {
        var (threes, fives) = (Shapes(3), Shapes(5));
        Assert.Equal(Oracle.Value.GetProperty("shapes").GetProperty("three").GetInt32(), threes.Count);
        Assert.Equal(455, threes.Count);
        Assert.Equal(7_462, fives.Count);

        // The Sunwin version's half of its own test: the middle not below the three-card row.
        var seen = EveryPair(Oracle.Value.GetProperty("frontMiddle"), threes, fives, (front, middle) => ClientRules.CompareFiveWithThree(middle.Keys, front.Keys) < 0);
        Assert.Equal(3_363_100, seen);
    }

    [Fact]
    public void Every_middle_under_every_chi_1_row_fouls_as_the_go88_client_says()
    {
        var fives = Shapes(5);
        var seen = EveryPair(Oracle.Value.GetProperty("middleBack"), fives, fives, (middle, back) => ClientRules.CompareFive(back.Keys, middle.Keys) < 0);
        Assert.Equal(54_144_376, seen);
    }

    /// <summary>
    /// One generator, consumed in the tool's order: the shuffled hands, then the nearly sorted ones; client-naturals.txt before
    /// both.
    /// </summary>
    [Fact]
    public void Whole_hands_get_the_go88_client_verdict()
    {
        var corpus = new ByteDigest();
        foreach (var line in File.ReadLines(Path.Combine(Directory, "client-naturals.txt")).Where(line => !line.StartsWith('#')))
        {
            corpus.Add(Verdict(line.Split('|')[1].Split(',').Select(code => int.Parse(code, System.Globalization.CultureInfo.InvariantCulture))));
        }

        var rnd = new TestGenerator(Oracle.Value.GetProperty("seed").GetInt32());
        var shuffled = new ByteDigest();
        for (var i = 0; i < 300_000; i++)
        {
            shuffled.Add(Verdict(rnd.Deck()[..13]));
        }

        var nearlySorted = new ByteDigest();
        for (var i = 0; i < 300_000; i++)
        {
            var cs = rnd.Deck()[..13].OrderByDescending(c => new Card(c).Rank).ThenByDescending(c => c).ToArray();
            for (var swaps = rnd.NextBelow(4); swaps > 0; swaps--)
            {
                var a = rnd.NextBelow(13);
                var b = rnd.NextBelow(13);
                (cs[a], cs[b]) = (cs[b], cs[a]);
            }

            nearlySorted.Add(Verdict(cs));
        }

        corpus.AssertIs(Oracle.Value.GetProperty("naturalsFile"), 33_600);
        shuffled.AssertIs(Oracle.Value.GetProperty("shuffledHands"), 300_000);
        nearlySorted.AssertIs(Oracle.Value.GetProperty("nearlySortedHands"), 300_000);
        // It saw hands of every answer it was built to see: sound, fouled, and fouled beside a Mậu Binh.
        Assert.True(shuffled.CountOf(0) > 0 && shuffled.CountOf(1) > 0 && corpus.CountOf(11) > 0);
    }

    /// <summary>
    /// The four groups where the two clients part (docs/cong/SO-LUAT-NHOM-A.md §13.1), each by one hand: always two rows of the
    /// same score, Go88 reading the cards from the highest down with <c>soSanhMauThau</c>.
    /// </summary>
    [Theory]
    // Pair against pair, the same pair and top odd card: Sunwin compares the middle's second odd card with the pair above.
    [InlineData("Ks Kc Kd Qs Qc | 2s 3s 4d 4h 5c | 4s 4c 5s", false, true)]
    // High card against high card, the third card apart: Sunwin's "K-Q-9 equals K-Q-8" (ClientRules.CompareFive).
    [InlineData("7s 6s 4s 3s 2c | 7c 6c 5d 3c 2d | 5h 4c 2h", true, false)]
    // Two pair against two pair, the same top pair: Go88 reads the odd card among the pairs; both ways round.
    [InlineData("4s 4c 3s 3c 2s | 5s 4d 4h 2c 2d | Kh Qd 9c", true, false)]
    [InlineData("5s 4d 4h 2c 2d | 4s 4c 3s 3c 2s | Kh Qd 9c", false, true)]
    // A royal flush in the middle over A-2-3-4-5 of one suit in "Chi 1": both 558 to both clients.
    [InlineData("Ah 2h 3h 4h 5h | Ts Js Qs Ks As | 9d 7c 6d", true, false)]
    public void Where_go88_and_sunwin_part_each_server_follows_its_own_client(string hand, bool go88, bool sunwin)
    {
        var arrangement = Hand(hand);
        Assert.Equal(go88, ScaledScoopsRules.Rules.IsFouled(arrangement));
        Assert.Equal(sunwin, FlatScoopsRules.Rules.IsFouled(arrangement));
    }

    /// <summary>
    /// The two hands where the help image and the unpatched Go88 client part (lead, 2026-12-14). The first is the one that costs a
    /// player: the client shows no "Binh lủng" over an ace-to-five straight flush in "Chi 1" above a king-high one, and the server
    /// pays it as fouled. A royal flush still sits above the ace-to-five to all three.
    /// </summary>
    [Theory]
    [InlineData("As 2s 3s 4s 5s | 9h Th Jh Qh Kh | 9d 7c 6d", true, false, false)]
    [InlineData("9h Th Jh Qh Kh | As 2s 3s 4s 5s | 9d 7c 6d", false, true, true)]
    [InlineData("Ts Js Qs Ks As | Ah 2h 3h 4h 5h | 9d 7c 6d", false, false, false)]
    public void Where_the_image_and_the_unpatched_client_part_the_server_follows_the_image(string hand, bool go88, bool unpatchedClient, bool sunwin)
    {
        var arrangement = Hand(hand);
        Assert.Equal(go88, ScaledScoopsRules.Rules.IsFouled(arrangement));
        Assert.Equal(unpatchedClient, UnpatchedClientFouls(arrangement));
        Assert.Equal(sunwin, FlatScoopsRules.Rules.IsFouled(arrangement));
    }

    /// <summary>
    /// Of every pair of row shapes the frozen verdicts cover, exactly sixteen are judged otherwise under the image's order: an
    /// ace-to-five straight flush under each of the eight from 6-high to king-high (the client fouls, the server does not), and each
    /// of those eight under it (the other way). No three-card row moves; one five-card shape does.
    /// </summary>
    [Fact]
    public void The_image_parts_from_the_unpatched_client_on_sixteen_pairs_of_row_shapes_and_no_more()
    {
        var rules = ScaledScoopsRules.Rules;
        var (threes, fives) = (Shapes(3), Shapes(5));
        Assert.DoesNotContain(threes, shape => rules.Mark(shape.Cards) != shape.Mark);
        var moved = Assert.Single(fives, shape => rules.Mark(shape.Cards) != shape.Mark);
        Assert.Equal((558, ScaledScoopsRules.AceLowStraightFlushMark), (moved.Mark, rules.Mark(moved.Cards)));

        var parted = new List<string>();
        var asked = 0;
        void Walk(List<Shape> lows, List<Shape> highs)
        {
            foreach (var low in lows)
            {
                foreach (var high in highs)
                {
                    if ((low != moved && high != moved) || ((low.Counts + high.Counts + Threes) & Eights) != 0)
                    {
                        continue;
                    }

                    asked++;
                    var client = ScaledScoopsRules.Fouls(low.Mark, low.Cards, high.Mark, high.Cards);
                    var image = ScaledScoopsRules.Fouls(rules.Mark(low.Cards), low.Cards, rules.Mark(high.Cards), high.Cards);
                    if (client != image)
                    {
                        parted.Add($"{(client ? "client" : "image")} fouls {string.Join(' ', low.Cards)} under {string.Join(' ', high.Cards)}");
                    }
                }
            }
        }

        Walk(threes, fives);
        Walk(fives, fives);

        string StraightFlush(int top) => string.Join(' ', Enumerable.Range(top - 4, 5).Select(rank => Card.Of(rank, Suit.Spades)));
        var aceToFive = string.Join(' ', moved.Cards);
        Assert.Equal([.. AceToFiveSpades.Select(card => card.Code)], moved.Cards.Select(card => card.Code));
        var expected = Enumerable.Range(6, 8).SelectMany(top => new[]
        {
            $"client fouls {aceToFive} under {StraightFlush(top)}",
            $"image fouls {StraightFlush(top)} under {aceToFive}",
        });
        Assert.Equal(expected.Order(StringComparer.Ordinal), parted.Order(StringComparer.Ordinal));
        // It saw the moved shape against every row it can meet: under and over every five-card shape, under no three.
        Assert.True(asked > 455 + 7_000, $"Only {asked} pairs asked.");
    }

    private static readonly Card[] AceToFiveSpades = [.. new[] { 2, 3, 4, 5, Card.AceRank }.Select(rank => Card.Of(rank, Suit.Spades))];

    // The unpatched client's own test on its own scores: what its screen says while the player arranges.
    private static bool UnpatchedClientFouls(Arrangement arrangement)
    {
        var front = arrangement.Front.AsSpan();
        var middle = arrangement.Middle.AsSpan();
        var back = arrangement.Back.AsSpan();
        var middleMark = ClientRules.Mark(middle);
        return ScaledScoopsRules.Fouls(ClientRules.Mark(front), front, middleMark, middle)
            || ScaledScoopsRules.Fouls(middleMark, middle, ClientRules.Mark(back), back);
    }

    // Each pair of shapes that fits, the lower row first: the Go88 answer into the digest; where the two rows score the same
    // (the only pairs where the two versions can part), the Sunwin answer too, tallied by group as the tool does.
    private static long EveryPair(JsonElement frozen, List<Shape> lows, List<Shape> highs, Func<Shape, Shape, bool> sunwinFouls)
    {
        var digest = new ByteDigest();
        var asked = 0;
        var differences = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var low in lows)
        {
            foreach (var high in highs)
            {
                if (((low.Counts + high.Counts + Threes) & Eights) != 0)
                {
                    continue;
                }

                var go88 = ScaledScoopsRules.Fouls(low.Mark, low.Cards, high.Mark, high.Cards);
                digest.Add(go88 ? 1 : 0);
                if (low.Mark != high.Mark)
                {
                    continue;
                }

                asked++;
                if (sunwinFouls(low, high) != go88)
                {
                    var group = $"{(go88 ? "go88" : "sunwin")} {(int)RowMark.KindOf(low.Mark)}/{(int)RowMark.KindOf(high.Mark)}";
                    differences[group] = differences.GetValueOrDefault(group) + 1;
                }
            }
        }

        digest.AssertIs(frozen, frozen.GetProperty("count").GetInt64());
        Assert.Equal(frozen.GetProperty("asked").GetInt32(), asked);
        var frozenDifferences = frozen.GetProperty("differences").EnumerateObject()
            .OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => $"{p.Name}: {p.Value.GetInt32()}");
        Assert.Equal(frozenDifferences, differences.Select(p => $"{p.Key}: {p.Value}"));
        return digest.Count;
    }

    // One byte a hand: the Mậu Binh the client sees × 2, plus 1 for "Binh lủng" (whatever the Mậu Binh).
    private static int Verdict(IEnumerable<int> cs)
    {
        var arrangement = Arrangement.Of(cs.Select(code => new Card(code)));
        var natural = ClientRules.LocalNatural([.. arrangement.Front.Reverse()], [.. arrangement.Middle.Reverse()], [.. arrangement.Back.Reverse()]);
        Assert.True(NaturalIndex[natural] >= 0, $"Unknown local verdict {natural}.");
        return (NaturalIndex[natural] * 2) + (ScaledScoopsRules.Rules.IsFouled(arrangement) ? 1 : 0);
    }

    /// <summary>
    /// The tool's shapes, in its order: ranks 2 … 14 not falling, at most four of one; five different ranks twice, mixed (the last
    /// card a club) then one suit; otherwise each rank's cards spades, clubs, diamonds, hearts in turn.
    /// </summary>
    private static List<Shape> Shapes(int size)
    {
        var shapes = new List<Shape>();
        var ranks = new List<int>();
        void Walk(int from)
        {
            if (ranks.Count == size)
            {
                var distinct = ranks.Distinct().Count() == size;
                if (ranks.GroupBy(r => r).Any(g => g.Count() > Card.SuitCount))
                {
                    return;
                }

                foreach (var flush in size == 5 && distinct ? new[] { false, true } : new[] { false })
                {
                    var cards = new Card[size];
                    for (var i = 0; i < size; i++)
                    {
                        var suit = distinct ? (flush || i < size - 1 ? Suit.Spades : Suit.Clubs) : (Suit)ranks.Take(i).Count(r => r == ranks[i]);
                        cards[i] = Card.Of(ranks[i], suit);
                    }

                    shapes.Add(new Shape(cards));
                }

                return;
            }

            for (var r = from; r <= Card.AceRank; r++)
            {
                ranks.Add(r);
                Walk(r);
                ranks.RemoveAt(ranks.Count - 1);
            }
        }

        Walk(Card.LowestRank);
        return shapes;
    }

    private sealed class Shape
    {
        public Shape(Card[] cards)
        {
            Cards = cards;
            Mark = ClientRules.Mark(cards);
            Keys = ClientRules.Keys(cards);
            Counts = cards.Aggregate(0UL, (counts, card) => counts + (1UL << ((card.Rank - Card.LowestRank) * 4)));
        }

        public Card[] Cards { get; }

        public int Mark { get; }

        public List<int> Keys { get; }

        public ulong Counts { get; }
    }

    // The tool's digest: one byte per answer into one SHA-256, and a count of each answer.
    private sealed class ByteDigest
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly byte[] _chunk = new byte[1 << 20];
        private readonly long[] _counts = new long[256];
        private int _used;

        public long Count { get; private set; }

        public long CountOf(int answer) => _counts[answer];

        public void Add(int answer)
        {
            _chunk[_used++] = checked((byte)answer);
            _counts[answer]++;
            Count++;
            if (_used == _chunk.Length)
            {
                _hash.AppendData(_chunk);
                _used = 0;
            }
        }

        public void AssertIs(JsonElement frozen, long expectedCount)
        {
            Assert.Equal(expectedCount, Count);
            Assert.Equal(frozen.GetProperty("count").GetInt64(), Count);
            var histogram = frozen.GetProperty("histogram").EnumerateObject().ToDictionary(p => int.Parse(p.Name, System.Globalization.CultureInfo.InvariantCulture), p => p.Value.GetInt64());
            var differences = Enumerable.Range(0, 256)
                .Where(answer => histogram.GetValueOrDefault(answer) != _counts[answer])
                .Select(answer => $"{answer}: client {histogram.GetValueOrDefault(answer)}, server {_counts[answer]}")
                .ToList();
            Assert.True(differences.Count == 0, $"Answers differ from the client's:\n{string.Join('\n', differences.Take(30))}");
            _hash.AppendData(_chunk, 0, _used);
            Assert.Equal(frozen.GetProperty("sha256").GetString(), Convert.ToHexStringLower(_hash.GetHashAndReset()));
        }
    }
}
