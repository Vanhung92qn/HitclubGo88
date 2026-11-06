namespace Games.CoUp;

/// <summary>
/// The time rules of a table (the rules images HD2, LC3): each player has a bank for the whole round; a move may take up to the turn
/// limit at normal speed, after which the bank runs <see cref="SpeedRate"/> times faster (×2 at a 5-minute table, ×3 at a 10-minute one).
/// </summary>
public readonly record struct ClockRules(long BankMs, long TurnMs, int SpeedRate)
{
    public static ClockRules FiveMinutes { get; } = new(300_000, 30_000, 2);

    public static ClockRules TenMinutes { get; } = new(600_000, 60_000, 3);

    /// <summary>The rules of a table by its minutes (5 or 10 — the only two kinds of table).</summary>
    public static ClockRules ForMinutes(int minutes) => minutes switch
    {
        5 => FiveMinutes,
        10 => TenMinutes,
        _ => throw new ArgumentOutOfRangeException(nameof(minutes), minutes, "A Cờ Úp table is 5 or 10 minutes."),
    };
}

/// <summary>The chess clock, pure: every time is a number of milliseconds measured by the caller (the database's clock).</summary>
public static class CoUpClock
{
    /// <summary>How much of the bank a turn that lasted <paramref name="elapsedMs"/> spends.</summary>
    public static long Spent(long elapsedMs, ClockRules rules)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(elapsedMs);
        return elapsedMs <= rules.TurnMs ? elapsedMs : checked(rules.TurnMs + ((elapsedMs - rules.TurnMs) * rules.SpeedRate));
    }

    /// <summary>
    /// How long after its start a turn may last before a bank of <paramref name="bankMs"/> runs out — the moment the player loses on
    /// time. Rounded up, so that at that moment the bank is spent and not a millisecond before.
    /// </summary>
    public static long Allowance(long bankMs, ClockRules rules)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bankMs);
        return bankMs <= rules.TurnMs ? bankMs : rules.TurnMs + ((bankMs - rules.TurnMs + rules.SpeedRate - 1) / rules.SpeedRate);
    }

    /// <summary>The bank left after a turn of <paramref name="elapsedMs"/> (never below zero).</summary>
    public static long BankAfter(long bankMs, long elapsedMs, ClockRules rules) => Math.Max(0, bankMs - Spent(elapsedMs, rules));

    /// <summary>Whether a turn that has lasted <paramref name="elapsedMs"/> has used up a bank of <paramref name="bankMs"/>.</summary>
    public static bool IsOut(long bankMs, long elapsedMs, ClockRules rules) => elapsedMs >= Allowance(bankMs, rules);
}
