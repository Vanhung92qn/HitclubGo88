namespace Games.Aviator;

/// <summary>
/// The multiplier against the time flown, in whole hundredths (1.05 is 105): the client's own curve
/// (AviatorHelper.ts:15-18, AviatorController.ts:106), which it draws by itself between frames, so the server must climb
/// with it. <c>Math.Exp</c> is used here and nowhere else: the table is built once, and from it on every rate is a whole
/// number — what a round and the ledger keep is never recomputed from a double.
/// </summary>
public static class RateCurve
{
    /// <summary>The rate at take-off: 1.00.</summary>
    public const int Least = 100;

    /// <summary>The cap, 100.00: the client shows no more (AviatorGamePlayPanel.ts:494-495), the rules' "tối đa x100".</summary>
    public const int Most = 10_000;

    /// <summary>The client's default GAME_SPEED, sent as <c>gsr</c> so the two can not differ.</summary>
    public const double Speed = 0.058;

    // Rate by millisecond flown, up to the first millisecond at the cap.
    private static readonly int[] Table = Build();

    /// <summary>The first millisecond of a flight at the cap: about 80 s.</summary>
    public static long FullFlightMs => Table.Length - 1;

    /// <summary>The rate after <paramref name="ms"/> milliseconds of flight: at least 1.00, at most the cap.</summary>
    public static int AtMs(long ms) => ms <= 0 ? Least : ms >= Table.Length ? Most : Table[ms];

    /// <summary>The first millisecond of a flight at which the rate has reached <paramref name="rate"/>.</summary>
    public static long MsOf(int rate)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rate, Least);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rate, Most);
        var (below, above) = (-1, Table.Length - 1);
        while (above - below > 1)
        {
            var middle = below + ((above - below) / 2);
            if (Table[middle] >= rate)
            {
                above = middle;
            }
            else
            {
                below = middle;
            }
        }

        return above;
    }

    private static int[] Build()
    {
        var rates = new List<int>(capacity: 81_000);
        for (var ms = 0; ; ms++)
        {
            var seconds = ms / 1000.0;
            var rate = (int)Math.Floor(100 * Math.Exp(Speed * (1 - (0.0001 * seconds)) * seconds));
            if (rate >= Most)
            {
                rates.Add(Most);
                return [.. rates];
            }

            rates.Add(rate);
        }
    }
}
