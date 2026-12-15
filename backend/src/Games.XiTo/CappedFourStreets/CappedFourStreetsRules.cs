namespace Games.XiTo.CappedFourStreets;

/// <summary>
/// Sunwin's Xì Tố (game 7): FOUR streets of betting, the first right after the cards chosen are turned, the ante its bet (X8);
/// a raise puts in 1 to 20 stakes above the call, or everything anybody could answer (X9: "Số tiền tố thêm giới hạn từ 1-20
/// lần tiền cược của bàn", docs/THIET-KE-XI-TO.md §3). Its rounds are frozen in a golden record (SunwinGoldenRoundsTests):
/// this version plays them byte for byte as before versions existed.
/// </summary>
public sealed class CappedFourStreetsRules : XiToRuleSet
{
    private CappedFourStreetsRules()
    {
    }

    public static CappedFourStreetsRules Rules { get; } = new();

    public override int FirstBettingStreet => 1;

    public override int? MostRaiseStakes => 20;
}
