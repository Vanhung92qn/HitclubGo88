using System.Collections.Immutable;
using System.Numerics;

namespace Games.MauBinh;

/// <summary>What a bot lays its thirteen cards out as, and the Mậu Binh it declares them ("Báo Binh", 605) — none: "Xếp Xong" (603).</summary>
public sealed record ArrangedHand(Arrangement Rows, NaturalKind? Natural);

/// <summary>
/// A bot's way of arranging Mậu Binh (docs/THIET-KE-BOT-GAME-BAI.md §5.3): from the thirteen cards it was dealt and the
/// round's number of seats, its rows. Pure; every random choice from <paramref name="random"/>.
/// </summary>
public interface IArranger
{
    ArrangedHand Arrange(IReadOnlyList<Card> hand, int players, IRandomSource random);
}

/// <summary>
/// "Mới tập": never declares, and lays the cards out in rows drawn at random until they are sound — the floor every other way
/// of arranging is measured against. (After a few hundred fouled draws it takes the server's own layout.)
/// </summary>
/// <param name="rules">The version's rules: what is sound.</param>
public sealed class NoviceArranger(IMauBinhRules rules) : IArranger
{
    private const int Draws = 300;

    public ArrangedHand Arrange(IReadOnlyList<Card> hand, int players, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(hand);
        ArgumentNullException.ThrowIfNull(random);
        var cards = hand.ToArray();
        for (var draw = 0; draw < Draws; draw++)
        {
            for (var last = cards.Length - 1; last > 0; last--)
            {
                var chosen = random.NextBelow(last + 1);
                (cards[last], cards[chosen]) = (cards[chosen], cards[last]);
            }

            var rows = Arrangement.Of(cards);
            if (!rules.IsFouled(rows))
            {
                return new ArrangedHand(rows, null);
            }
        }

        return new ArrangedHand(AutoArrange.Best(hand, rules), null);
    }
}

/// <summary>
/// "Mốc": declares the best Mậu Binh the hand holds (<see cref="NaturalSearch"/>); otherwise the server's own layout
/// (<see cref="AutoArrange.Best"/>) — the strongest "Chi 1", then the middle, then the three-card row. It is what a seat
/// that runs out of time is given, and how the expert expects the other seats to lay theirs out.
/// </summary>
/// <param name="rules">The version's rules: the server's layout is made under them.</param>
public sealed class BaselineArranger(IMauBinhRules rules) : IArranger
{
    public ArrangedHand Arrange(IReadOnlyList<Card> hand, int players, IRandomSource random)
    {
        var rows = AutoArrange.Best(hand, rules);
        return NaturalSearch.Find(hand, rows, rules) ?? new ArrangedHand(rows, null);
    }
}

/// <summary>
/// "Cao thủ" (docs/THIET-KE-BOT-GAME-BAI.md §5.3): declares the best Mậu Binh the hand holds; otherwise the sound layout that
/// takes the most money, measured — the cards it has not seen dealt again and again into another hand, laid out as the
/// baseline lays one out (a Mậu Binh declared), and every candidate settled against each by the real settlement: rows and
/// their bonuses, "Sập Hầm", fouls and Mậu Binh. A strong player does not pile everything into "Chi 1": a row is worth what
/// it wins against the rows it meets. Candidates come from every split of the hand, ranked by a quick count — for each row,
/// how many of the sampled rows of its place it beats, weighted by the row's bonus — and the best few are settled.
/// </summary>
/// <param name="rules">The version's rules: what is sound, what a row wins, and the settlement.</param>
/// <param name="samples">The hands dealt from the unseen cards; each costs one layout of the baseline.</param>
/// <param name="candidates">The layouts settled against every sample.</param>
public sealed class ExpertArranger(IMauBinhRules rules, int samples = 24, int candidates = 16) : IArranger
{
    private const int Full = (1 << Arrangement.Size) - 1;

    internal static readonly int[] Fives = Subsets(Arrangement.FiveRowSize);
    internal static readonly int[] Threes = Subsets(Arrangement.ThreeRowSize);

