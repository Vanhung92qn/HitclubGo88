namespace Games.Lieng.OneBettingRound;

/// <summary>
/// Sunwin's Liêng (game 5): ONE betting round, raised again as often as the chips allow (L3, docs/THIET-KE-LIENG.md §3). Its
/// rounds are frozen in a golden record (SunwinGoldenRoundsTests): this version plays them byte for byte as before
/// versions existed.
/// </summary>
public sealed class OneBettingRoundRules : LiengRuleSet
{
    private OneBettingRoundRules()
    {
    }

    public static OneBettingRoundRules Rules { get; } = new();

    public override int BettingRounds => 1;
}
