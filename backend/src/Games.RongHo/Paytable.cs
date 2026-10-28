namespace Games.RongHo;

/// <summary>
/// What a gate returns, in times its stake, the stake included — the odds the client's rules image prints
/// (rongho/sprites/BigImages/Ig_hd.png: Rồng 1:2, Hổ 1:2, Hòa 1:10 "hoàn tiền cửa khác thì hoà", the four colour gates
/// 1:4; "1:N" is N times back, the stake included, as in Xóc Đĩa). On a tie every gate but the tie gate gets its stake
/// back (1×). The owner chose these on 2026-10-28 (docs/THIET-KE-RONG-HO.md §12 Q1).
/// <para>
/// No rake: the house's share of a round is <c>Σ stake − Σ returned</c> (CLAUDE.md rule 8). With 8 decks reshuffled each
/// round (<see cref="Shoe"/>) the Dragon, Tiger and colour gates return exactly 100% and the tie gate 62/83 ≈ 74.70%:
/// the house edge is all in the tie gate (§3.3). This is the one place the odds live.
/// </para>
/// </summary>
public static class Paytable
{
    /// <summary>The most a bet can get back per coin: the tie gate on a tie.</summary>
    public const int HighestReturn = 10;

    /// <summary>How many times its stake a bet on <paramref name="gate"/> gets back on <paramref name="coup"/>; 0 when it loses.</summary>
    public static int ReturnMultiple(Gate gate, Coup coup)
    {
        var kind = coup.Kind;
        if (kind == CoupKind.Tie)
        {
            return gate == Gate.Tie ? HighestReturn : 1;
        }

        return gate switch
        {
            Gate.Dragon => kind is CoupKind.DragonBlack or CoupKind.DragonRed ? 2 : 0,
            Gate.Tiger => kind is CoupKind.TigerBlack or CoupKind.TigerRed ? 2 : 0,
            Gate.DragonBlack => kind == CoupKind.DragonBlack ? 4 : 0,
            Gate.DragonRed => kind == CoupKind.DragonRed ? 4 : 0,
            Gate.TigerBlack => kind == CoupKind.TigerBlack ? 4 : 0,
            Gate.TigerRed => kind == CoupKind.TigerRed ? 4 : 0,
            Gate.Tie => 0,
            _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate id is 1 to 7."),
        };
    }
}
