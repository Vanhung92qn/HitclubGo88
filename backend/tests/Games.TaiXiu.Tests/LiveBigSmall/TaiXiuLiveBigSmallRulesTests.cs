using System.Globalization;
using Games.TaiXiu.LiveBigSmall;
using Platform.Core.Ledger;
using Platform.Core.Live;

namespace Games.TaiXiu.Tests.LiveBigSmall;

/// <summary>
/// Tài Xỉu Live gen B's rules (gid 2305; docs/cong/THIET-KE-LIVE-DOI-B.md §4 L2b) over every result and both gates. The oracle is the rules
/// image's text, not the code under test: assets/_atlas/TaiXiuLiveFaq.png (the same bytes in Hitclub and Go88) — "Tỷ lệ trả thưởng khi đặt
/// vào Tài, Xỉu là 1 ăn 1.97", "Tỷ lệ trả thưởng đã bao gồm tiền cược", "Tài: Tổng điểm 3 viên xúc xắc &gt;= 11", "Xỉu: … &lt;= 10", no word
/// of a triple and none of a rake.
/// </summary>
public sealed class TaiXiuLiveBigSmallRulesTests
{
    private const short Tai = 1;
    private const short Xiu = 2;

    private static readonly TaiXiuLiveBigSmallRules Rules = new();

    [Fact]
    public void Every_one_of_the_216_rolls_pays_its_total_side_1_97_the_stake_included_and_the_other_nothing()
    {
        var seen = 0;
        for (var a = 1; a <= 6; a++)
        {
            for (var b = 1; b <= 6; b++)
            {
                for (var c = 1; c <= 6; c++)
                {
                    var raw = string.Create(CultureInfo.InvariantCulture, $"{a}{b}{c}");
                    var returns = Rules.Returns(raw);

                    Assert.NotNull(returns);
                    Assert.Equal(2, returns.Count);
                    var tai = a + b + c >= 11;
                    Assert.Equal(tai ? 19_700 : 0, returns[Tai]);
                    Assert.Equal(tai ? 0 : 19_700, returns[Xiu]);
                    seen++;
                }
            }
        }

        Assert.Equal(216, seen);
    }

    [Theory]
    [InlineData("111", Xiu)]
    [InlineData("222", Xiu)]
    [InlineData("333", Xiu)]
    [InlineData("444", Tai)]
    [InlineData("555", Tai)]
    [InlineData("666", Tai)]
    public void A_triple_goes_by_its_total_as_the_image_has_no_exception(string raw, short winner)
    {
        var returns = Rules.Returns(raw)!;

        Assert.Equal(19_700, returns[winner]);
        Assert.Equal(0, returns[winner == Tai ? Xiu : Tai]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12")]
    [InlineData("1234")]
    [InlineData("016")]
    [InlineData("127")]
    [InlineData(" 12")]
    [InlineData("1,2,3")]
    [InlineData("１２３")]
    [InlineData("abc")]
    public void A_string_that_is_not_three_faces_is_no_result_and_is_never_guessed_at(string raw)
    {
        Assert.Null(Rules.Returns(raw));
        Assert.Null(TaiXiuLiveBigSmallRules.TryReadDice(raw));
        Assert.Equal(raw, Rules.ResultWords(raw));
    }

    [Fact]
    public void A_winning_1000_on_a_side_is_paid_1970_with_no_rake_by_the_live_settlement()
    {
        var settled = LiveSettlement.Settle(Rules, "456", [new LiveStake(1, Tai, 1_000), new LiveStake(2, Xiu, 3_000)]);

        Assert.NotNull(settled);
        Assert.Equal([new LivePlayerResult(1, 1_000, 1_970, 0), new LivePlayerResult(2, 3_000, 0, 0)], settled.Players);
        Assert.Equal((4_000L, 1_970L, 0L, 2_030L), (settled.TotalStake, settled.TotalReturned, settled.TotalRake, settled.HouseNet));
    }

    [Fact]
    public void The_version_is_2305_on_two_exclusive_gates_from_a_1000_chip_with_no_rake()
    {
        Assert.Equal(2305, Rules.GameId);
        Assert.Equal([Tai, Xiu], Rules.Gates);
        Assert.Equal([(short)Side.Tai, (short)Side.Xiu], Rules.Gates);
        var pair = Assert.Single(Rules.ExclusiveGates);
        Assert.Equal([Tai, Xiu], pair);
        Assert.Equal(0, Rules.RakeBp);
        Assert.Equal(new LiveStakeLimits(1_000, 1_000, 500_000_000_000_000, 500_000_000_000_000), Rules.Limits);
        Assert.True(Rules.Limits.AreSound);
    }

    [Fact]
    public void The_most_a_round_can_return_stays_within_the_JavaScript_safe_range()
    {
        var most = (Int128)Rules.Limits.MostPerRound * TaiXiuLiveBigSmallRules.WinReturnBp / LiveSettlement.BasisPoints;

        Assert.True(most <= MoneyLimits.MaxAbsoluteAmount);
        Assert.NotNull(LiveSettlement.Settle(Rules, "666", [new LiveStake(1, Tai, Rules.Limits.MostPerRound)]));
    }

    [Theory]
    [InlineData("345", "3-4-5(Tài)")]
    [InlineData("146", "1-4-6(Tài)")]
    [InlineData("136", "1-3-6(Xỉu)")]
    [InlineData("111", "1-1-1(Xỉu)")]
    public void A_result_reads_as_its_dice_and_its_side(string raw, string words) => Assert.Equal(words, Rules.ResultWords(raw));

    [Fact]
    public void The_gates_read_as_the_game_says_them()
    {
        Assert.Equal("Tài", Rules.GateWords(Tai));
        Assert.Equal("Xỉu", Rules.GateWords(Xiu));
        Assert.Equal("Cửa 3", Rules.GateWords(3));
    }
}
