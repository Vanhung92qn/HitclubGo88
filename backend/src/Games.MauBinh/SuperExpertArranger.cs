using System.Collections.Immutable;

namespace Games.MauBinh;

/// <summary>What the bots at a table want of one round (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F).</summary>
public enum RoundIntent
{
    /// <summary>Take the round from the people at the table.</summary>
    Win = 1,

    /// <summary>"Nhả": let a person win it, as cheaply as can be and with rows a player would lay out.</summary>
    Give = 2,
}

/// <summary>Another seat of a round as the super-expert sees it: its cards as they lie, and whether it is done with them.</summary>
/// <param name="Seat">Its number at the table: any number that tells the seats apart.</param>
/// <param name="Cards">Its thirteen cards, in the order of its rows as it last laid them.</param>
/// <param name="Done">It said "Xếp Xong" or "Báo Binh": its rows are what the settlement will read, unless it takes them back.</param>
/// <param name="Natural">The Mậu Binh it declared, if it did.</param>
/// <param name="IsPerson">Somebody who is not one of the platform's bots sits here.</param>
public sealed record SeenHand(int Seat, ImmutableArray<Card> Cards, bool Done, NaturalKind? Natural, bool IsPerson);

/// <summary>
/// "Siêu cao thủ" of Mậu Binh, the one way the seated bots arrange (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F; a sandbox feature the
/// owner asked for: docs/TINH-NANG-CHO-PHEP.md). It reads every other hand. A seat that is done shows the rows the settlement will
/// read; a seat that is not is expected to lay its cards out as the server would (<see cref="AutoArrange.Best"/>, which is also
/// what it gets if it never says "Xếp Xong"), a Mậu Binh declared. Against that, every split of the hand is ranked by what its
/// rows win, row by row, from the people at the table; the best few are settled by the real settlement, scoops and all, and the
/// one the people pay most for is laid out. Told to give the round it does the opposite with the same list: the strongest layout
/// that still loses to the people — the server's own when that one does — so that the person beats a good hand, by little.
/// </summary>
/// <param name="rules">The version's rules: what is sound, what a row wins, the server's layout and the settlement.</param>
/// <param name="candidates">The layouts settled when the bots play to win.</param>
/// <param name="givingTries">The sound layouts settled at the most when the bots give the round away.</param>
public sealed class SuperExpertArranger(IMauBinhRules rules, int candidates = 48, int givingTries = 1_500)
{
    private const int Full = (1 << Arrangement.Size) - 1;

    /// <summary>The rows to lay out, seeing every other hand. Where no person sits: as the server would, a Mậu Binh declared.</summary>
    /// <param name="seat">This seat's number among those of <paramref name="others"/>.</param>
    public ArrangedHand Arrange(IReadOnlyList<Card> hand, int seat, IReadOnlyList<SeenHand> others, RoundIntent intent)
    {
        ArgumentNullException.ThrowIfNull(hand);
        ArgumentNullException.ThrowIfNull(others);
        var auto = AutoArrange.Best(hand, rules);
        var natural = NaturalSearch.Find(hand, auto, rules);
        var people = others.Where(other => other.IsPerson).Select(other => other.Seat).ToHashSet();
        if (people.Count == 0)
        {
            return natural ?? new ArrangedHand(auto, null);
        }

        var plays = others.Select(Expected).ToList();
        long PeopleGet(ArrangedHand mine)
        {
            long total = 0;
            foreach (var settled in Settlement.Settle([new SeatPlay(seat, mine.Rows, mine.Natural), .. plays], rules, stake: 1, rakeBasisPoints: 0).Seats)
            {
                total += people.Contains(settled.Seat) ? settled.Total : 0;
            }

            return total;
        }

        var server = new ArrangedHand(auto, null);
        return intent == RoundIntent.Give
            ? Giving(hand, plays, people, server, PeopleGet)
            : Winning(hand, plays, people, natural ?? server, PeopleGet);
    }

    // The layout the people pay most for, among the best by the rows' count; the first among equals.
    private ArrangedHand Winning(IReadOnlyList<Card> hand, List<SeatPlay> plays, HashSet<int> people, ArrangedHand first, Func<ArrangedHand, long> peopleGet)
    {
        var best = first;
        var bestGet = peopleGet(first);
        var taken = 0;
        foreach (var rows in SoundSplits(hand, plays, people))
        {
            var mine = new ArrangedHand(rows, null);
            var get = peopleGet(mine);
            if (get < bestGet)
            {
                (best, bestGet) = (mine, get);
            }

            if (++taken >= candidates)
            {
                break;
            }
        }

        return best;
    }

