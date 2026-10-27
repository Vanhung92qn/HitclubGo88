namespace Games.MauBinh;

/// <summary>
/// The client's own Mậu Binh rule code, transcribed branch for branch — quirks and bugs included — from its table view
/// (BV = <c>Client/assets/binh/_restored_scripts/r000/AloneBinhFullScreenGameView.ts</c>).
/// <para>
/// The client scores every row itself: the "Cù Lũ / Thùng / Sảnh…" label over a row, "Binh Lủng" while the player
/// arranges and the BÁO BINH button all come from this code, never from the server. A server one branch off contradicts
/// the screen and no error says so. So this is not a clean reading of the rules but a copy of the client's, and it is
/// judged against the client's shipped code on every row there is (Games.MauBinh.Tests.ClientOracleTests, frozen by
/// tools/maubinh-diff). "Correcting" anything here is creating a mismatch: the quirks are named where they matter.
/// </para>
/// <para>
/// A card is a key <c>rank × 4 + suit</c> (rank the client's N, 2 … 14): every list is kept sorted by rank, then suit,
/// which is what the client's sorts give for everything the rules read (they read ranks, and suits only through
/// <c>sortVector2</c>, whose order is total).
/// </para>
/// </summary>
internal static class ClientRules
{
    private const int Ace = Card.AceRank;

    public static int Key(Card card) => (card.Rank << 2) | (int)card.Suit;

    private static int N(int key) => key >> 2;

    private static int S(int key) => key & 3;

    // A missing element reads as `undefined` in the client: never equal to a rank, and `(x || 0)` where it says so.
    private const int Missing = -1;

    private static int NAt(List<int> list, int index) => index < list.Count ? N(list[index]) : Missing;

    private static int NAtOrZero(List<int> list, int index) => index < list.Count ? N(list[index]) : 0;

    public static List<int> Keys(IEnumerable<Card> cards)
    {
        var keys = cards.Select(Key).ToList();
        keys.Sort();
        return keys;
    }

    // ── getMark (BV:2860-2863) and its eight checks ──────────────────────────────────────────────────────────────────

    /// <summary><c>getMark</c> of one row: 0 or 70 … 558 (see <see cref="RowMark"/>).</summary>
    public static int Mark(ReadOnlySpan<Card> cards)
    {
        Span<int> keys = stackalloc int[cards.Length];
        for (var i = 0; i < cards.Length; i++)
        {
            keys[i] = Key(cards[i]);
        }

        keys.Sort();
        return MarkOfSorted(keys);
    }

    public static int Mark(List<int> sortedKeys) => MarkOfSorted(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(sortedKeys));

    /// <summary>The order of the checks is the client's: TPS, tứ quý, cù lũ, thùng, sảnh, xám, thú, đôi.</summary>
    public static int MarkOfSorted(ReadOnlySpan<int> k)
    {
        if (k.Length is not (0 or 3 or 5))
        {
            throw new ArgumentException($"A row is three or five cards, not {k.Length}.", nameof(k));
        }

        int mark;
        if ((mark = StraightFlush(k)) > 0)
        {
            return mark;
        }

        if ((mark = FourOfAKind(k)) > 0)
        {
            return mark;
        }

        if ((mark = FullHouse(k)) > 0)
        {
            return mark;
        }

        if ((mark = Flush(k)) > 0)
        {
            return mark;
        }

        if ((mark = Straight(k)) > 0)
        {
            return mark;
        }

        if ((mark = Triple(k)) > 0)
        {
            return mark;
        }

        return (mark = TwoPair(k)) > 0 ? mark : Pair(k);
    }

    /// <summary>
    /// checkTPS (BV:2845-2858): flush and straight ⇒ 544 + the highest rank. 🔴 Quirk kept: the ace-low straight flush
    /// A-2-3-4-5 reads its ace as 14 here (558, the highest), though the same cards as a plain straight are the lowest (277).
    /// </summary>
    private static int StraightFlush(ReadOnlySpan<int> k) =>
        k.Length == 3 ? 0 : Flush(k) > 0 && Straight(k) > 0 ? 544 + N(k[4]) : 0;

