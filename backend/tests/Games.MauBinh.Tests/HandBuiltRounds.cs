using System.Collections.Immutable;
using System.Globalization;
using static Games.MauBinh.Tests.TestCards;

namespace Games.MauBinh.Tests;

/// <summary>
/// Rounds laid out by hand, each built to show one rule of the money: every row bonus won, every Mậu Binh against rows, and
/// each pair of standings (Mậu Binh, Binh Lủng, rows) against each other, with and without a scoop. The hands are the same
/// for every variant of the rules; what each variant pays for them is written beside that variant's tests, worked out by
/// hand (docs/cong/SO-LUAT-NHOM-A.md §13).
/// <para>
/// In every two-seat round built for a bonus, seat 0's bonus row wins and seat 1 wins the two other rows, so the cell stands
/// alone and nobody is scooped.
/// </para>
/// </summary>
internal static class HandBuiltRounds
{
    // Thirteen cards that are a dragon of mixed suits (also three straights as laid out: the dragon is what it is paid as).
    private const string Dragon = "As Kc Qd Jh Ts | 9s 8c 7d 6h 5s | 4c 3d 2h";

    // Thirteen cards laid out as three straights, and nothing higher (a five twice, no two: not a dragon).
    private const string ThreeStraights = "Ts Jc Qd Kh As | 5c 6d 7h 8s 9c | 3d 4h 5s";

    // Rows, sound, and no Mậu Binh (five pairs): the plain seat a Mậu Binh is paid by.
    private const string Plain = "Ah Ac Kh Kd 9h | Qh Qc Jd Td 7h | Th 8h 8d";

    // Two hands out of order (the middle beats "Chi 1"), from different cards: "Binh Lủng".
    private const string FouledOne = "2c 3c 5d 7c 9d | Ah Ac Kh Kd Qh | Qc Jd Td";
    private const string FouledTwo = "2s 3s 5h 7s 9h | As Ad Ks Kc Qs | Qd Js Ts";

    // Three hands where the first scoops the other two, and the third beats the second in two rows.
    private const string Scooper = "Ks Kc Kd 3s 3c | 2h 5h 8h Th Ah | As Ad 9c";
    private const string ScoopedOne = "Js Jc Jd 6s 7c | Qs Qc 5d 6d 7d | Kh Qh 2d";
    private const string ScoopedTwo = "Ts Tc Td 8s 8c | 9s 9d 4d 3d 2c | Ac Jh 4h";

    // A hand that scoops the next with three row bonuses.
    private const string BonusScooper = "9s 9c 9d 9h 2s | 7s 7c 7d 3s 3c | 5s 5c 5d";
    private const string BonusScooped = "Ks Kh 6s 6c Ac | Qs Qh 4d 8c Td | Jd Jh 2d";