    // The strongest layout that loses to the people. None that does: the one the people get most from.
    private ArrangedHand Giving(IReadOnlyList<Card> hand, List<SeatPlay> plays, HashSet<int> people, ArrangedHand server, Func<ArrangedHand, long> peopleGet)
    {
        var mostGet = peopleGet(server);
        if (mostGet > 0)
        {
            return server;
        }

        var most = server;
        var tries = 0;
        foreach (var rows in SoundSplits(hand, plays, people))
        {
            var mine = new ArrangedHand(rows, null);
            var get = peopleGet(mine);
            if (get > 0)
            {
                return mine;
            }

            if (get > mostGet)
            {
                (most, mostGet) = (mine, get);
            }

            if (++tries >= givingTries)
            {
                break;
            }
        }

        return most;
    }

    // Every sound split of the hand, the most it wins from the people row by row first.
    private IEnumerable<Arrangement> SoundSplits(IReadOnlyList<Card> hand, List<SeatPlay> plays, HashSet<int> people)
    {
        var rowKeys = new long[Full + 1];
        var marks = new int[Full + 1];
        foreach (var mask in ExpertArranger.Fives.Concat(ExpertArranger.Threes))
        {
            var row = ExpertArranger.Pick(hand, mask);
            marks[mask] = RowMark.Of(row, rules);
            rowKeys[mask] = ExpertArranger.Key(row, marks[mask]);
        }

        // Only rows the settlement will compare: a Mậu Binh or a fouled hand pays by what it is, whatever this seat lays out.
        var theirs = plays.Where(play => people.Contains(play.Seat) && play.Natural is null && !rules.IsFouled(play.Arrangement))
            .Select(play => (Back: ExpertArranger.Of(play.Arrangement.Back, rules), Middle: ExpertArranger.Of(play.Arrangement.Middle, rules), Front: ExpertArranger.Of(play.Arrangement.Front, rules)))
            .ToArray();
        var back = new int[Full + 1];
        var middle = new int[Full + 1];
        var front = new int[Full + 1];
        foreach (var mask in ExpertArranger.Fives)
        {
            back[mask] = theirs.Sum(other => ExpertArranger.Count(rules, rowKeys[mask], marks[mask], other.Back, RowPosition.Back));
            middle[mask] = theirs.Sum(other => ExpertArranger.Count(rules, rowKeys[mask], marks[mask], other.Middle, RowPosition.Middle));
        }

        foreach (var mask in ExpertArranger.Threes)
        {
            front[mask] = theirs.Sum(other => ExpertArranger.Count(rules, rowKeys[mask], marks[mask], other.Front, RowPosition.Front));
        }

        var splits = new List<(int Score, int Back, int Middle)>(72_072);
        foreach (var b in ExpertArranger.Fives)
        {
            foreach (var m in ExpertArranger.Fives)
            {
                if ((m & b) == 0)
                {
                    splits.Add((back[b] + middle[m] + front[Full ^ b ^ m], b, m));
                }
            }
        }

        splits.Sort((x, y) => y.Score != x.Score ? y.Score.CompareTo(x.Score) : (rowKeys[y.Back] + rowKeys[y.Middle]).CompareTo(rowKeys[x.Back] + rowKeys[x.Middle]));
        foreach (var (_, b, m) in splits)
        {
            var rows = Arrangement.Of([.. ExpertArranger.Pick(hand, b), .. ExpertArranger.Pick(hand, m), .. ExpertArranger.Pick(hand, Full ^ b ^ m)]);
            if (!rules.IsFouled(rows))
            {
                yield return rows;
            }
        }
    }

    // A seat that is done lays out what it laid out; one that is not, as the server would, and declares what it holds.
    private SeatPlay Expected(SeenHand other)
    {
        if (other.Done)
        {
            return new SeatPlay(other.Seat, Arrangement.Of(other.Cards), other.Natural);
        }

        var rows = AutoArrange.Best(other.Cards, rules);
        var natural = NaturalSearch.Find(other.Cards, rows, rules);
        return natural is { } declared ? new SeatPlay(other.Seat, declared.Rows, declared.Natural) : new SeatPlay(other.Seat, rows, null);
    }
}
