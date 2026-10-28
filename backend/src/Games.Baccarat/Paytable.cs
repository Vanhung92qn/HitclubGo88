namespace Games.Baccarat;

/// <summary>
/// What a gate returns, in ten-thousandths of the stake (CLAUDE.md rule 8: a rate is a whole number of ten-thousandths). The
/// client holds no rate for this variant — its rules table is blank and filled from the server's <c>gr</c>
/// (DynamicPayout3971.ts:50-63) — so these are the owner's (2026-10-28, docs/THIET-KE-BACCARAT.md §4.1, §10.Q1), written as
/// the client prints them, "1 ăn N": a winning stake comes back N times, the stake included.
/// <list type="bullet">
/// <item>Player 2 · Banker 1.95 (a 5 % commission on the Banker's win) · Tie 9 · each pair 12.</item>
/// <item>A tie gives the Player and Banker stakes back (1) — the rules image: "người chơi cược vào các tụ CON hay CÁI sẽ được
///   hoàn trả lại tiền cược".</item>
/// </list>
/// Exact odds, eight decks: every gate returns less than it takes (Player 98.76 %, Banker 98.94 %, Tie 85.64 %, pairs 89.64 %).
/// </summary>
public static class Paytable
{
    /// <summary>The unit rates are counted in: 10,000 = the stake once.</summary>
    public const int Unit = 10_000;

    /// <summary>The largest return of any gate: a pair, 12 times.</summary>
    public const int HighestReturn = 120_000;

    /// <summary>What a stake on <paramref name="gate"/> comes back as on a coup of <paramref name="outcome"/>; 0 when it loses.</summary>
    public static int ReturnOf(Gate gate, OutcomeClass outcome) => gate switch
    {
        Gate.Player => outcome.Winner switch
        {
            Winner.Player => 20_000,
            Winner.Tie => Unit,
            _ => 0,
        },
        Gate.Banker => outcome.Winner switch
        {
            Winner.Banker => 19_500,
            Winner.Tie => Unit,
            _ => 0,
        },
        Gate.Tie => outcome.Winner == Winner.Tie ? 90_000 : 0,
        Gate.PlayerPair => outcome.PlayerPair ? HighestReturn : 0,
        Gate.BankerPair => outcome.BankerPair ? HighestReturn : 0,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate."),
    };

    /// <summary>The rate the client lists for <paramref name="gate"/> (its "1 ăn N"): what a WIN returns.</summary>
    public static int ListedReturn(Gate gate) => gate switch
    {
        Gate.Player => 20_000,
        Gate.Banker => 19_500,
        Gate.Tie => 90_000,
        Gate.PlayerPair or Gate.BankerPair => HighestReturn,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate."),
    };
}