    /// <summary>By name: the seats of each round, the Mậu Binh each declared.</summary>
    public static ImmutableSortedDictionary<string, ImmutableArray<SeatPlay>> All { get; } = new Dictionary<string, ImmutableArray<SeatPlay>>
    {
        // ── A bonus row won, against two rows lost ───────────────────────────────────────────────────────────────────
        ["bonus: Chi 1 four of a kind"] = [Play(0, "7s 7c 7d 7h 2s | 9s 9c 4d 5h 3s | Ks 8c 6d"), Play(1, "Qs Qc 2d 3h 4c | Jd Jh 6s 8d 2c | Ad Kh 5c")],
        ["bonus: Chi 1 straight flush"] = [Play(0, "9h Th Jh Qh Kh | 9s 9c 4d 5s 3s | Ks 8c 6d"), Play(1, "Qs Qc 2d 3h 4c | Jd Js 6s 8d 2c | Ad Kd 5c")],
        ["bonus: middle full house"] = [Play(0, "Ks Kc Kd 2s 2c | 9s 9c 9d 3h 3s | Qh 8c 6d"), Play(1, "As Ac Ad 4h 4c | 2h 5h 7h Jh Kh | Ah Td 5d")],

        // The middle's four of a kind wins, and so does the "Chi 1" four of a kind above it.
        ["bonus: middle four of a kind"] = [Play(0, "As Ac Ad Ah 2s | 8s 8c 8d 8h 3s | Ks 9c 6d"), Play(1, "Kc Kd Kh 4s 4c | Qh Jh 9h 5h 2h | Qs Qc 3d")],

        // The middle's straight flush wins; the "Chi 1" straight flush above it loses to a royal one, which takes its own 5.
        ["bonus: middle straight flush"] = [Play(0, "9h Th Jh Qh Kh | 4s 5s 6s 7s 8s | Kc 9c 2d"), Play(1, "Ts Js Qs Ks As | Ac Ad Ah 3c 3d | Qc Qd 5h")],
        ["bonus: three-card row triple"] = [Play(0, "Qs Qc Qd 5h 3s | Js Jc Jd 4h 2s | 8s 8c 8d"), Play(1, "2c 2d 2h 6s 6c | 4c 5d 6h 7s 8h | As Ah 9c")],

        // ── Rows against rows ────────────────────────────────────────────────────────────────────────────────────────
        // Seat 1 wins two rows and ties the middle: a tie is 0, and no scoop.
        ["rows: a tied row"] = [Play(0, "Ts Tc 3d 4h 6c | As Kc 9d 7h 2s | Qd 8s 3s"), Play(1, "Js Jc 3c 4d 6d | Ac Kd 9h 7c 2d | Ks 8d 3h")],
        ["rows: sap ham"] = [Play(0, Scooper), Play(1, ScoopedOne)],
        ["rows: sap lang"] = [Play(0, Scooper), Play(1, ScoopedOne), Play(2, ScoopedTwo)],

        // Seat 0 scoops seat 1 but loses the three-card row to seat 2: "Sập Hầm" once, no "Sập Làng".
        ["rows: scoop one of two"] =
        [
            Play(0, "Ks Kc Kd 3s 3c | 2h 5h 8h Th Ah | Qd 9c 4s"),
            Play(1, "Js Jc Jd 6s 7c | Qs Qc 5d 6d 7d | Jh 8d 2d"),
            Play(2, "Ts Tc Td 8s 8c | 9s 9d 4d 3d 2c | Ac Kh 7h"),
        ],

        // Scoops won with row bonuses ("Chi 1" four of a kind, middle full house, three-card triple): what the scooped seat lost
        // to the scooper is more than 3 chi. With a third seat that beats the second in every row.
        ["rows: sap ham with bonuses"] = [Play(0, BonusScooper), Play(1, BonusScooped)],
        ["rows: sap lang with bonuses"] = [Play(0, BonusScooper), Play(1, BonusScooped), Play(2, "As Ah Kc Kd 2c | Ts Th 8d 8h 3d | Qc Qd 4c")],

        // The most rows can take: two straight flushes and a triple of aces scoop three seats. Seat 1 scoops seats 2 and 3, seat 2
        // scoops seat 3, each with a middle full house.
        ["rows: the hold"] =
        [
            Play(0, "Ts Js Qs Ks As | 5h 6h 7h 8h 9h | Ad Ac Ah"),
            Play(1, "Kh Kd Kc 2s 2d | Qh Qd Qc 3s 3d | Jh Jd 4s"),
            Play(2, "Tc Td Th 4c 4d | 9c 9d 9s 5c 5d | 8c 8d 6s"),
            Play(3, "7c 7d 7s 2c 2h | 3c 3h 6c 6d Jc | 8s 5s 4h"),
        ],

        // "Sập Làng" among the three compared seats, and a fourth seat fouled: it is in nobody's scoop.
        ["rows: sap lang beside a foul"] = [Play(0, Scooper), Play(1, ScoopedOne), Play(2, ScoopedTwo), Play(3, "2s 3h 6c 8d Qd | 4c 4s 5c 5s 7s | 6h 7h 9h")],

        // ── Each Mậu Binh against rows ───────────────────────────────────────────────────────────────────────────────
        ["natural: three straights"] = [Play(0, ThreeStraights, NaturalKind.ThreeStraights), Play(1, "Ks Kc 7s 8d 2c | Qs Qc 3c 5d 9d | Js Jh 4d")],
        ["natural: three flushes"] = [Play(0, "2h 5h 9h Jh Kh | 2s 5s 8s Ts Qs | 4c 7c Ac", NaturalKind.ThreeFlushes), Play(1, "Ks Kc 7s 8d 2c | Qd Qc 3c 5d 9d | Js Jd 4d")],
        ["natural: six pairs"] = [Play(0, "6s 6h 5s 5h 8s | 4s 4c 3s 3c 2s | 2c 7s 7c", NaturalKind.SixPairs), Play(1, Plain)],
        ["natural: five pairs and a triple"] = [Play(0, "6s 6c 6d 5s 5c | 4s 4c 3s 3c 7s | 2s 2c 7c", NaturalKind.FivePairsAndTriple), Play(1, Plain)],
        ["natural: one colour"] = [Play(0, "Ah Kh Qh Jh 9h | Ad Kd Qd Jd 9d | 2h 2d 3h", NaturalKind.OneColor), Play(1, "As Ac Ks Kc 9s | Qs Qc Js 7h 6c | Ts 8s 8c")],
        ["natural: dragon"] = [Play(0, Dragon, NaturalKind.Dragon), Play(1, Plain)],
        ["natural: dragon of one suit"] = [Play(0, "As Ks Qs Js Ts | 9s 8s 7s 6s 5s | 4s 3s 2s", NaturalKind.DragonOneSuit), Play(1, Plain)],

        // ── Mậu Binh and Binh Lủng against each other ────────────────────────────────────────────────────────────────
        ["pair: a higher Mau Binh over a lower one"] = [Play(0, Dragon, NaturalKind.Dragon), Play(1, "Ah Ad Kh Kd Tc | Qh Qc Js Jc 9h | 9d 8h 8d", NaturalKind.SixPairs)],
        ["pair: equal Mau Binh draw"] = [Play(0, ThreeStraights, NaturalKind.ThreeStraights), Play(1, "Ah Ad Ks Kc Th | Qs Qc Js Jd 9h | 9d 8h 8d", NaturalKind.SixPairs)],
        ["pair: a Mau Binh over a foul"] = [Play(0, Dragon, NaturalKind.Dragon), Play(1, FouledOne)],
        ["pair: two fouls"] = [Play(0, FouledOne), Play(1, FouledTwo)],
        ["pair: a foul against bonus rows"] = [Play(0, FouledOne), Play(1, "8s 8h 8c 8d 4s | 6s 6h 6d 3h 3s | Ts 9s 2h")],
        ["pair: a foul against rows"] = [Play(0, FouledOne), Play(1, "8s 8h 8c 4h 4s | 6s 6h 6d 3h 5s | Ts 9s 2h")],
        ["pair: a Mau Binh, a foul and rows"] = [Play(0, Dragon, NaturalKind.Dragon), Play(1, FouledOne), Play(2, "8s 8d 8h 4s 4d | 6s 6c 6d 2s 3s | Ks Qs Jc")],
    }.ToImmutableSortedDictionary(StringComparer.Ordinal);

    /// <summary>The names, for a theory.</summary>
    public static TheoryData<string> Names() => new(All.Keys);

    /// <summary>
    /// A settlement in one line, seat by seat: the standing (" F" a foul, the Mậu Binh's name), the <c>gr</c> cells of the three
    /// rows ("Chi 1" / middle / three-card row, one cell per other seat by ascending seat), then <c>psh</c>, <c>psl</c>,
    /// <c>rp</c> and <c>tp</c>.
    /// </summary>
    public static string Describe(Settlement settlement) => string.Join("; ", settlement.Seats.Select(Describe));

    private static string Describe(SeatResult seat)
    {
        var standing = seat.Standing switch
        {
            SeatStanding.Fouled => " F",
            SeatStanding.Natural => $" {seat.Natural}",
            _ => string.Empty,
        };
        var rows = string.Join(" / ", seat.Rows.Select(row => string.Join(' ', row.Select(cell => cell.Chi.ToString(CultureInfo.InvariantCulture)))));
        return string.Create(CultureInfo.InvariantCulture, $"{seat.Seat}{standing}: {rows} | sh {seat.Scoop} sl {seat.ScoopAll} rp {seat.Showdown} = {seat.Total}");
    }
}
