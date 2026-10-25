using CardGame.Server.Games.Cards;

namespace CardGame.Server.Games.TienLen.Rules;

/// <summary>
/// Enumerates the legal moves a hand can make. <b>Pure: no I/O, no state, no table.</b>
///
/// ── WHY THIS IS NOT A SUBSET SCAN ───────────────────────────────────────────────────────
/// The test suite already enumerates moves by walking every subset of the hand
/// (<c>TienLenMayVanTests.NuocHopLe</c>). That is deliberately dumb so it shares no assumption
/// with the code under test — but it costs 2^13 classifications per turn and it caps at six
/// cards, which silently drops long straights and four consecutive pairs. Fine for a test
/// oracle, useless for a bot that has to answer inside a turn clock.
///
/// This generator builds each combo kind directly from the hand's structure instead, so it is
/// cheap enough to run every turn. It does NOT enumerate every legal move — a bot has no use for
/// the fifth-best way to play a pair of sevens. <c>TienLenMoveGeneratorTests</c> holds it to the
/// two properties that matter, against an uncapped subset scan over thousands of deals:
/// everything it offers is legal and beats the table, and whenever a legal move exists it finds
/// one of every KIND brute force can form.
///
/// ── THE TRAPS, ALL OF THEM MEASURED ─────────────────────────────────────────────────────
/// • Rank order is NOT ordinal order. <c>Card.Ordinal = (rank-1)*4 + suit</c> with A = rank 1,
///   so an ace sits at ordinals 0..3 and a two at 4..7, below every three. Sorting by ordinal
///   sorts by the wrong thing. Always order by <see cref="TienLenLuat.Khoa"/>, which is the
///   Tien Len scale (3 lowest … A = 14, two = 15).
/// • A straight may not contain a two, and neither may consecutive pairs. <see cref="TienLenLuat"/>
///   enforces it, and this generator must not offer such a move in the first place.
/// • Three and four consecutive pairs are BOMBS: they beat a single two even though they lose
///   to it on raw strength. They are generated here, and the caller decides when to spend one.
/// </summary>
public static class TienLenMoveGenerator
{
    /// <summary>
    /// Every legal move from <paramref name="hand"/>, given what is already on the table.
    ///
    /// Pass <see cref="NuocDi.BanTrong"/> as <paramref name="onTable"/> for a free lead, and the
    /// result is every combo the hand can form. Otherwise the result is every combo that beats
    /// what is there.
    ///
    /// Moves come back ordered weakest-first by <see cref="TienLenLuat.Khoa"/> of their top card,
    /// so a caller that wants to spend as little as possible can just take the first one.
    /// </summary>
    public static List<Card[]> Generate(IReadOnlyList<Card> hand, NuocDi onTable)
    {
        var moves = new List<Card[]>();
        if (hand.Count == 0) return moves;

        var byKhoa = hand.OrderBy(TienLenLuat.Khoa).ToArray();

        // Rank buckets, keyed by the Tien Len rank (Bac), not by Card.Rank — see the header.
        var byRank = new Dictionary<int, List<Card>>();
        foreach (var c in byKhoa)
        {
            if (!byRank.TryGetValue(TienLenLuat.Bac(c), out var list)) byRank[TienLenLuat.Bac(c)] = list = [];
            list.Add(c);
        }

        AddSameRank(moves, byRank, 1);   // singles
        AddSameRank(moves, byRank, 2);   // pairs
        AddSameRank(moves, byRank, 3);   // triples
        AddSameRank(moves, byRank, 4);   // four of a kind (a bomb)
        AddStraights(moves, byRank);
        AddConsecutivePairs(moves, byRank);

        // One gate, applied at the end: a move is offered only if the rules accept it AND it
        // beats the table. Re-deriving "does this beat that" here would be a second opinion on
        // the rules, and second opinions drift.
        var legal = moves
            .Where(m =>
            {
                var move = TienLenLuat.Doc(m);
                return move.HopLe && TienLenLuat.ChatDuoc(move, onTable);
            })
            .OrderBy(m => TienLenLuat.Doc(m).SoLa)
            .ThenBy(m => m.Max(TienLenLuat.Khoa))
            .ToList();

        return legal;
    }