    /// <summary>checkTuQuy (BV:2810-2843): four of a rank ⇒ 476 + that rank.</summary>
    private static int FourOfAKind(ReadOnlySpan<int> k)
    {
        if (k.Length == 3)
        {
            return 0;
        }

        var l = 0;
        for (var h = 0; h < k.Length - 1; h++)
        {
            for (var u = h + 1; u < k.Length; u++)
            {
                if ((N(k[h]) - N(k[u])) % 13 != 0)
                {
                    break;
                }

                l++;
            }

            if (l != 3)
            {
                l = 0;
            }

            if (l == 3)
            {
                // The four, then the first card left: five only when the row is five.
                return k.Length == 5 ? 476 + N(k[h]) : 0;
            }
        }

        return 0;
    }

    /// <summary>checkCuLu (BV:2771-2808): the first three of a rank, then a pair among the rest ⇒ 408 + the three's rank.</summary>
    private static int FullHouse(ReadOnlySpan<int> k)
    {
        if (k.Length == 3)
        {
            return 0;
        }

        var n = 0;
        var three = -1;
        for (var s = 0; s < k.Length - 1; s++)
        {
            for (var r = s + 1; r < k.Length; r++)
            {
                if (N(k[s]) != N(k[r]))
                {
                    break;
                }

                n++;
            }

            if (n != 2)
            {
                n = 0;
            }

            if (n == 2)
            {
                three = s;
                break;
            }
        }

        Span<int> rest = stackalloc int[k.Length];
        var count = 0;
        for (var i = 0; i < k.Length; i++)
        {
            if (three < 0 || i < three || i > three + 2)
            {
                rest[count++] = k[i];
            }
        }

        var pair = false;
        for (var u = 0; u < count - 1; u++)
        {
            if (N(rest[u]) == N(rest[u + 1]))
            {
                pair = true;
                break;
            }
        }

        // o = the three then the pair: five only when both were found.
        return three >= 0 && pair ? 408 + N(k[three]) : 0;
    }

    /// <summary>checkThung (BV:2745-2769): sorted by suit then rank, five of a suit ⇒ 340 + the rank at index 4.</summary>
    private static int Flush(ReadOnlySpan<int> k)
    {
        if (k.Length == 3)
        {
            return 0;
        }

        Span<int> bySuit = stackalloc int[k.Length];
        for (var i = 0; i < k.Length; i++)
        {
            bySuit[i] = (S(k[i]) << 4) | N(k[i]);
        }

        bySuit.Sort();
        var t = 0;
        for (var s = 0; s < bySuit.Length - 1; s++)
        {
            for (var r = s + 1; r < bySuit.Length; r++)
            {
                if ((bySuit[s] >> 4) - (bySuit[r] >> 4) != 0)
                {
                    break;
                }

                t++;
            }

            if (t != 4)
            {
                t = 0;
            }

            if (t == 4)
            {
                return s + 4 < bySuit.Length ? 340 + (bySuit[4] & 15) : 0;
            }
        }

        return 0;
    }

    /// <summary>
    /// checkSanh, the view's own (BV:2681-2743): five in a row ⇒ 272 + the highest rank, with the ace both ends:
    /// A-2-3-4-5 ⇒ 277 (the lowest), 10-J-Q-K-A ⇒ 286 (the highest). Walks the sorted ranks, a gap restarts the run, a
    /// repeated rank neither breaks nor extends it.
    /// </summary>
    private static int Straight(ReadOnlySpan<int> k)
    {
        if (k.Length != 5)
        {
            // Three cards: 0 (BV:2685). The view's other branch, for neither three nor five, is never reached by a row.
            return 0;
        }

        var ace = IndexOfAce(k);
        var t = 0;
        Span<int> run = stackalloc int[7];
        var length = 0;
        for (var o = 0; o < k.Length - 1; o++)
        {
            var step = N(k[o + 1]) - N(k[o]);
            if (step > 1)
            {
                t = 0;
                length = 0;
            }
            else
            {
                t += step;
                if (step == 1)
                {
                    run[length++] = N(k[o]);
                    if (o == k.Length - 2)
                    {
                        run[length++] = N(k[o + 1]);
                        t++;
                    }
                }
            }

            if (t == 3 && length > 2 && run[2] == 4 && ace > 0)
            {
                run[length++] = N(k[o + 1]);
                run[length++] = N(k[ace]);
                t = 5;
                break;
            }

            if (t == 4 && length > 3 && run[3] == 5 && ace > 0)
            {
                run[length++] = N(k[ace]);
                t++;
                break;
            }

            if (t == 5)
            {
                break;
            }
        }

        if (t != 5)
        {
            return 0;
        }

        return ace > 0
            ? run[0] == 10 ? 286 : run[0] == 2 ? 277 : 272 + run[4]
            : 272 + run[4];
    }

