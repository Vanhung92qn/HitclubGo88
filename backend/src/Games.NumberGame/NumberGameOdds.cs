namespace Games.NumberGame;

/// <summary>
/// The rates of Number Game 609, worked out and never written down (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §1.5). A rate <b>includes the
/// stake</b> — the client pays <c>amount × bet_rate</c> (PDN:915) — and is carried in hundredths, so 7275 is the "72.75" the client
/// prints. Every segment has a row of its own, because the pool it is drawn from has shrunk.
/// <code>
/// rate = floor( 9700 × (balls still in the pool) / (100 × balls that win the gate) )
/// </code>
/// 97 % back, which is what the client's own running line says ("Tỉ lệ hoàn trả thắng cược lên đến 97%.", NGC:231); rounded <b>down</b>, so
/// the real return is never above 97 % and rounding never costs the house (CLAUDE.md §3.2 rule 8). A stake is a whole number of thousands
/// and a rate a whole number of hundredths, so <c>stake × rate / 100</c> is whole coins and nothing evaporates.
/// </summary>
public static class NumberGameOdds
{
    /// <summary>How much of a stake comes back, in ten-thousandths: 9,700 of 10,000 (CLAUDE.md §3.2 rule 8, a rate in whole ten-thousandths).</summary>
    public const int ReturnBasisPoints = 9_700;

    /// <summary>A rate is carried in hundredths of the stake.</summary>
    public const int RateScale = 100;

    /// <summary>
    /// The rate of a gate with this chance, in hundredths, the stake included. It comes back as 0 — the wire sends "0" and the client
    /// hides the gate (§1.3, §4.3) — in the two cases where there is nothing to offer:
    /// <list type="bullet">
    /// <item>the gate can no longer be won at all;</item>
    /// <item>🔴 it is so nearly certain that 97 % of it would not even return the stake. Next High over a ball of 1, 2 or 3 is such a
    /// gate — 73 of the 74 balls left are above a 2, and <c>floor(9700 × 74 / (100 × 73))</c> is 98, so a winning bet would come back with
    /// less than it went in with. A gate like that is shut, not opened at a loss (CLAUDE.md §3.2 rule 16).</item>
    /// </list>
    /// </summary>
    public static int RateHundredths(NumberGameChance chance)
    {
        if (chance.Outcomes < 1 || chance.Winning < 0 || chance.Winning > chance.Outcomes)
        {
            throw new ArgumentOutOfRangeException(nameof(chance), chance, "A chance wins none to all of one or more outcomes.");
        }

        if (!chance.Possible)
        {
            return 0;
        }

        var rate = (int)((long)ReturnBasisPoints * chance.Outcomes / ((long)RateScale * chance.Winning));
        return rate > RateScale ? rate : 0;
    }

    /// <summary>The rate of a gate on the pool as it now stands.</summary>
    public static int RateHundredths(NumberGamePool pool, NumberGameBet bet)
    {
        ArgumentNullException.ThrowIfNull(pool);
        return RateHundredths(pool.ChanceOf(bet));
    }

    /// <summary>
    /// The whole <c>odds</c> row of the segment the pool is at: every gate the version offers there, by the cell the client reads it out
    /// of (<see cref="NumberGameBetTypes.OddsKey"/>), so all seventy-five singles share <c>single_default</c>.
    /// 🔴 Next High and Next Low go in together or not at all: the client only draws the pair when both are above zero (TNU:397), so when
    /// one of them can no longer be won — the ball before was the largest or the smallest still in the pool — both come back 0.
    /// </summary>
    public static IReadOnlyDictionary<string, int> Row(NumberGamePool pool)
    {
        ArgumentNullException.ThrowIfNull(pool);
        if (!pool.HasSegment)
        {
            throw new InvalidOperationException("A round that has drawn every ball takes no more bets.");
        }

        var variant = pool.Board.Variant;
        var segment = pool.Segment;
        var row = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var bet in pool.Board.Gates())
        {
            if (!NumberGameBetTypes.OfferedAt(variant, segment, bet))
            {
                continue;
            }

            var key = NumberGameBetTypes.OddsKey(bet);
            var rate = RateHundredths(pool, bet);
            // All seventy-five singles share one cell, and every single still in the pool has the same chance; one already drawn has none,
            // so the cell carries the rate of a single that is still in.
            row[key] = key == NumberGameBetTypes.SingleOddsKey ? Math.Max(row.GetValueOrDefault(key), rate) : rate;
        }

        HideHalfOfNextHighLow(row);
        return row;
    }

    /// <summary>The two Next cells go out together or not at all; only Next High / Low can ever have one of them unwinnable.</summary>
    private static void HideHalfOfNextHighLow(Dictionary<string, int> row)
    {
        var high = NumberGameBetTypes.WireName(new NumberGameBet(NumberGameBetKind.NextHigh));
        var low = NumberGameBetTypes.WireName(new NumberGameBet(NumberGameBetKind.NextLow));
        if (row.TryGetValue(high, out var highRate) && row.TryGetValue(low, out var lowRate) && (highRate == 0 || lowRate == 0))
        {
            row[high] = 0;
            row[low] = 0;
        }
    }
}