    public ArrangedHand Arrange(IReadOnlyList<Card> hand, int players, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(hand);
        ArgumentNullException.ThrowIfNull(random);
        if (hand.Count != Arrangement.Size || hand.Distinct().Count() != Arrangement.Size)
        {
            throw new ArgumentException($"A hand is {Arrangement.Size} distinct cards.", nameof(hand));
        }

        if (NaturalSearch.Find(hand, rules) is { } natural)
        {
            return natural;
        }

        var others = Others(hand, random);

        // Every row the hand can make, scored once against the sampled rows of its place.
        var rowKeys = new long[Full + 1];
        var marks = new int[Full + 1];
        var back = new int[Full + 1];
        var middle = new int[Full + 1];
        var front = new int[Full + 1];
        foreach (var mask in Fives.Concat(Threes))
        {
            var row = Pick(hand, mask);
            marks[mask] = RowMark.Of(row, rules);
            rowKeys[mask] = Key(row, marks[mask]);
        }

        var theirs = others.Select(other => (Back: Of(other.Arrangement.Back, rules), Middle: Of(other.Arrangement.Middle, rules), Front: Of(other.Arrangement.Front, rules))).ToArray();
        foreach (var mask in Fives)
        {
            back[mask] = theirs.Sum(other => Count(rules, rowKeys[mask], marks[mask], other.Back, RowPosition.Back));
            middle[mask] = theirs.Sum(other => Count(rules, rowKeys[mask], marks[mask], other.Middle, RowPosition.Middle));
        }

        foreach (var mask in Threes)
        {
            front[mask] = theirs.Sum(other => Count(rules, rowKeys[mask], marks[mask], other.Front, RowPosition.Front));
        }

        // Every split by that count, best first; the sound ones (as the client judges them) are taken until there are enough.
        var splits = new List<(int Score, int Back, int Middle)>(72_072);
        foreach (var b in Fives)
        {
            foreach (var m in Fives)
            {
                if ((m & b) == 0)
                {
                    splits.Add((back[b] + middle[m] + front[Full ^ b ^ m], b, m));
                }
            }
        }

        splits.Sort((x, y) => y.Score.CompareTo(x.Score));
        var chosen = new List<Arrangement> { AutoArrange.Best(hand, rules) };
        foreach (var (_, b, m) in splits)
        {
            if (chosen.Count > candidates)
            {
                break;
            }

            var rows = Arrangement.Of([.. Pick(hand, b), .. Pick(hand, m), .. Pick(hand, Full ^ b ^ m)]);
            if (!rules.IsFouled(rows))
            {
                chosen.Add(rows);
            }
        }

        // The money each candidate takes against every sample, by the real settlement; the most wins, the first among equals.
        var best = chosen[0];
        var bestTotal = long.MinValue;
        foreach (var rows in chosen)
        {
            long total = 0;
            foreach (var other in others)
            {
                total += Settlement.Settle([new SeatPlay(0, rows, null), other], rules, stake: 1, rakeBasisPoints: 0).Seats[0].Total;
            }

            if (total > bestTotal)
            {
                best = rows;
                bestTotal = total;
            }
        }

        return new ArrangedHand(best, null);
    }

    // The other hands: thirteen of the unseen cards at a time, laid out by the baseline.
    private List<SeatPlay> Others(IReadOnlyList<Card> hand, IRandomSource random)
    {
        var dealt = hand.ToHashSet();
        var unseen = Enumerable.Range(0, Card.DeckSize).Select(code => new Card(code)).Where(card => !dealt.Contains(card)).ToArray();
        var baseline = new BaselineArranger(rules);
        var others = new List<SeatPlay>(samples);
        for (var sample = 0; sample < samples; sample++)
        {
            for (var i = 0; i < Arrangement.Size; i++)
            {
                var chosen = i + random.NextBelow(unseen.Length - i);
                (unseen[i], unseen[chosen]) = (unseen[chosen], unseen[i]);
            }

            var laid = baseline.Arrange(unseen[..Arrangement.Size], 2, random);
            others.Add(new SeatPlay(1, laid.Rows, laid.Natural));
        }

        return others;
    }

    // What a row wins against one sampled row of its place: its bonus when it wins, the other's when it loses (as
    // RowContest decides between players).
    internal static int Count(IMauBinhRules rules, long key, int mark, (long Key, int Mark) other, RowPosition position) =>
        key > other.Key ? rules.RowMultiplier(mark, position) : key < other.Key ? -rules.RowMultiplier(other.Mark, position) : 0;

    internal static (long Key, int Mark) Of(ImmutableArray<Card> row, IMauBinhRules rules)
    {
        var mark = RowMark.Of(row, rules);
        return (Key(row, mark), mark);
    }