    /// <summary>indexA (BV:2563-2572): the first ace's index, or 0 when there is none.</summary>
    private static int IndexOfAce(ReadOnlySpan<int> k)
    {
        for (var i = 0; i < k.Length; i++)
        {
            if (N(k[i]) == Ace)
            {
                return i;
            }
        }

        return 0;
    }

    private static int IndexOfAce(List<int> k) => IndexOfAce(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(k));

    /// <summary>checkSam (BV:2659-2679): the first three of a rank ⇒ 204 + its rank.</summary>
    private static int Triple(ReadOnlySpan<int> k)
    {
        var n = 0;
        for (var r = 0; r < k.Length - 1; r++)
        {
            for (var a = r + 1; a < k.Length; a++)
            {
                if (N(k[r]) != N(k[a]))
                {
                    break;
                }

                n++;
            }

            if (n != 2)
            {
                n = 0;
            }

            if (n == 2)
            {
                return 204 + N(k[r]);
            }
        }

        return 0;
    }

    /// <summary>checkThu (BV:2619-2657): the lowest pair, then a second pair of another rank ⇒ 136 + the HIGHER pair's rank.</summary>
    private static int TwoPair(ReadOnlySpan<int> k)
    {
        if (k.Length == 3)
        {
            return 0;
        }

        var h = 0;
        var first = -1;
        for (var u = 0; u < k.Length - 1; u++)
        {
            for (var d = u + 1; d < k.Length; d++)
            {
                if (N(k[u]) != N(k[d]))
                {
                    break;
                }

                h++;
            }

            if (h != 1)
            {
                h = 0;
            }

            if (h == 1)
            {
                first = u;
                h = 0;
                break;
            }
        }

        Span<int> rest = stackalloc int[k.Length];
        var count = 0;
        for (var i = 0; i < k.Length; i++)
        {
            if (first < 0 || (i != first && i != first + 1))
            {
                rest[count++] = k[i];
            }
        }

        var firstRank = first < 0 ? Missing : N(k[first]);
        var found = 0;
        var second = -1;
        for (var g = 0; g < count - 1; g++)
        {
            for (var f = g + 1; f < count; f++)
            {
                if (N(rest[g]) != N(rest[f]) || N(rest[g]) == firstRank)
                {
                    break;
                }

                h++;
            }

            if (h != 1)
            {
                h = 0;
            }

            if (h == 1)
            {
                second = g;
                found = 2;
                break;
            }
        }

        // l = the first pair then the second: four only when both were found; l[3] is the second pair's.
        return first >= 0 && found == 2 ? 136 + N(rest[second + 1]) : 0;
    }

    /// <summary>checkDoi (BV:2601-2617): the lowest pair ⇒ 68 + its rank.</summary>
    private static int Pair(ReadOnlySpan<int> k)
    {
        for (var n = 0; n < k.Length - 1; n++)
        {
            if (N(k[n]) == N(k[n + 1]))
            {
                return 68 + N(k[n]);
            }
        }

        return 0;
    }

    // ── the three comparisons (BV:3440-3627) ─────────────────────────────────────────────────────────────────────────

    /// <summary>getDoi (BV:3283-3409): a five-card row as pair then three kickers (ascending), a three-card one as pair then kicker; otherwise empty.</summary>
    private static List<int> PairFirst(List<int> cards)
    {
        var t = Sorted(cards);
        if (t.Count is not (5 or 3) || Pair(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(t)) == 0)
        {
            return [];
        }

        var e = new List<int>(5);
        var n = 0;
        for (var l = 0; l < t.Count - 1; l++)
        {
            for (var o = l + 1; o < t.Count; o++)
            {
                if (N(t[l]) != N(t[o]))
                {
                    break;
                }

                n++;
            }

            if (n != 1)
            {
                n = 0;
            }

            if (n == 1)
            {
                e.Add(t[l]);
                e.Add(t[l + 1]);
                break;
            }
        }

        foreach (var taken in e)
        {
            t.Remove(taken);
        }

        if (cards.Count == 3)
        {
            TakeFirst(t, e, c => N(c) != NAt(e, 0));
            return e.Count == 3 ? e : [];
        }

        TakeFirst(t, e, c => N(c) != NAt(e, 0));
        TakeFirst(t, e, c => N(c) != NAt(e, 0) && N(c) != NAt(e, 2));
        TakeFirst(t, e, c => N(c) != NAt(e, 0) && N(c) != NAt(e, 3) && N(c) != NAt(e, 2));
        return e.Count == 5 ? e : [];
    }