    /// <summary>
    /// Roughly how many turns this hand still needs to be emptied.
    ///
    /// ── WHY THIS IS THE NUMBER THAT MATTERS ─────────────────────────────────────────────
    /// A Tien Len hand is not worth the strength of its cards; it is worth how few turns it takes
    /// to get rid of them. Thirteen singles is a dreadful hand even if every one is an ace,
    /// because it needs thirteen turns and nobody gets thirteen turns. Four consecutive pairs plus
    /// a straight is a fine hand even if nothing in it is high, because it empties in two.
    ///
    /// This is also the arithmetic behind holding back. Breaking a pair to win one trick turns a
    /// one-turn asset into two one-turn assets: the trick is won and the hand is strictly worse.
    /// Counting turns makes that visible to a bot, which otherwise sees only that it won.
    ///
    /// Greedy, not optimal — repeatedly take the largest combo available. An exact minimum
    /// partition is set cover, and the extra precision would buy nothing here: the number is only
    /// ever used to compare candidate moves with each other, and greedy ranks them the same way.
    /// </summary>
    public static int MinimumTurns(IReadOnlyList<Card> hand)
    {
        var remaining = new List<Card>(hand);
        var turns = 0;

        while (remaining.Count > 0)
        {
            var moves = Generate(remaining, NuocDi.BanTrong);
            if (moves.Count == 0) return turns + remaining.Count;   // nothing legal left: one turn each

            var biggest = moves.OrderByDescending(m => m.Length).First();
            foreach (var c in biggest) remaining.RemoveAll(x => x.Ordinal == c.Ordinal);
            turns++;
        }

        return turns;
    }

    /// <summary>
    /// All combos of exactly <paramref name="size"/> cards of the same rank.
    ///
    /// 🔴 SUIT MATTERS, AND FOR SINGLES IT IS THE ONLY THING THAT MATTERS.
    /// A first draft of this offered only the lowest suit of each rank, on the reasoning that the
    /// cheapest card of a rank is the one to spend. That silently loses turns: with 5♦ on the
    /// table and 5♠ 5♥ in hand, the only offer would be 5♠, the rules would reject it, and the
    /// bot would pass while holding a card that wins. Singles are therefore offered one per card.
    ///
    /// For pairs and up, two offers are enough to never miss a turn: the lowest suits (cheapest
    /// to spend) and the highest suits (strongest this rank can be). Any in-between combination
    /// beats strictly less than the highest one, so it can never be the only move that works.
    /// </summary>
    private static void AddSameRank(List<Card[]> into, Dictionary<int, List<Card>> byRank, int size)
    {
        foreach (var group in byRank.Values)
        {
            if (group.Count < size) continue;

            if (size == 1)
            {
                foreach (var c in group) into.Add([c]);
                continue;
            }

            into.Add([.. group.Take(size)]);
            if (group.Count > size) into.Add([.. group.TakeLast(size)]);
        }
    }

    /// <summary>
    /// Straights: 3 or more consecutive ranks, one card per rank, no two.
    /// Every length and every start is offered, so a caller can pick the cheapest that works.
    /// </summary>
    private static void AddStraights(List<Card[]> into, Dictionary<int, List<Card>> byRank)
    {
        // Rank 15 is the two, which can never appear in a straight — stop the run at 14 (ace).
        for (var start = TienLenLuat.BacThapNhat; start <= TienLenLuat.BacAt; start++)
        {
            if (!byRank.ContainsKey(start)) continue;

            var run = new List<Card>();
            for (var r = start; r <= TienLenLuat.BacAt; r++)
            {
                if (!byRank.TryGetValue(r, out var g)) break;
                run.Add(g[0]);                       // lowest suit of that rank
                if (run.Count < 3) continue;

                into.Add([.. run]);

                // A straight's strength is its TOP card, so the same ranks with a stronger top
                // suit is a different, stronger move — and sometimes the only one that beats the
                // table. Same trap as singles; see AddSameRank.
                if (g.Count > 1)
                {
                    var stronger = run.ToArray();
                    stronger[^1] = g[^1];
                    into.Add(stronger);
                }
            }
        }
    }

    /// <summary>
    /// Consecutive pairs — three of them or four of them. Both are bombs; nothing shorter counts,
    /// and a two may not take part.
    /// </summary>
    private static void AddConsecutivePairs(List<Card[]> into, Dictionary<int, List<Card>> byRank)
    {
        for (var start = TienLenLuat.BacThapNhat; start <= TienLenLuat.BacAt; start++)
        {
            var run = new List<Card>();
            for (var r = start; r <= TienLenLuat.BacAt; r++)
            {
                if (!byRank.TryGetValue(r, out var g) || g.Count < 2) break;
                run.Add(g[0]);
                run.Add(g[1]);

                var pairs = run.Count / 2;
                if (pairs is not (3 or 4)) continue;

                into.Add([.. run]);

                // Strength is the top pair's top card — same reason as straights.
                if (g.Count > 2)
                {
                    var stronger = run.ToArray();
                    stronger[^1] = g[^1];
                    into.Add(stronger);
                }
            }
        }
    }
}
