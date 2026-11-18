namespace Games.Roulette.Live;

/// <summary>
/// What a bet of Roulette C5 returns, in stakes, the stake included — the page's own table (its rules image sprites/BigAtlas/Tut.png, "CÁC
/// LOẠI ĐẶT CƯỢC VÀ TRẢ THƯỞNG"; docs/HOP-DONG-ROULETTE-C5.md §5): "1:N" is N stakes back, the stake among them (an even-money bet is 1:2).
/// Every group but the straight bet returns what the family's European table returns (<see cref="Paytable.ReturnMultiple"/>: split 18,
/// street and trio 12, corner 9, six line 6, column and dozen 3, the even bets 2); a straight bet returns 30, or the round's multiplier
/// when its number is a lucky one ("Cược đơn 1:30 – 1000"; the owner's RL1 = B, RL1b: X200 returns 200 stakes). Zero loses every outside
/// bet: none of them holds it. Pure.
/// </summary>
public static class RouletteLivePaytable
{
    /// <summary>A straight bet on a number that is not lucky.</summary>
    public const int StraightMultiple = 30;

    /// <summary>What a bet on <paramref name="gate"/> returns under <paramref name="result"/>, in stakes: 0 when it loses.</summary>
    public static int ReturnMultiple(GateInfo gate, RouletteLiveResult result)
    {
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(result);
        if (!gate.Numbers.Contains(result.Number))
        {
            return 0;
        }

        return gate.Group == GateGroup.Straight
            ? result.HitMultiplier ?? StraightMultiple
            : Paytable.ReturnMultiple(gate.Group);
    }
}