    private static void TakeFirst(List<int> from, List<int> into, Func<int, bool> fits)
    {
        for (var i = 0; i < from.Count; i++)
        {
            if (fits(from[i]))
            {
                into.Add(from[i]);
                from.RemoveAt(i);
                return;
            }
        }
    }

    /// <summary>getThu (BV:3188-3233), five cards: the higher pair (found from the top), the lower pair, the kicker; otherwise empty.</summary>
    private static List<int> TwoPairFirst(List<int> cards)
    {
        var t = Sorted(cards);
        if (TwoPair(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(t)) == 0)
        {
            return [];
        }

        var e = new List<int>(5);
        var n = 0;
        for (var l = t.Count - 1; l >= 1; l--)
        {
            for (var o = l - 1; o >= 0; o--)
            {
                if (N(t[l]) != N(t[o]))
                {
                    break;
                }

                n++;
            }

            if (n != 1)
            {
                n = 0;
            }

            if (n == 1)
            {
                e.Add(t[l]);
                e.Add(t[l - 1]);
                n = 0;
                break;
            }
        }

        foreach (var taken in e)
        {
            t.Remove(taken);
        }

        for (var d = 0; d < t.Count - 1; d++)
        {
            for (var v = d + 1; v < t.Count; v++)
            {
                if (N(t[d]) != N(t[v]) || N(t[d]) == NAt(e, 0))
                {
                    break;
                }

                n++;
            }

            if (n != 1)
            {
                n = 0;
            }

            if (n == 1)
            {
                e.Add(t[d]);
                e.Add(t[d + 1]);
                t.RemoveAt(d);
                t.RemoveAt(d);
                break;
            }
        }

        TakeFirst(t, e, c => N(c) != NAt(e, 0) && N(c) != NAt(e, 2));
        return e.Count == 5 ? e : [];
    }

    /// <summary>getThung (BV:3051-3077), five cards: sorted by suit then rank when they are a flush; otherwise empty.</summary>
    private static List<int> FlushFirst(List<int> cards)
    {
        if (Flush(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(cards)) == 0)
        {
            return [];
        }

        var bySuit = cards.OrderBy(S).ThenBy(N).ToList();
        return bySuit.Count == 5 ? bySuit : [];
    }

    /// <summary>
    /// sosanhChi1(i, t) (BV:3440-3483): two three-card rows (also the leftovers of a two-pair or a pair in
    /// <see cref="CompareFive"/>). Positive: <paramref name="i"/> is stronger. Equal scores: high cards top down, or the
    /// kicker after the pair; anything else equal is a tie.
    /// </summary>
    public static int CompareThree(List<int> i, List<int> t)
    {
        i = Sorted(i);
        t = Sorted(t);
        var e = Mark(t);
        var n = Mark(i);
        if (e > n)
        {
            return -1;
        }

        if (e < n)
        {
            return 1;
        }

        if (e == 0)
        {
            for (var at = 2; at >= 0; at--)
            {
                var u = NAtOrZero(t, at);
                var d = NAtOrZero(i, at);
                if (u > d)
                {
                    return -1;
                }

                if (u < d)
                {
                    return 1;
                }
            }

            return 0;
        }

        var v = PairFirst(t);
        var k = PairFirst(i);
        if (NAtOrZero(v, 2) < NAtOrZero(k, 2))
        {
            return 1;
        }

        if (NAt(v, 2) == NAt(k, 2))
        {
            return 0;
        }

        return NAtOrZero(v, 2) > NAtOrZero(k, 2) ? -1 : 0;
    }

    /// <summary>
    /// sosanhChi2vsChi1(i, t) (BV:3485-3538): a five-card row <paramref name="i"/> against a three-card row
    /// <paramref name="t"/> — the middle against "Chi 3", the first half of "Binh Lủng". Positive or zero: not fouled here.
    /// 🔴 Quirks kept: two high-card rows equal on the three cards compared return 1; two pairs of the same rank compare
    /// the five-card row's highest kicker with the three-card row's kicker, then its next kickers with the PAIR's cards.
    /// </summary>
    public static int CompareFiveWithThree(List<int> i, List<int> t)
    {
        i = Sorted(i);
        t = Sorted(t);
        var e = Mark(i);
        var n = Mark(t);
        if (e > n)
        {
            return 1;
        }

        if (e < n)
        {
            return -1;
        }

        if (e == 0)
        {
            for (var (five, three) = (4, 2); three >= 0; five--, three--)
            {
                var d = NAtOrZero(i, five);
                var u = NAtOrZero(t, three);
                if (d > u)
                {
                    return 1;
                }

                if (d < u)
                {
                    return -1;
                }
            }

            return 1;
        }

        if (e > 204)
        {
            return 1;
        }

        if (e > 68)
        {
            var v = PairFirst(t);
            var k = PairFirst(i);
            for (var (five, three) = (4, 2); three >= 0; five--, three--)
            {
                var a = NAtOrZero(k, five);
                var b = NAtOrZero(v, three);
                if (a > b)
                {
                    return 1;
                }

                if (a < b)
                {
                    return -1;
                }

                if (NAt(k, five) != NAt(v, three))
                {
                    return 0;
                }
            }

            return 0;
        }

        return 0;
    }

