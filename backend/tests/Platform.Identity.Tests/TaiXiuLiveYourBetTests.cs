using Games.TaiXiu;
using Platform.Api.Dialects.SimmsJson;

namespace Platform.Identity.Tests;

/// <summary>
/// Tài Xỉu Live's <c>game_your_bet</c> (docs/cong/go88/HOP-DONG-LIVE.md §5): the text its history cell shows word for word
/// (T101/LSCTXLiveItem.ts:15-20), in Xóc Đĩa Live's shape — what was staked, then a refund or the wait —, the dice and "Tài"/"Xỉu" of a
/// settled round the cell's own: one line then. Never a "#".
/// </summary>
public sealed class TaiXiuLiveYourBetTests
{
    private const short Tai = (short)Side.Tai;
    private const short Xiu = (short)Side.Xiu;

    [Fact]
    public void A_settled_round_is_its_side_and_stake_on_one_line()
    {
        Assert.Equal("Đặt Tài 10,000", SimmsJsonRest.TaiXiuLiveYourBet(Stakes((Tai, 10_000)), settled: true, voided: false));
        Assert.Equal("Đặt Xỉu 1,000", SimmsJsonRest.TaiXiuLiveYourBet(Stakes((Xiu, 1_000)), settled: true, voided: false));
    }

    [Fact]
    public void A_voided_round_says_its_refund_and_a_round_in_play_waits()
    {
        Assert.Equal("Đặt Xỉu 5,000\nVán huỷ - Hoàn trả 5,000", SimmsJsonRest.TaiXiuLiveYourBet(Stakes((Xiu, 5_000)), settled: false, voided: true));
        Assert.Equal("Đặt Tài 3,000\nChờ kết quả", SimmsJsonRest.TaiXiuLiveYourBet(Stakes((Tai, 3_000)), settled: false, voided: false));
        // A side held at 0 is no side of the row.
        Assert.Equal("Đặt Tài 2,000\nChờ kết quả", SimmsJsonRest.TaiXiuLiveYourBet(Stakes((Tai, 2_000), (Xiu, 0)), settled: false, voided: false));
    }

    [Fact]
    public void The_text_never_has_a_hash_and_a_row_without_a_stake_is_refused()
    {
        var huge = Stakes((Tai, 9_007_199_254_740_991));
        foreach (var text in new[]
        {
            SimmsJsonRest.TaiXiuLiveYourBet(huge, settled: true, voided: false),
            SimmsJsonRest.TaiXiuLiveYourBet(huge, settled: false, voided: true),
            SimmsJsonRest.TaiXiuLiveYourBet(huge, settled: false, voided: false),
        })
        {
            Assert.DoesNotContain('#', text);
            Assert.StartsWith("Đặt Tài 9,007,199,254,740,991", text, StringComparison.Ordinal);
        }

        Assert.Throws<ArgumentException>(() => SimmsJsonRest.TaiXiuLiveYourBet(Stakes((Tai, 0)), settled: true, voided: false));
    }

    private static Dictionary<short, long> Stakes(params (short Gate, long Amount)[] stakes) =>
        stakes.ToDictionary(stake => stake.Gate, stake => stake.Amount);
}
