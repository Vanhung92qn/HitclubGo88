namespace Games.Xeng;

/// <summary>
/// What a lit cell or a score pays, as the client's rules pages print it (help_info_Xeng_1.png, help_info_Xeng_2.png;
/// docs/HOP-DONG-XENG.md §9). "1 ăn N" is a RETURN of N times the stake, the stake included — the JACKPOT example on the second
/// page adds 200K × 10 + 100K × 10 + 100K × 2 = 3.2M. Every multiple is a whole number: nothing to round (CLAUDE.md rule 8).
/// </summary>
public static class Paytable
{
    /// <summary>A Tai or Xiu bet whose side the score is on returns 2× its stake.</summary>
    public const int SideReturn = 2;

    /// <summary>The JACKPOT cell returns 10× the stake of EVERY gate bet on, on top of Tai/Xiu by the score.</summary>
    public const int JackpotReturn = 10;

    /// <summary>The highest number a Tai/Xiu score takes; the client draws 1..13 too (<c>RANDOM_SCORE_RANGE</c>).</summary>
    public const int HighestScore = 13;

    /// <summary>What one lit cell of <paramref name="kind"/> returns on its gate's stake; 0 for JACKPOT and LUCKY.</summary>
    public static int ReturnOf(SymbolKind kind) => kind switch
    {
        SymbolKind.Star => 5,
        SymbolKind.Apple => 10,
        SymbolKind.Mango => 15,
        SymbolKind.Watermelon => 20,
        SymbolKind.Orange => 20,
        SymbolKind.Bell => 30,
        SymbolKind.TripleSeven => 40,
        SymbolKind.MangoX3 or SymbolKind.WatermelonX3 or SymbolKind.AppleX3 or SymbolKind.OrangeX3 or SymbolKind.BellX3
            or SymbolKind.StarX3 or SymbolKind.TripleSevenX3 => 3,
        SymbolKind.BarX25 => 25,
        SymbolKind.BarX50 => 50,
        SymbolKind.BarX100 => 100,
        SymbolKind.Jackpot or SymbolKind.Lucky => 0,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a symbol of the ring."),
    };

    /// <summary>The side of a score of 1..13.</summary>
    public static ScoreSide SideOf(int score) => score switch
    {
        >= 1 and <= 6 => ScoreSide.Small,
        7 => ScoreSide.Tie,
        >= 8 and <= HighestScore => ScoreSide.Big,
        _ => throw new ArgumentOutOfRangeException(nameof(score), score, "A score is 1 to 13."),
    };

    /// <summary>
    /// The multiple each gate's stake is returned by a round's result: the cells it lights (the stop, or LUCKY's picks) on their
    /// own gates, 10 on every gate when it stops on JACKPOT, and 2 on the side the score is on. 0: the gate lost.
    /// </summary>
    public static int ReturnOf(Gate gate, RoundResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var multiple = 0;
        foreach (var cell in result.LitCells)
        {
            var kind = Ring.KindAt(cell);
            if (Gates.Of(kind) == gate)
            {
                multiple += ReturnOf(kind);
            }
        }

        if (result.IsJackpot)
        {
            multiple += JackpotReturn;
        }

        if ((gate == Gate.Big && result.Side == ScoreSide.Big) || (gate == Gate.Small && result.Side == ScoreSide.Small))
        {
            multiple += SideReturn;
        }

        return multiple;
    }

    /// <summary>
    /// The most one stake on <paramref name="gate"/> can return in a round: LUCKY lighting its best pictures (each picture once),
    /// JACKPOT's 10, and for Tai and Xiu JACKPOT's 10 with their own 2. What bounds a gate's limit (<see cref="GateLimits"/>).
    /// </summary>
    public static int MostReturnOf(Gate gate)
    {
        if (gate is Gate.Big or Gate.Small)
        {
            return JackpotReturn + SideReturn;
        }

        var best = Ring.OrdinaryKinds.Where(kind => Gates.Of(kind) == gate).Select(ReturnOf)
            .OrderByDescending(multiple => multiple).Take(RoundResult.MostPicks).Sum();
        return Math.Max(best, JackpotReturn);
    }

    /// <summary>
    /// What each gate's box shows (<c>gr</c>, <c>"1:N"</c> becomes <c>"xN"</c>, Betitem3985.ts:106-108): its plain picture's
    /// return, BAR its highest, Tai and Xiu theirs — the same numbers the rules page prints.
    /// </summary>
    public static int BoxReturnOf(Gate gate) => gate switch
    {
        Gate.Big or Gate.Small => SideReturn,
        Gate.Mango => ReturnOf(SymbolKind.Mango),
        Gate.Watermelon => ReturnOf(SymbolKind.Watermelon),
        Gate.Apple => ReturnOf(SymbolKind.Apple),
        Gate.Orange => ReturnOf(SymbolKind.Orange),
        Gate.Bell => ReturnOf(SymbolKind.Bell),
        Gate.Bar => ReturnOf(SymbolKind.BarX100),
        Gate.Star => ReturnOf(SymbolKind.Star),
        Gate.TripleSeven => ReturnOf(SymbolKind.TripleSeven),
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate."),
    };
}
