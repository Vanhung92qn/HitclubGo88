namespace Games.MauBinh.FlatScoops;

/// <summary>
/// Mậu Binh as Sunwin plays it: the rules the owner settled on 2026-10-27 (docs/THIET-KE-MAU-BINH.md §2, L1–L4). The name says
/// what sets it apart: a scoop and a foul cost a FLAT number of chi, whatever the rows were worth.
/// <list type="bullet">
/// <item>L1, a row's multiplier: the Sunwin client's own table (<c>getSpecialCard</c>, BV:3629-3636) — a triple in the three-card
/// row 3; in the middle a full house 2, four of a kind 7, a straight flush 9; in the "Chi 1" row four of a kind 4, a straight
/// flush 5; anything else 1.</item>
/// <item>L2, "Sập Hầm": <see cref="ScoopChi"/> more from a seat that lost all three rows. "Sập Làng": <see cref="ScoopAllChi"/>
/// more from each seat, cumulative with the scoop.</item>
/// <item>L4, "Binh Lủng": <see cref="FouledChi"/> to every compared seat, its rows' bonuses or not; judged by the Sunwin client's own
/// comparisons, quirks and all.</item>
/// </list>
/// </summary>
public sealed class FlatScoopsRules : IMauBinhRules
{
    /// <summary>"Sập Hầm": 3 chi more from a seat that lost all three rows.</summary>
    public const int ScoopChi = 3;

    /// <summary>"Sập Làng": 6 chi more from each seat, cumulative with the scoop.</summary>
    public const int ScoopAllChi = 6;

    /// <summary>"Binh Lủng" pays this to every compared seat (three rows lost and scooped).</summary>
    public const int FouledChi = 6;

    /// <summary>
    /// The most one seat can lose to one other in chi: the highest Mậu Binh (100) — more than rows ever take (the best
    /// "Chi 1" row 5, middle 9, three-card row 3, scoop 3, scoop-all 6: 26) and more than a foul (6).
    /// </summary>
    public const int MaximumChiPerOpponent = Naturals.HighestPayout;

    private FlatScoopsRules()
    {
    }

    /// <summary>The rules every round of Sunwin's Mậu Binh is played under.</summary>
    public static FlatScoopsRules Rules { get; } = new();

    int IMauBinhRules.MaximumChiPerOpponent => MaximumChiPerOpponent;

    /// <summary>The Sunwin client's score, every row as it is (<see cref="ClientRules.Mark(ReadOnlySpan{Card})"/>).</summary>
    public int Mark(ReadOnlySpan<Card> row) => ClientRules.Mark(row);

    /// <summary>The client's <c>getSpecialCard</c> (BV:3629-3636); the owner chose the client's table, 2026-10-27 (L1).</summary>
    public int RowMultiplier(int mark, RowPosition position) => ClientRules.Multiplier(mark, (int)position + 1);

    /// <summary>
    /// Exactly as the Sunwin client decides it while the player arranges (updateTextBinh, BV:2954): sound when the middle is not
    /// below the three-card row (sosanhChi2vsChi1) and the "Chi 1" row is not below the middle (sosanhChi3vsChi2), both by the
    /// client's own comparisons, quirks and all.
    /// </summary>
    public bool IsFouled(Arrangement arrangement)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        var front = ClientRules.Keys(arrangement.Front);
        var middle = ClientRules.Keys(arrangement.Middle);
        var back = ClientRules.Keys(arrangement.Back);
        return !(ClientRules.CompareFiveWithThree(middle, front) >= 0 && ClientRules.CompareFive(back, middle) >= 0);
    }

    /// <summary>Flat, whatever the rows lost.</summary>
    int IMauBinhRules.ScoopChi(int rowsLost) => ScoopChi;

    /// <summary>Flat, whatever the rows lost.</summary>
    int IMauBinhRules.ScoopAllChi(int rowsLost) => ScoopAllChi;

    /// <summary>Flat, whatever the compared seat's rows are worth.</summary>
    int IMauBinhRules.FouledChi(int rowsWorth) => FouledChi;
}