    /// <summary>
    /// sosanhChi3vsChi2(i, t) (BV:3540-3627): two five-card rows — the "Chi 1" row against the middle (the second half of
    /// "Binh Lủng"). Positive: <paramref name="i"/> is stronger. Equal scores break ties only for a two-pair, a pair, high
    /// cards and a flush; anything else equal is a tie. 🔴 Bug kept: two high-card rows compare their two top cards, then
    /// go on only while the next rank is EQUAL — K-Q-9 against K-Q-8 is a tie.
    /// </summary>
    public static int CompareFive(List<int> i, List<int> t)
    {
        i = Sorted(i);
        t = Sorted(t);
        var e = Mark(i);
        var n = Mark(t);
        if (e > n)
        {
            return 1;
        }

        if (e < n)
        {
            return -1;
        }

        if (e > 136 && e < 204)
        {
            var l = TwoPairFirst(i);
            var o = TwoPairFirst(t);
            return CompareThree(DropTwo(l), DropTwo(o));
        }

        if (e > 68 && e < 136)
        {
            var s = DropTwo(PairFirst(i));
            var r = DropTwo(PairFirst(t));
            r.Sort();
            s.Sort();
            return CompareThree(s, r);
        }

        if (e == 0)
        {
            int G(int at) => NAt(i, at);
            int F(int at) => NAt(t, at);
            if (G(4) > F(4))
            {
                return 1;
            }

            if (G(4) < F(4))
            {
                return -1;
            }

            if (G(3) > F(3))
            {
                return 1;
            }

            if (G(3) < F(3))
            {
                return -1;
            }

            if (G(2) == F(2) && G(1) == F(1))
            {
                return G(0) > F(0) ? 1 : G(0) < F(0) ? -1 : 0;
            }

            return 0;
        }

        if (e > 340 && e < 408)
        {
            var z = FlushFirst(i);
            var j = FlushFirst(t);
            for (var at = 3; at >= 0; at--)
            {
                var a = NAtOrZero(z, at);
                var b = NAtOrZero(j, at);
                if (a > b)
                {
                    return 1;
                }

                if (a < b)
                {
                    return -1;
                }

                if (NAt(z, at) != NAt(j, at))
                {
                    return 0;
                }
            }

            return 0;
        }

        return 0;
    }

    private static List<int> DropTwo(List<int> list) => list.Count > 2 ? list.GetRange(2, list.Count - 2) : [];

    // ── getSpecialCard (BV:3629-3636) ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// How many chi a row wins when it wins, by the client's <c>t</c>: 1 the "Chi 1" five-card row, 2 the middle, 3 the
    /// three-card row. The client's own table, the same as the labels' keys in textclient.ts:295-300
    /// (<c>binh_xam+2</c>, <c>binh_culu+1</c>, <c>binh_tuquy+6</c>, <c>binh_tps+8</c>, <c>binh_tuquy+3</c>, <c>binh_tps+4</c>).
    /// </summary>
    public static int Multiplier(int mark, int t)
    {
        var m = 1;
        if (t == 3 && mark > 204)
        {
            m = 3;
        }

        if (t == 2)
        {
            if (mark > 408)
            {
                m = 2;
            }

            if (mark > 476)
            {
                m = 7;
            }

            if (mark > 544)
            {
                m = 9;
            }
        }

        if (t == 1)
        {
            if (mark > 476)
            {
                m = 4;
            }

            if (mark > 544)
            {
                m = 5;
            }
        }

        return m;
    }