    // RowContest's order as one number: the version's score, then the ranks held more often first, higher first among equals.
    internal static long Key(IReadOnlyList<Card> row, int mark)
    {
        long key = mark;
        foreach (var rank in row.GroupBy(card => card.Rank).OrderByDescending(group => group.Count()).ThenByDescending(group => group.Key).SelectMany(group => Enumerable.Repeat(group.Key, group.Count())))
        {
            key = (key << 4) | (uint)rank;
        }

        return key << (4 * (Arrangement.FiveRowSize - row.Count));
    }

    internal static Card[] Pick(IReadOnlyList<Card> hand, int mask)
    {
        var row = new Card[BitOperations.PopCount((uint)mask)];
        var at = 0;
        for (var i = 0; i < Arrangement.Size; i++)
        {
            if ((mask >> i & 1) != 0)
            {
                row[at++] = hand[i];
            }
        }

        return row;
    }

    private static int[] Subsets(int size) =>
        [.. Enumerable.Range(0, Full + 1).Where(mask => BitOperations.PopCount((uint)mask) == size)];
}

/// <summary>
/// The Mậu Binh a hand holds, laid out so that it is one (<see cref="Naturals.Of"/>, the client's own verdict) — the best paid
/// when it could be several; none for a hand that is none. Six pairs, five pairs and a triple, one colour and a dragon show
/// in any layout; three straights and three flushes only in some, so every three-card row that could be one of them is
/// tried with every five-card row of the rest that could.
/// </summary>
public static class NaturalSearch
{
    /// <param name="rules">The version's rules: a Mậu Binh of the cards alone is declared in the server's layout, made under them.</param>
    public static ArrangedHand? Find(IReadOnlyList<Card> hand, IMauBinhRules rules) => Find(hand, AutoArrange.Best(hand, rules), rules);

    /// <param name="layout">A sound layout of the hand already made: what a Mậu Binh of the cards alone is declared in.</param>
    /// <param name="rules">The version's rules: which of two five-card rows is the stronger, so goes in "Chi 1".</param>
    public static ArrangedHand? Find(IReadOnlyList<Card> hand, Arrangement layout, IMauBinhRules rules)
    {
        ArgumentNullException.ThrowIfNull(hand);
        ArgumentNullException.ThrowIfNull(layout);
        NaturalKind? best = Naturals.Of(layout);
        var rows = layout;
        var cards = hand.ToArray();
        for (var f = 0; f < 1 << Arrangement.Size; f++)
        {
            if (BitOperations.PopCount((uint)f) != Arrangement.ThreeRowSize || !CouldBeOne(Pick(cards, f)))
            {
                continue;
            }

            var rest = Enumerable.Range(0, Arrangement.Size).Where(i => (f >> i & 1) == 0).ToArray();
            for (var b = 0; b < 1 << rest.Length; b++)
            {
                if (BitOperations.PopCount((uint)b) != Arrangement.FiveRowSize)
                {
                    continue;
                }

                var five = rest.Where((_, i) => (b >> i & 1) != 0).Select(i => cards[i]).ToArray();
                var other = rest.Where((_, i) => (b >> i & 1) == 0).Select(i => cards[i]).ToArray();
                if (!CouldBeOne(five) || !CouldBeOne(other))
                {
                    continue;
                }

                // Of the two five-card rows, the stronger is "Chi 1": a sound layout whichever it is.
                var stronger = RowContest.Compare(five, other, rules) >= 0;
                var candidate = Arrangement.Of([.. stronger ? five : other, .. stronger ? other : five, .. Pick(cards, f)]);
                if (Naturals.Of(candidate) is { } kind && (best is null || Naturals.Payout(kind) > Naturals.Payout(best.Value)))
                {
                    best = kind;
                    rows = candidate;
                }
            }
        }

        return best is { } natural ? new ArrangedHand(rows, natural) : null;
    }

    // A row that could be part of three straights or three flushes: one suit, or distinct ranks in a run (the ace high or low).
    private static bool CouldBeOne(Card[] row)
    {
        if (row.All(card => card.Suit == row[0].Suit))
        {
            return true;
        }

        var ranks = row.Select(card => card.Rank).Distinct().ToArray();
        if (ranks.Length != row.Length)
        {
            return false;
        }

        var low = ranks.Select(rank => rank == Card.AceRank ? 1 : rank).ToArray();
        return ranks.Max() - ranks.Min() == row.Length - 1 || low.Max() - low.Min() == row.Length - 1;
    }

    private static Card[] Pick(Card[] cards, int mask) =>
        [.. Enumerable.Range(0, Arrangement.Size).Where(i => (mask >> i & 1) != 0).Select(i => cards[i])];
}
