namespace Platform.GameHost.Games.Baccarat;

/// <summary>
/// Amounts as a person makes them at Kim Tài's table and as the client draws them — Sicbo's chips (SicboChips) over Kim Tài's
/// own: the client has no all-in, every amount is a sum of its chips (<c>rob</c> 1K … 50M with a 2M, Config3971.ts:63,
/// <see cref="BaccaratNarration.Chips"/>), so a multiple of 1,000. It flies a bet as one flight of at most
/// <see cref="MostDrawn"/> chips, split greedily (ChipManager3971.ts:404-420, <c>getChipsByValue(amount, [], maxChipsOnColumn)</c>):
/// the chips are canonical — the greedy split of a sum is its fewest chips, and the greedy split of the first chips of one
/// is those chips — so an amount's chips are the ones the client draws.
/// </summary>
internal static class BaccaratChips
{
    /// <summary>The most chips a flight shows (Config3971.ts:68 <c>maxChipsOnColumn</c> 5; Sicbo's 6): an amount of more shows five.</summary>
    public const int MostDrawn = 5;

    /// <summary>The smallest chip, and the one a person throws in now and then: 1K.</summary>
    public const long Smallest = 1_000;

    /// <summary>The other small chip: 5K.</summary>
    public const long Five = 5_000;

    /// <summary>How many chips the greedy split of <paramref name="amount"/> holds (none for 0).</summary>
    public static int Count(long amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        var count = 0;
        var left = amount;
        for (var i = BaccaratNarration.Chips.Count - 1; i >= 0 && left > 0; i--)
        {
            var chip = BaccaratNarration.Chips[i];
            count += (int)(left / chip);
            left %= chip;
        }

        return count;
    }

    /// <summary>
    /// An amount of <paramref name="chips"/> chips near <paramref name="wanted"/>, none below <paramref name="smallest"/>:
    /// wanted's greedy split, its largest chips kept — a person stops clicking — or, short of chips, the smallest chips added
    /// that each make the split one longer. With <paramref name="chips"/> at <see cref="MostDrawn"/> — "five or more" — every
    /// chip of wanted is kept.
    /// </summary>
    public static long Shape(long wanted, int chips, long smallest)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(chips, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(chips, MostDrawn);
        var amount = Math.Max(smallest, Math.Max(0, wanted) / smallest * smallest);
        if (chips < MostDrawn && Count(amount) > chips)
        {
            amount = Kept(amount, chips);
        }

        while (Count(amount) < chips && OneMore(amount, smallest) is { } longer)
        {
            amount = longer;
        }

        return amount;
    }

    /// <summary>
    /// <paramref name="amount"/> with a small chip in it — its last chip swapped for <paramref name="smallChip"/> (1K or 5K),
    /// as many chips as before — unless it holds one already (its thousands are not 0).
    /// </summary>
    public static long WithSmallChip(long amount, long smallChip)
    {
        if (smallChip is not (Smallest or Five))
        {
            throw new ArgumentOutOfRangeException(nameof(smallChip), smallChip, "A small chip is 1K or 5K.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(amount, Smallest);
        return amount % 10_000 != 0 ? amount : amount - Last(amount) + smallChip;
    }

    // The first `chips` chips of amount's greedy split, added up.
    private static long Kept(long amount, int chips)
    {
        long kept = 0;
        var left = amount;
        for (var i = BaccaratNarration.Chips.Count - 1; i >= 0 && chips > 0; i--)
        {
            var chip = BaccaratNarration.Chips[i];
            var taken = Math.Min(chips, left / chip);
            kept += taken * chip;
            left -= taken * chip;
            chips -= (int)taken;
        }

        return kept;
    }

    // The smallest chip of the greedy split.
    private static long Last(long amount)
    {
        var left = amount;
        long last = 0;
        for (var i = BaccaratNarration.Chips.Count - 1; i >= 0 && left > 0; i--)
        {
            var chip = BaccaratNarration.Chips[i];
            if (left >= chip)
            {
                last = chip;
                left %= chip;
            }
        }

        return last;
    }

    // amount with the smallest chip, at least `smallest`, that makes its split one chip longer; null when none does.
    private static long? OneMore(long amount, long smallest)
    {
        var count = Count(amount);
        foreach (var chip in BaccaratNarration.Chips)
        {
            if (chip >= smallest && Count(amount + chip) == count + 1)
            {
                return amount + chip;
            }
        }

        return null;
    }
}