    // ── getMarkMauBinh (BV:2551-2561) and its checks ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// The view's local verdict on a hand: 0, or 10 three straights · 11 three flushes · 12 six pairs · 16 five pairs and
    /// a triple · 13 thirteen of one colour · 14 a dragon. Later checks win (the client assigns in this order).
    /// 🔴 Bug kept: checkSanhRongDongHoa divides without rounding (BV:2469) and never says 15, so a dragon of one suit
    /// is 14 here.
    /// </summary>
    /// <param name="front">The three-card row ("Chi 3"), in the client's order.</param>
    /// <param name="middle">The middle row.</param>
    /// <param name="back">The "Chi 1" five-card row.</param>
    public static int LocalNatural(IReadOnlyList<Card> front, IReadOnlyList<Card> middle, IReadOnlyList<Card> back)
    {
        var all = front.Concat(middle).Concat(back).ToList();
        if (all.Count != 13)
        {
            throw new ArgumentException("A hand is thirteen cards.", nameof(front));
        }

        var t = 0;
        if (ThreeStraights(front, middle, back))
        {
            t = 10;
        }

        if (ThreeFlushes(front, middle, back))
        {
            t = 11;
        }

        var pairs = SixPairs(all);
        if (pairs == 12)
        {
            t = 12;
        }

        if (pairs == 16)
        {
            t = 16;
        }

        var codes = all.Select(EncodeCard).ToList();
        codes.Sort();
        if (codes[12] <= 26 || codes[0] >= 27)
        {
            t = 13;
        }

        if (all.Select(c => c.Rank).Distinct().Count() == 13)
        {
            t = 14;
        }

        if ((codes[0] - 1) / 13.0 == (codes[12] - 1) / 13.0)
        {
            t = 15;
        }

        return t;
    }

    /// <summary>encodeCard() (MauBinh_CardLib.ts:54-56): 13 × (S − 1) + N − 1 — ♠ 1…13, ♣ 14…26, ♦ 27…39, ♥ 40…52.</summary>
    private static int EncodeCard(Card card) => (13 * (int)card.Suit) + card.Rank - 1;

    /// <summary>checkMauBinh3Sanh (BV:2528-2549): both five-card rows a straight and the three-card row Q-K-A, A-2-3 or three in a row.</summary>
    private static bool ThreeStraights(IReadOnlyList<Card> front, IReadOnlyList<Card> middle, IReadOnlyList<Card> back)
    {
        if (Straight(Sorted(middle)) == 0 || Straight(Sorted(back)) == 0)
        {
            return false;
        }

        var h = front.Select(c => c.Rank).Order().ToArray();
        return (h[0] == 12 && h[1] == 13 && h[2] == 14)
            || (h[0] == 2 && h[1] == 3 && h[2] == 14)
            || (h[0] + 1 == h[1] && h[1] + 1 == h[2]);
    }

    /// <summary>checkMauBinh3Thung (BV:2519-2526): both five-card rows a flush and the three-card row one suit.</summary>
    private static bool ThreeFlushes(IReadOnlyList<Card> front, IReadOnlyList<Card> middle, IReadOnlyList<Card> back) =>
        Flush(Sorted(middle)) != 0 && Flush(Sorted(back)) != 0 && front[0].Suit == front[1].Suit && front[0].Suit == front[2].Suit;

    /// <summary>
    /// checkMauBinh6Doi (BV:2485-2517): pair cards off greedily; six pairs and the last card's rank among them ⇒ 16 (five
    /// pairs and a triple), six pairs otherwise ⇒ 12, else −1. Four of a rank are two pairs.
    /// </summary>
    private static int SixPairs(List<Card> hand)
    {
        var t = new List<Card>(hand);
        var e = new List<Card>();
        var n = 0;
        do
        {
            if (t.Count <= 1)
            {
                break;
            }

            var l = false;
            var s = t[n];
            for (var r = n + 1; r < t.Count; r++)
            {
                var u = t[r];
                if (s.Rank == u.Rank)
                {
                    t.Remove(s);
                    t.Remove(u);
                    e.Add(s);
                    e.Add(u);
                    l = true;
                    break;
                }
            }

            if (!l)
            {
                n++;
            }
        }
        while (n < t.Count);

        if (e.Count != 12)
        {
            return -1;
        }

        var v = t[0];
        return e.Any(p => p.Rank == v.Rank) ? 16 : 12;
    }

    private static List<int> Sorted(List<int> keys)
    {
        var sorted = new List<int>(keys);
        sorted.Sort();
        return sorted;
    }

    private static int[] Sorted(IReadOnlyList<Card> cards)
    {
        var keys = cards.Select(Key).ToArray();
        Array.Sort(keys);
        return keys;
    }
}
