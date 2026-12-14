using Games.XocDia.LiveSevenGates;
using Platform.Api.Dialects.SimmsJson;

namespace Platform.Identity.Tests;

/// <summary>
/// Xóc Đĩa Live's <c>game_your_bet</c> (docs/cong/go88/HOP-DONG-LIVE.md §5): the text its history cell shows word for word, two lines —
/// what was staked, then the result, the refund or the wait — in the gates' words of the clients (T774/TableCellLSHXocDiaLive.ts:95-111),
/// never a "#" (the cell's detail button splits on it).
/// </summary>
public sealed class XocDiaLiveYourBetTests
{
    private const short Even = (short)XocDiaLiveSevenGate.Even;
    private const short Odd = (short)XocDiaLiveSevenGate.Odd;
    private const short FourRed = (short)XocDiaLiveSevenGate.FourRed;
    private const short ThreeRed = (short)XocDiaLiveSevenGate.ThreeRed;
    private const short DoublePair = (short)XocDiaLiveSevenGate.DoublePair;

    [Fact]
    public void One_gate_is_named_with_its_stake_and_the_result_with_its_parity()
    {
        Assert.Equal("Đặt Lẻ 10,000\nKết quả: 3 Đỏ - 1 Trắng (Lẻ)", SimmsJsonRest.XocDiaLiveYourBet(Stakes((Odd, 10_000)), "3", voided: false));
        Assert.Equal("Đặt 2 Đỏ - 2 Trắng 1,000\nKết quả: 4 Trắng (Chẵn)", SimmsJsonRest.XocDiaLiveYourBet(Stakes((DoublePair, 1_000)), "0", voided: false));
        Assert.Equal("Đặt 4 Đỏ 1,000\nKết quả: 4 Đỏ (Chẵn)", SimmsJsonRest.XocDiaLiveYourBet(Stakes((FourRed, 1_000)), "4", voided: false));
        Assert.Equal("Đặt Chẵn 1,000\nKết quả: 1 Đỏ - 3 Trắng (Lẻ)", SimmsJsonRest.XocDiaLiveYourBet(Stakes((Even, 1_000)), "1", voided: false));
    }

    [Fact]
    public void Two_gates_or_more_are_their_count_and_sum_on_one_line()
    {
        var seven = Stakes([.. XocDiaLiveSevenGatesRules.AllGates.Select(gate => ((short)gate, 10_000L))]);
        Assert.Equal("Đặt 7 cửa: 70,000\nKết quả: 2 Đỏ - 2 Trắng (Chẵn)", SimmsJsonRest.XocDiaLiveYourBet(seven, "2", voided: false));
        Assert.Equal("Đặt 2 cửa: 3,000\nKết quả: 3 Đỏ - 1 Trắng (Lẻ)", SimmsJsonRest.XocDiaLiveYourBet(Stakes((Even, 1_000), (ThreeRed, 2_000)), "3", voided: false));

        // A gate held at 0 is no gate of the row.
        Assert.Equal("Đặt Chẵn 1,000\nChờ kết quả", SimmsJsonRest.XocDiaLiveYourBet(Stakes((Even, 1_000), (Odd, 0)), null, voided: false));
    }

    [Fact]
    public void A_voided_round_says_its_refund_and_a_round_not_yet_settled_waits()
    {
        Assert.Equal(
            "Đặt 2 cửa: 3,000\nVán huỷ - Hoàn trả 3,000",
            SimmsJsonRest.XocDiaLiveYourBet(Stakes((Even, 1_000), (FourRed, 2_000)), "3", voided: true));
        Assert.Equal("Đặt 3 Đỏ - 1 Trắng 10,000\nChờ kết quả", SimmsJsonRest.XocDiaLiveYourBet(Stakes((ThreeRed, 10_000)), null, voided: false));
    }

    [Fact]
    public void The_text_is_always_two_lines_and_never_has_a_hash()
    {
        var huge = Stakes((DoublePair, 9_007_199_254_740_991));
        foreach (var text in new[]
        {
            SimmsJsonRest.XocDiaLiveYourBet(huge, "2", voided: false),
            SimmsJsonRest.XocDiaLiveYourBet(huge, null, voided: true),
            SimmsJsonRest.XocDiaLiveYourBet(Stakes((Odd, 1_000)), null, voided: false),
        })
        {
            Assert.Equal(2, text.Split('\n').Length);
            Assert.DoesNotContain('#', text);
        }

        Assert.Throws<ArgumentException>(() => SimmsJsonRest.XocDiaLiveYourBet(Stakes((Odd, 0)), "1", voided: false));
    }

    private static Dictionary<short, long> Stakes(params (short Gate, long Amount)[] stakes) =>
        stakes.ToDictionary(stake => stake.Gate, stake => stake.Amount);
}
