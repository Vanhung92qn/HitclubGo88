namespace Games.Lieng.ThreeBettingRounds;

/// <summary>
/// Hitclub's and Go88's Liêng (2005): THREE full betting rounds. The help image says "Có tối đa 3 vòng cược"; the owner read
/// it as three full rounds, every seat acting again in each, a table that only checks going through all three (A13,
/// 2026-12-13); what the image leaves unsaid — the round's end, who opens the next, the machine's move, the cards shown,
/// the event that tells a new round — the portal lead decided on 2026-12-15 (docs/cong/SO-LUAT-NHOM-A.md §14.5).
/// </summary>
public sealed class ThreeBettingRoundsRules : LiengRuleSet
{
    private ThreeBettingRoundsRules()
    {
    }

    public static ThreeBettingRoundsRules Rules { get; } = new();

    public override int BettingRounds => 3;
}
