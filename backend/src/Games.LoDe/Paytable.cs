using System.Globalization;

namespace Games.LoDe;

/// <summary>
/// What a ticket costs and pays: <see cref="PayCount"/> units of its stake per number (the client's <c>pay_number</c>,
/// "thanh toán N lô"), and <see cref="RateBp"/> ten-thousandths of a unit back per match (the client's <c>rate</c>, "1 ăn
/// N": 98 is 980,000). Integers only (CLAUDE.md rule 8): a rate like 2.9 is 29,000.
/// </summary>
public readonly record struct Price(int PayCount, long RateBp)
{
    /// <summary>The ten-thousandths a rate is counted in.</summary>
    public const long RateScale = 10_000;

    /// <summary>
    /// A rate kept in ten-thousandths as the decimal number it is — 980000 is "98", 29000 is "2.9" —, computed in whole numbers, never through
    /// a double (CLAUDE.md rule 8): what every page that names a rate writes (the client prints "1 ăn " + rate, LDSTModePicker.ts:124).
    /// </summary>
    public static string RateText(long rateBp)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rateBp);
        var whole = (rateBp / RateScale).ToString(CultureInfo.InvariantCulture);
        var part = rateBp % RateScale;
        return part == 0 ? whole : whole + "." + part.ToString("D4", CultureInfo.InvariantCulture).TrimEnd('0');
    }
}

/// <summary>
/// The prices the owner approved on 2026-10-28 (docs/THIET-KE-LO-DE.md §4.3), by kind and layout. Every one keeps the
/// house ahead — a return below 100 % — and the lô, đề and 3 càng kinds charge one unit per number of the sheet they look
/// at (pay count = <see cref="BetKinds.Coverage"/>). The database's catalog is seeded with exactly these and checked against
/// them; a ticket keeps the price it was sold at.
/// </summary>
public static class Paytable
{
    public static Price Approved(BetKind kind, SheetLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (!BetKinds.IsOffered(kind, layout))
        {
            throw new ArgumentException($"{kind} is not offered on a {layout} sheet.", nameof(kind));
        }

        var north = ReferenceEquals(layout, SheetLayout.North);
        return kind switch
        {
            BetKind.AnyPrize2 => new(north ? 27 : 18, 980_000),              // 1 ăn 98
            BetKind.AnyPrize3 => new(north ? 23 : 17, 9_500_000),            // 1 ăn 950
            BetKind.AllOf2 => new(1, north ? 170_000 : 360_000),             // 17 / 36
            BetKind.AllOf3 => new(1, north ? 750_000 : 2_400_000),           // 75 / 240
            BetKind.AllOf4 => new(1, north ? 3_500_000 : 17_000_000),        // 350 / 1,700
            BetKind.NoneOf4 => new(1, north ? 29_000 : 20_000),              // 2.9 / 2
            BetKind.NoneOf8 => new(1, north ? 90_000 : 43_000),              // 9 / 4.3
            BetKind.NoneOf10 => new(1, north ? 160_000 : 64_000),            // 16 / 6.4
            BetKind.SpecialTens or BetKind.SpecialUnits => new(1, 98_000),   // 9.8
            BetKind.Special2 or BetKind.Head2 => new(1, 980_000),            // 98
            BetKind.HeadAndSpecial2 => new(2, 980_000),                      // 98, two numbers of the sheet
            BetKind.Special3 or BetKind.Head3 => new(1, 9_500_000),          // 950
            BetKind.HeadAndSpecial3 => new(2, 9_500_000),                    // 950, two numbers of the sheet
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a bet kind of Lô Đề."),
        };
    }
}
