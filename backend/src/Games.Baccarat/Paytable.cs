namespace Games.Baccarat;

/// <summary>
/// What a gate returns, in ten-thousandths of the stake (CLAUDE.md rule 8: a rate is a whole number of ten-thousandths).
/// "1 ăn N" here always means the TOTAL a winning stake comes back as, the stake included — whatever convention a version's
/// own rules image writes it in. 🔴 A version brings its own table (<see cref="BaccaratVariants.PaytableOf"/>): no client of
/// this family holds a rate, every one of them is told the rates in the frame's <c>gr</c>, so two versions of one game may
/// pay differently and do.
/// <list type="bullet">
/// <item>A tie gives the Player and Banker stakes back (<see cref="Unit"/>) in every version — both rules images say so
///   ("người chơi cược vào các tụ CON hay CÁI sẽ được hoàn trả lại tiền cược").</item>
/// <item>The Banker's commission is in its rate, never taken as a separate rake.</item>
/// </list>
/// </summary>
/// <param name="Player">What a winning Player stake comes back as, in ten-thousandths.</param>
/// <param name="Banker">What a winning Banker stake comes back as.</param>
/// <param name="Tie">What a winning Tie stake comes back as.</param>
/// <param name="Pair">What a winning pair stake comes back as — the same for both pair gates in every version measured.</param>
public sealed record Paytable(int Player, int Banker, int Tie, int Pair)
{
    /// <summary>The unit rates are counted in: 10,000 = the stake once.</summary>
    public const int Unit = 10_000;

    /// <summary>
    /// Baccarat Kim Tài, gid 420 (Sunwin's <c>cc30-bacc-kimtai-3971</c>): its client's rules table is blank and filled from
    /// the server's <c>gr</c> (DynamicPayout3971.ts:50-63), so these are the owner's (2026-10-28,
    /// docs/THIET-KE-BACCARAT.md §4.1, §10.Q1). Player 2 · Banker 1.95 (a 5 % commission on the Banker's win) · Tie 9 ·
    /// each pair 12. Exact odds, eight decks: every gate returns less than it takes (Player 98.76 %, Banker 98.94 %,
    /// Tie 85.64 %, pairs 89.64 %).
    /// </summary>
    public static Paytable KimTai { get; } = new(20_000, 19_500, 90_000, 120_000);

    /// <summary>
    /// Baccarat Classic (the Ktek bundle ktek_rng_3997), gid 2420: read off the bundle's own rules image
    /// (subgames/ktek_rng_3997/Sprites/Info_Baccarat.png, docs/cong/go88/HOP-DONG-BACCARAT-3997.md §5), which writes its
    /// rates as the NET odds — "Nhà Con (1 ăn 1), Nhà Cái (1 ăn 0.95) hoặc Hòa (1 ăn 9)… cược vào đôi (1 ăn 15)". Net is the
    /// only reading 0.95 has, and a net 0.95 is Kim Tài's total 1.95 exactly. As totals: Player 2 · Banker 1.95 · Tie 10 ·
    /// each pair 16.
    /// <para>
    /// 🔴 These rates only pay the house out of ONE deck, and that is why Classic deals one
    /// (<see cref="BaccaratVariants.DecksOf"/>, lead 2026-12-27): a pair is 5.88 % of coups out of one deck but 7.47 % out of
    /// eight, so a total of 16 returns 94.12 % at one deck and 119.52 % at eight — the house would lose both pair gates.
    /// Exact odds, one deck: Player 98.71 %, Banker 98.99 %, Tie 93.62 %, each pair 94.12 %; all four are pinned by
    /// OddsTests.Classic_returns_less_than_it_takes, and the 119.52 % by
    /// Classics_rates_lose_the_house_money_out_of_eight_decks. 🔴 Never change this record without recomputing the odds at
    /// this version's deck count: the two are one decision (docs/THIET-KE-BACCARAT.md §4.1).
    /// </para>
    /// </summary>
    public static Paytable Classic { get; } = new(20_000, 19_500, 100_000, 160_000);

    /// <summary>The largest return of any gate of this table: what a gate's ceiling is checked against.</summary>
    public int HighestReturn { get; } = Math.Max(Math.Max(Player, Banker), Math.Max(Tie, Pair));

    /// <summary>What a stake on <paramref name="gate"/> comes back as on a coup of <paramref name="outcome"/>; 0 when it loses.</summary>
    public int ReturnOf(Gate gate, OutcomeClass outcome) => gate switch
    {
        Gate.Player => outcome.Winner switch
        {
            Winner.Player => Player,
            Winner.Tie => Unit,
            _ => 0,
        },
        Gate.Banker => outcome.Winner switch
        {
            Winner.Banker => Banker,
            Winner.Tie => Unit,
            _ => 0,
        },
        Gate.Tie => outcome.Winner == Winner.Tie ? Tie : 0,
        Gate.PlayerPair => outcome.PlayerPair ? Pair : 0,
        Gate.BankerPair => outcome.BankerPair ? Pair : 0,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate."),
    };

    /// <summary>The rate the client lists for <paramref name="gate"/> (its "1 ăn N"): what a WIN returns.</summary>
    public int ListedReturn(Gate gate) => gate switch
    {
        Gate.Player => Player,
        Gate.Banker => Banker,
        Gate.Tie => Tie,
        Gate.PlayerPair or Gate.BankerPair => Pair,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate."),
    };
}
