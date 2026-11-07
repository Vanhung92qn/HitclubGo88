using System.Collections.Immutable;

namespace Games.Chan;

/// <summary>Pairs a seat has already laid on the table (eaten pairs, claimed fours): fixed, they are not rearranged.</summary>
/// <param name="SamePairs">Chắn among them (a claimed four counts two).</param>
/// <param name="RankPairs">Cạ among them.</param>
public readonly record struct LaidPairs(int SamePairs, int RankPairs)
{
    public static LaidPairs None => default;

    public int Total => SamePairs + RankPairs;
}

/// <summary>Two faces paired: a same pair (chắn) when equal, a rank pair (cạ) otherwise. <see cref="First"/> ≤ <see cref="Second"/>.</summary>
public readonly record struct FacePair
{
    public FacePair(Face first, Face second)
    {
        if (!first.PairsWith(second))
        {
            throw new ArgumentException($"{first} and {second} make no pair.", nameof(second));
        }

        (First, Second) = first <= second ? (first, second) : (second, first);
    }

    public Face First { get; }

    public Face Second { get; }

    public bool IsSamePair => First == Second;

    public override string ToString() => $"{First}:{Second}";
}

/// <summary>One complete way to pair a set of cards: every card in exactly one same pair or rank pair.</summary>
public sealed record Arrangement(ImmutableArray<FacePair> Pairs)
{
    public int SamePairs => Pairs.Count(pair => pair.IsSamePair);

    public int RankPairs => Pairs.Length - SamePairs;
}

/// <summary>
/// The shape of a hand (docs/HOP-DONG-CHAN.md §12.2): a seat wins (ù) when its 19 cards — the ones in hand and the pairs it laid
/// — and one more card make <b>10 pairs, same pairs (chắn) or rank pairs (cạ), with at least 6 same pairs</b>.
/// <para>
/// Pairs never cross a rank and Chi Chi only pairs with Chi Chi, so a hand splits into nine independent groups: Chi Chi, and
/// each rank 2–9 with its three faces (one per suit). Within a rank the rank pairs between the three faces fix everything:
/// what is left of each face must pair with itself. So the ways to pair a hand are the product of a few ways per rank, and
/// the most same pairs is the sum of each rank's most.
/// </para>
/// </summary>
public static class HandShape
{
    public const int PairsToWin = 10;

    public const int SamePairsToWin = 6;

    public const int CardsToWin = 2 * PairsToWin;

    private const int Ranks = Face.HighestRank - Face.LowestRank + 1;

    /// <summary>Every complete way to pair <paramref name="cards"/>; empty when some card is always left over.</summary>
    public static IReadOnlyList<Arrangement> Arrangements(IEnumerable<Face> cards)
    {
        var counts = Count(cards);
        if (counts[Face.ChiChiValue] % 2 != 0)
        {
            return [];
        }

        var groups = new List<IReadOnlyList<ImmutableArray<FacePair>>>(Ranks + 1)
        {
            new[] { Enumerable.Repeat(new FacePair(Face.ChiChi, Face.ChiChi), counts[Face.ChiChiValue] / 2).ToImmutableArray() },
        };
        for (var rank = Face.LowestRank; rank <= Face.HighestRank; rank++)
        {
            var options = RankOptions(rank, counts).Select(option => option.Pairs(rank)).ToList();
            if (options.Count == 0)
            {
                return [];
            }

            groups.Add(options);
        }

        IEnumerable<ImmutableArray<FacePair>> product = [[]];
        foreach (var group in groups)
        {
            var sofar = product;
            product = sofar.SelectMany(prefix => group.Select(pairs => prefix.AddRange(pairs)));
        }

        return product.Select(pairs => new Arrangement(pairs)).ToList();
    }

    /// <summary>The most same pairs (chắn) any complete pairing of <paramref name="cards"/> has; null when they never pair up completely.</summary>
    public static int? MostSamePairs(IEnumerable<Face> cards) => MostSamePairs(Count(cards));

    /// <summary>
    /// Whether a seat with <paramref name="laid"/> on the table and <paramref name="loose"/> cards (its hand and the card it
    /// would win on) has won: 20 cards in all, every loose card paired, at least six same pairs counting the laid ones.
    /// </summary>
    public static bool IsWin(LaidPairs laid, IEnumerable<Face> loose)
    {
        var counts = Count(loose);
        return counts.Sum() + (2 * laid.Total) == CardsToWin && MostSamePairs(counts) is { } most && most + laid.SamePairs >= SamePairsToWin;
    }

