namespace Games.MauBinh.ScaledScoops;

/// <summary>
/// Mậu Binh as Go88 and Hitclub play it (docs/cong/SO-LUAT-NHOM-A.md §13). The name says what sets it apart: a scoop and a foul
/// cost what the rows were WORTH, row bonuses included, not a flat number of chi.
/// <list type="bullet">
/// <item>A row's multiplier: the help image of the client (<c>Help/luatCHoiMauBinh.png</c>) — a triple in the three-card row 6;
/// in the middle a full house 4, four of a kind 16, a straight flush 20; in the "Chi 1" row four of a kind 8, a straight
/// flush 10; anything else 1. The client has no table of its own: it shows the chi the server sends.</item>
/// <item>"Sập Hầm": the chi lost to the scooper by the three rows, once more (<see cref="ScoopChi"/>). "Sập Làng": twice that
/// more from each seat, cumulative with the scoop (<see cref="ScoopAllChi"/>): the owner's answer, 2026-12-14.</item>
/// <item>"Binh Lủng": twice what the compared seat's three rows are worth, bonuses included (<see cref="FouledChi"/>), and no
/// scoop on top; judged by the Go88 client's own test (<see cref="IsFouled"/>), held to the client by
/// Games.MauBinh.Tests.Go88ClientOracleTests.</item>
/// </list>
/// A row scores as the Go88 client scores it — as the Sunwin client does (§13.1, measured) — but for ONE row, ordered by the help
/// image where the client is not (<see cref="AceLowStraightFlushMark"/>). The Mậu Binh (<see cref="Naturals"/>) are the family's.
/// </summary>
public sealed class ScaledScoopsRules : IMauBinhRules
{
    /// <summary>"Xám chi cuối: 6 chi."</summary>
    public const int FrontTripleChi = 6;

    /// <summary>"Cù Lũ chi giữa: 4 chi."</summary>
    public const int MiddleFullHouseChi = 4;

    /// <summary>"Tứ Quý chi giữa: 16 chi."</summary>
    public const int MiddleFourOfAKindChi = 16;

    /// <summary>"Thùng Phá Sảnh chi giữa: 20 chi."</summary>
    public const int MiddleStraightFlushChi = 20;

    /// <summary>"Tứ Quý chi đầu: 8 chi."</summary>
    public const int BackFourOfAKindChi = 8;

    /// <summary>"Thùng Phá Sảnh chi đầu: 10 chi."</summary>
    public const int BackStraightFlushChi = 10;

    /// <summary>
    /// The most one seat can lose to one other in chi: three rows at their best (a straight flush in "Chi 1" 10, in the middle
    /// 20, a triple in the three-card row 6: 36), "Sập Hầm" as much again and "Sập Làng" twice: 144. More than the highest Mậu
    /// Binh (100) and than a foul (2 × 36).
    /// </summary>
    public const int MaximumChiPerOpponent = 4 * (BackStraightFlushChi + MiddleStraightFlushChi + FrontTripleChi);

    /// <summary>
    /// A-2-3-4-5 of one suit: the LOWEST straight flush, below 2-3-4-5-6 (550), as the help image orders straights — "Sảnh bắt đầu
    /// từ quân A là sảnh nhỏ nhất", with "Thùng phá sảnh lớn: 10, J, Q, K, A đồng chất" alone at the top (luatCHoiMauBinh.png, the
    /// same in Go88 and Hitclub; lead, 2026-12-14). The client scores it 558, its ace read high (<c>checkTPS</c>,
    /// MauBinhCheckCard.ts:223-230), equal to a royal flush: until its patch ships, its "Binh lủng" can say otherwise on a hand
    /// that holds this row and another straight flush. Still a straight flush: its bonus is a straight flush's.
    /// </summary>
    public const int AceLowStraightFlushMark = RowMark.StraightFlushBand + 5;

    private ScaledScoopsRules()
    {
    }

    /// <summary>The rules every round of the Go88 and Hitclub Mậu Binh is played under.</summary>
    public static ScaledScoopsRules Rules { get; } = new();

    int IMauBinhRules.MaximumChiPerOpponent => MaximumChiPerOpponent;

    /// <summary>
    /// The client's score (<see cref="ClientRules.Mark(ReadOnlySpan{Card})"/>), but A-2-3-4-5 of one suit
    /// <see cref="AceLowStraightFlushMark"/>: of the two rows the client scores 558, the one that holds a five.
    /// </summary>
    public int Mark(ReadOnlySpan<Card> row)
    {
        var mark = ClientRules.Mark(row);
        if (mark != RowMark.StraightFlushBand + Card.AceRank)
        {
            return mark;
        }

        foreach (var card in row)
        {
            if (card.Rank == 5)
            {
                return AceLowStraightFlushMark;
            }
        }

        return mark;
    }

