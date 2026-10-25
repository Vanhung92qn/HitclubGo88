using Platform.Protocol.XocDia.TuLinh;

namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// Amounts as a person makes them at a Tứ Linh room and as the client shows them. The client has no all-in: a bet is one click
/// of one of its thirteen chips (<see cref="XocDiaTuLinhWire.Chips"/>, 1K … 500M), one 900 a click (XocDiaTuLinhGameView.ts:1434-1438),
/// and a bettor's chip flies as ONE chip — the largest not above its amount (GV:2271-2278) — so a seat's bet is a chip. A
/// crowd's flight is a sum of a few chips (the client flies one chip for it, any chip: GV:2217-2221): its money is what the
/// gates' totals show.
/// </summary>
internal static class XocDiaTuLinhChips
{
    /// <summary>The smallest chip: every amount is a multiple of it.</summary>
    public const long Smallest = 1_000;

    /// <summary>The chips as the virtual table clicks them (<see cref="XocDiaVirtualChips"/>): the client's, in whole thousands.</summary>
    public static XocDiaVirtualChips Virtual { get; } = new(XocDiaTuLinhWire.Chips, Smallest);

    /// <summary>The chip a click of <paramref name="wanted"/> makes: the largest chip not above it, the smallest at the least.</summary>
    public static long Click(long wanted)
    {
        var chips = XocDiaTuLinhWire.Chips;
        for (var i = chips.Count - 1; i >= 0; i--)
        {
            if (wanted >= chips[i])
            {
                return chips[i];
            }
        }

        return chips[0];
    }

    /// <summary>How many chips the greedy split of <paramref name="amount"/> holds (none for 0).</summary>
    public static int Count(long amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        var chips = XocDiaTuLinhWire.Chips;
        var count = 0;
        var left = amount;
        for (var i = chips.Count - 1; i >= 0 && left > 0; i--)
        {
            count += (int)(left / chips[i]);
            left %= chips[i];
        }

        return count;
    }

    /// <summary>
    /// An amount near <paramref name="wanted"/> of at most <paramref name="chips"/> chips: the first chips of wanted's greedy
    /// split — a person stops clicking — the smallest chip at the least.
    /// </summary>
    public static long Shape(long wanted, int chips)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(chips, 1);
        var all = XocDiaTuLinhWire.Chips;
        long kept = 0;
        var left = Math.Max(0, wanted) / Smallest * Smallest;
        for (var i = all.Count - 1; i >= 0 && chips > 0; i--)
        {
            var taken = Math.Min(chips, left / all[i]);
            kept += taken * all[i];
            left -= taken * all[i];
            chips -= (int)taken;
        }

        return Math.Max(Smallest, kept);
    }
}