    /// <summary>
    /// The faces one more card of which would make the hand win — the hand "waits" on them. A face the hand already holds four
    /// of is never waited on: there is no fifth card.
    /// </summary>
    public static IReadOnlyList<Face> WaitingFor(LaidPairs laid, IEnumerable<Face> loose)
    {
        var counts = Count(loose);
        if (counts.Sum() + (2 * laid.Total) != CardsToWin - 1)
        {
            return [];
        }

        var waits = new List<Face>();
        for (var face = 0; face < Face.Count; face++)
        {
            if (counts[face] == Card.CopiesPerFace)
            {
                continue;
            }

            counts[face]++;
            if (MostSamePairs(counts) is { } most && most + laid.SamePairs >= SamePairsToWin)
            {
                waits.Add(new Face(face));
            }

            counts[face]--;
        }

        return waits;
    }

    private static int? MostSamePairs(int[] counts)
    {
        if (counts[Face.ChiChiValue] % 2 != 0)
        {
            return null;
        }

        var most = counts[Face.ChiChiValue] / 2;
        for (var rank = Face.LowestRank; rank <= Face.HighestRank; rank++)
        {
            var best = -1;
            foreach (var option in RankOptions(rank, counts))
            {
                best = Math.Max(best, option.SamePairs);
            }

            if (best < 0)
            {
                return null;
            }

            most += best;
        }

        return most;
    }

    private static int[] Count(IEnumerable<Face> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var counts = new int[Face.Count];
        foreach (var face in cards)
        {
            if (++counts[face.Value] > Card.CopiesPerFace)
            {
                throw new ArgumentException($"More than four cards of {face}.", nameof(cards));
            }
        }

        return counts;
    }

    /// <summary>
    /// The ways to pair one rank's cards: <c>MyCo</c> rank pairs between Vạn and Văn, <c>MyStr</c> between Vạn and Sách, <c>CoStr</c>
    /// between Văn and Sách; what is left of each face must be even and makes same pairs.
    /// </summary>
    private static IEnumerable<RankOption> RankOptions(int rank, int[] counts)
    {
        var myriads = counts[Face.Of(rank, Suit.Myriads).Value];
        var coins = counts[Face.Of(rank, Suit.Coins).Value];
        var strings = counts[Face.Of(rank, Suit.Strings).Value];
        for (var myCo = 0; myCo <= Math.Min(myriads, coins); myCo++)
        {
            for (var myStr = 0; myStr <= Math.Min(myriads - myCo, strings); myStr++)
            {
                for (var coStr = 0; coStr <= Math.Min(coins - myCo, strings - myStr); coStr++)
                {
                    var leftMyriads = myriads - myCo - myStr;
                    var leftCoins = coins - myCo - coStr;
                    var leftStrings = strings - myStr - coStr;
                    if (leftMyriads % 2 == 0 && leftCoins % 2 == 0 && leftStrings % 2 == 0)
                    {
                        yield return new RankOption(myCo, myStr, coStr, leftMyriads / 2, leftCoins / 2, leftStrings / 2);
                    }
                }
            }
        }
    }

    private readonly record struct RankOption(int MyCo, int MyStr, int CoStr, int SameMyriads, int SameCoins, int SameStrings)
    {
        public int SamePairs => SameMyriads + SameCoins + SameStrings;

        public ImmutableArray<FacePair> Pairs(int rank)
        {
            var myriads = Face.Of(rank, Suit.Myriads);
            var coins = Face.Of(rank, Suit.Coins);
            var strings = Face.Of(rank, Suit.Strings);
            return
            [
                .. Enumerable.Repeat(new FacePair(myriads, myriads), SameMyriads),
                .. Enumerable.Repeat(new FacePair(coins, coins), SameCoins),
                .. Enumerable.Repeat(new FacePair(strings, strings), SameStrings),
                .. Enumerable.Repeat(new FacePair(myriads, coins), MyCo),
                .. Enumerable.Repeat(new FacePair(myriads, strings), MyStr),
                .. Enumerable.Repeat(new FacePair(coins, strings), CoStr),
            ];
        }
    }
}