    /// <summary>The table of the help image, by the band of the row's client score.</summary>
    public int RowMultiplier(int mark, RowPosition position) => position switch
    {
        RowPosition.Back => RowMark.KindOf(mark) switch
        {
            RowKind.StraightFlush => BackStraightFlushChi,
            RowKind.FourOfAKind => BackFourOfAKindChi,
            _ => 1,
        },
        RowPosition.Middle => RowMark.KindOf(mark) switch
        {
            RowKind.StraightFlush => MiddleStraightFlushChi,
            RowKind.FourOfAKind => MiddleFourOfAKindChi,
            RowKind.FullHouse => MiddleFullHouseChi,
            _ => 1,
        },
        RowPosition.Front => RowMark.KindOf(mark) == RowKind.Triple ? FrontTripleChi : 1,
        _ => throw new ArgumentOutOfRangeException(nameof(position), position, "A row is Back, Middle or Front."),
    };

    /// <summary>
    /// As the Go88 client decides it while the player arranges (<c>updateTextBinh</c>, MauBinhController.ts:811):
    /// <c>c &gt; l || c &gt; h || c === l &amp;&amp; soSanhMauThau(t, e) || l &gt; h || h === l &amp;&amp; soSanhMauThau(e, i)</c>,
    /// with <c>c, l, h</c> the scores of the three-card row, the middle and "Chi 1" — this version's scores (<see cref="Mark"/>):
    /// the client's test, the image's order. The client's <c>c &gt; h</c> never decides alone: with neither <c>c &gt; l</c> nor
    /// <c>l &gt; h</c>, c ≤ l ≤ h.
    /// </summary>
    public bool IsFouled(Arrangement arrangement)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        var front = arrangement.Front.AsSpan();
        var middle = arrangement.Middle.AsSpan();
        var back = arrangement.Back.AsSpan();
        var middleMark = Mark(middle);
        return Fouls(Mark(front), front, middleMark, middle) || Fouls(middleMark, middle, Mark(back), back);
    }

    /// <summary>"Sập Hầm": the rows lost to the scooper, once more.</summary>
    int IMauBinhRules.ScoopChi(int rowsLost)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rowsLost);
        return rowsLost;
    }

    /// <summary>"Sập Làng": the rows lost to the scooper, twice more.</summary>
    int IMauBinhRules.ScoopAllChi(int rowsLost)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rowsLost);
        return checked(2 * rowsLost);
    }

    /// <summary>"Mỗi chi thua đền x2": twice the compared seat's three rows, bonuses included.</summary>
    int IMauBinhRules.FouledChi(int rowsWorth)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rowsWorth);
        return checked(2 * rowsWorth);
    }

    /// <summary>
    /// One half of the client's test: the lower row (the three-card row under the middle, the middle under "Chi 1") is out of
    /// order when it scores above the upper row, or scores the same and <see cref="HighCardsAbove"/>.
    /// </summary>
    internal static bool Fouls(int lowerMark, ReadOnlySpan<Card> lower, int upperMark, ReadOnlySpan<Card> upper) =>
        lowerMark > upperMark || (lowerMark == upperMark && HighCardsAbove(lower, upper));

    /// <summary>
    /// The client's <c>soSanhMauThau</c> (MauBinhCheckCard.ts:235-249): both rows sorted by rank, then compared from the highest
    /// card down, as many cards as the shorter row has; true at the first place where the lower row's card is higher. Ranks only,
    /// pairs and odd cards alike: two pair against two pair reads the odd card among the pairs (§13.1).
    /// </summary>
    internal static bool HighCardsAbove(ReadOnlySpan<Card> lower, ReadOnlySpan<Card> upper)
    {
        Span<int> mine = stackalloc int[lower.Length];
        Span<int> theirs = stackalloc int[upper.Length];
        for (var i = 0; i < lower.Length; i++)
        {
            mine[i] = lower[i].Rank;
        }

        for (var i = 0; i < upper.Length; i++)
        {
            theirs[i] = upper[i].Rank;
        }

        mine.Sort();
        theirs.Sort();
        for (var n = 1; n <= Math.Min(mine.Length, theirs.Length); n++)
        {
            if (mine[^n] != theirs[^n])
            {
                return mine[^n] > theirs[^n];
            }
        }

        return false;
    }
}
