namespace Games.Keno.TwentyOfEighty;

/// <summary>
/// What a winning bet of Keno 2415 comes back as, in hundredths of its stake, the stake included: 192 is "1.92", what the client prints and
/// sends back as <c>rate</c> (docs/cong/go88/HOP-DONG-KENO.md §1, §4.3). The table the owner approved (A22, 2026-12-14;
/// docs/cong/SO-LUAT-NHOM-A.md §25): about 96 % back on every gate. Data, never computed.
/// </summary>
public static class TwentyOfEightyPaytable
{
    public static int RateHundredths(TwentyOfEightyBetType type) => type switch
    {
        TwentyOfEightyBetType.Big or TwentyOfEightyBetType.Small or TwentyOfEightyBetType.Odd or TwentyOfEightyBetType.Even => 192,
        TwentyOfEightyBetType.BigOdd or TwentyOfEightyBetType.SmallOdd => 384,
        TwentyOfEightyBetType.BigEven => 387,
        TwentyOfEightyBetType.SmallEven => 380,
        TwentyOfEightyBetType.Dragon or TwentyOfEightyBetType.Tiger => 213,
        TwentyOfEightyBetType.DragonTigerTie => 960,
        TwentyOfEightyBetType.Up or TwentyOfEightyBetType.Down => 241,
        TwentyOfEightyBetType.UpDownTie => 472,
        TwentyOfEightyBetType.Gold => 936,
        TwentyOfEightyBetType.Wood => 476,
        TwentyOfEightyBetType.Water => 247,
        TwentyOfEightyBetType.Fire => 472,
        TwentyOfEightyBetType.Earth => 918,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Not a gate of Keno 2415."),
    };
}

/// <summary>One bet as the settlement reads it: its player, gate, stake in coins and the rate it was taken at (hundredths).</summary>
public readonly record struct TwentyOfEightyPlacedBet(long PlayerId, TwentyOfEightyBetType Type, long Amount, int RateHundredths);

/// <summary>A round settled: what each player gets back, and the totals (coins).</summary>
public sealed record TwentyOfEightySettlement(IReadOnlyDictionary<long, long> ReturnedByPlayer, long Staked, long Paid)
{
    /// <summary>What the house keeps (negative when it pays out more than it took).</summary>
    public long HouseNet => Staked - Paid;
}

/// <summary>
/// Keno 2415's money rules. The client bets in K — thousands of coins — a whole number of them from <see cref="LeastStakeUnits"/> to
/// <see cref="MostStakeUnits"/> per bet (T126/PopupDanhKeno.ts:41-43, 288); the server keeps coins. A winning bet returns its stake times the
/// rate it was taken at, the stake included; a stake is a whole number of K and a rate has two decimals, so every return is a whole number
/// of coins and nothing is rounded. Pure.
/// </summary>
public static class TwentyOfEightyRules
{
    /// <summary>The coins in one K, the unit the client counts every amount in.</summary>
    public const long CoinsPerUnit = 1_000;

    /// <summary>The least bet, in K (PDK:41 <c>tienMin</c>).</summary>
    public const long LeastStakeUnits = 1;

    /// <summary>The most one bet takes, in K (PDK:43 <c>tienMax</c>).</summary>
    public const long MostStakeUnits = 50_000;

    public static bool IsStakeUnits(long units) => units is >= LeastStakeUnits and <= MostStakeUnits;

    /// <summary>A stake of whole K, in coins.</summary>
    public static long CoinsOf(long units)
    {
        if (!IsStakeUnits(units))
        {
            throw new ArgumentOutOfRangeException(nameof(units), units, $"A bet is {LeastStakeUnits} to {MostStakeUnits} K.");
        }

        return units * CoinsPerUnit;
    }

    /// <summary>What <paramref name="bet"/> comes back as on <paramref name="outcome"/>: its stake × its rate, or nothing.</summary>
    public static long ReturnOf(TwentyOfEightyPlacedBet bet, TwentyOfEightyOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        CheckBet(bet);
        return outcome.Wins(bet.Type) ? checked(bet.Amount * bet.RateHundredths) / 100 : 0;
    }

    /// <summary>The round's settlement on <paramref name="draw"/>: each player's return, the stakes and the payout.</summary>
    public static TwentyOfEightySettlement Settle(TwentyOfEightyDraw draw, IReadOnlyList<TwentyOfEightyPlacedBet> bets)
    {
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentNullException.ThrowIfNull(bets);
        var outcome = TwentyOfEightyOutcome.Of(draw);
        var returned = new Dictionary<long, long>();
        long staked = 0;
        long paid = 0;
        foreach (var bet in bets)
        {
            var back = ReturnOf(bet, outcome);
            staked = checked(staked + bet.Amount);
            paid = checked(paid + back);
            returned[bet.PlayerId] = checked(returned.GetValueOrDefault(bet.PlayerId) + back);
        }

        return new TwentyOfEightySettlement(returned, staked, paid);
    }

    /// <summary>A bet the rules can settle: a stake of whole K in range and a rate of whole hundredths above 1 (the database holds the same).</summary>
    private static void CheckBet(TwentyOfEightyPlacedBet bet)
    {
        if (bet.Amount % CoinsPerUnit != 0 || !IsStakeUnits(bet.Amount / CoinsPerUnit))
        {
            throw new ArgumentOutOfRangeException(nameof(bet), bet.Amount, "A bet's stake is a whole number of K in range.");
        }

        if (bet.RateHundredths <= 100)
        {
            throw new ArgumentOutOfRangeException(nameof(bet), bet.RateHundredths, "A bet's rate returns more than its stake.");
        }
    }
}

/// <summary>
/// The admin's "auto thua" for Keno 2415, a game banked by the house (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2; docs/TINH-NANG-CHO-PHEP.md):
/// eighty balls give C(80, 20) ≈ 3.5·10^18 draws, so the lever draws <see cref="Candidates"/> of them as any draw is drawn and lays the one
/// the house keeps most on, scored by the rules themselves (as Keno 415's and Lô Đề's levers). Pure: the draws come from the source handed in.
/// </summary>
public static class TwentyOfEightyAutoLose
{
    /// <summary>How many draws the lever weighs.</summary>
    public const int Candidates = 2_000;

    /// <summary>
    /// Whether this round is forced to lose, given the standing percentage and a uniform roll in [0, 100): percent ≤ 0 never strikes (off),
    /// ≥ 100 always; otherwise when roll &lt; percent. The caller draws the roll from a cryptographic source (CLAUDE.md rule 15).
    /// </summary>
    public static bool Strikes(int percent, int roll) => percent > 0 && (percent >= 100 || roll < percent);

    /// <summary>Of <paramref name="candidates"/> fair draws from <paramref name="random"/>, the first with the most house net on the round's bets.</summary>
    public static TwentyOfEightyDraw Worst(IReadOnlyList<TwentyOfEightyPlacedBet> bets, int candidates, ITwentyOfEightyRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(random);
        ArgumentOutOfRangeException.ThrowIfLessThan(candidates, 1);
        TwentyOfEightyDraw? worst = null;
        var most = long.MinValue;
        for (var i = 0; i < candidates; i++)
        {
            var draw = TwentyOfEightyDraw.Random(random);
            var net = TwentyOfEightyRules.Settle(draw, bets).HouseNet;
            if (net > most)
            {
                worst = draw;
                most = net;
            }
        }

        return worst!;
    }
}
