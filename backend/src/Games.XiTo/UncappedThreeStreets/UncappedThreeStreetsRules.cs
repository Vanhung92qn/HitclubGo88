namespace Games.XiTo.UncappedThreeStreets;

/// <summary>
/// Hitclub's and Go88's Xì Tố (2007): THREE streets of betting, from the third card on, and NO cap on a raise but what anybody
/// could answer. The help image says each seat turns up one of its two cards, then "dùng cọc bài còn lại chia cho mỗi người
/// 1 lá (lá bài này sẽ lật công khai). Người chơi có thể bắt đầu tố", and gives no cap; the owner read both so (A14,
/// 2026-12-13). The cards chosen are turned and the third card dealt in the same step, the ante going into the pots; what
/// the image leaves unsaid — the deck of 32, the rake, the clocks, the machine's moves — is Sunwin's, decided by the portal
/// lead on 2026-12-14 (docs/cong/SO-LUAT-NHOM-A.md §16).
/// </summary>
public sealed class UncappedThreeStreetsRules : XiToRuleSet
{
    private UncappedThreeStreetsRules()
    {
    }

    public static UncappedThreeStreetsRules Rules { get; } = new();

    public override int FirstBettingStreet => 2;

    public override int? MostRaiseStakes => null;
}
