using Games.XocDia.C5;

namespace Games.XocDia.C5Live;

/// <summary>
/// The rules of Xóc Đĩa Techplay (gid 321, the C5 table 77786; docs/THIET-KE-XOC-DIA-C5.md §3): what a winning gate returns, the stake
/// included, as the page's bet table shows it — the <c>rate</c> labels of scenes/C5XocDiaLiveScene.scene (…/TableBet/top/Even|Odd/rate
/// "1:1.96", …/top/2_Red/rate "1:2.55", …/bottom/1_Red|3_Red/rate "1:3.7", …/bottom/0_Red|4_Red/rate "1:14.5"), read as N times the stake
/// (the owner's XC1 of 2026-11-17; the upstream's own 118 frame pays 3_red so on table 329). Its Dealer's "super win" multipliers are not
/// paid (XC2 = A). The rest is the page's, shared with 329 (<see cref="XocDiaC5Rules"/>).
/// </summary>
public sealed class XocDiaC5LiveRules : XocDiaC5Rules
{
    /// <summary>The client's gid of Xóc Đĩa Techplay (r007/C5XDLConfig.ts:42).</summary>
    public const short Id = 321;

    /// <summary>Chẵn, Lẻ: 1:1.96.</summary>
    public const int EvenOddReturnBp = 19_600;

    /// <summary>Sấp Đôi (two red, two white): 1:2.55.</summary>
    public const int DoublePairReturnBp = 25_500;

    /// <summary>3 Đỏ, 3 Trắng: 1:3.7.</summary>
    public const int ThreeOneReturnBp = 37_000;

    /// <summary>4 Đỏ, 4 Trắng: 1:14.5.</summary>
    public const int FourReturnBp = 145_000;

    public override short GameId => Id;

    protected override int WinningReturnBp(Gate gate) => gate switch
    {
        Gate.Even or Gate.Odd => EvenOddReturnBp,
        Gate.DoublePair => DoublePairReturnBp,
        Gate.ThreeRed or Gate.ThreeWhite => ThreeOneReturnBp,
        Gate.FourRed or Gate.FourWhite => FourReturnBp,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Xóc Đĩa."),
    };
}
