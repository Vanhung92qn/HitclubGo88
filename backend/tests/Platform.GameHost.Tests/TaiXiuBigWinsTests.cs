using System.Text.Encodings.Web;
using System.Text.Json;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.GameHost.Games.TaiXiu.Md5;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Phiếu A F4: who the lobby's ticker names of a settled round, and its frame (<see cref="TaiXiuBigWins"/>,
/// docs/cong/go88/HOP-DONG-TAI-XIU.md §3.10) — pure.
/// </summary>
public sealed class TaiXiuBigWinsTests
{
    private static readonly JsonSerializerOptions Unescaped = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Fact]
    public void The_threshold_is_met_or_the_name_is_not_told()
    {
        var told = TaiXiuBigWins.Pick(
        [
            new("under00001", TaiXiuBigWins.Threshold - 1),
            new("exactly001", TaiXiuBigWins.Threshold),
            new("lost000001", -90_000_000),
            new("nothing001", 0),
        ]);

        Assert.Equal(["exactly001"], told.Select(winner => winner.DisplayName));
    }

    [Fact]
    public void The_five_biggest_are_told_biggest_first_and_equal_nets_by_name()
    {
        var told = TaiXiuBigWins.Pick(
        [
            new("sixth00001", 6_000_000),
            new("first00001", 50_000_000),
            new("tied000002", 7_000_000),
            new("tied000001", 7_000_000),
            new("fifth00001", 6_500_000),
            new("second0001", 20_000_000),
        ]);

        Assert.Equal(TaiXiuBigWins.MostNames, told.Count);
        Assert.Equal(["first00001", "second0001", "tied000001", "tied000002", "fifth00001"], told.Select(winner => winner.DisplayName));
    }

    [Theory]
    [InlineData("odd<name01")]
    [InlineData("odd}name02")]
    [InlineData("odd>name03")]
    [InlineData("<color=#fff>x</color>")]
    [InlineData("tab\tname")]
    [InlineData("line\nname")]
    [InlineData("percent%c")]
    [InlineData("under_score")]
    [InlineData("")]
    [InlineData("   ")]
    public void A_name_that_is_not_letters_digits_and_spaces_is_left_out_whatever_it_won(string name)
    {
        Assert.False(TaiXiuBigWins.IsPlainName(name));
        var told = TaiXiuBigWins.Pick([new(name, 90_000_000), new("plain00001", TaiXiuBigWins.Threshold)]);
        Assert.Equal(["plain00001"], told.Select(winner => winner.DisplayName));
    }

    [Theory]
    [InlineData("45huong")]
    [InlineData("Trần Văn An")]
    [InlineData("ĐẶNG 99")]
    public void A_name_of_letters_digits_and_spaces_is_told(string name) => Assert.True(TaiXiuBigWins.IsPlainName(name));

    [Theory]
    [InlineData(0, "0")]
    [InlineData(999, "999")]
    [InlineData(1_000, "1.000")]
    [InlineData(5_880_000, "5.880.000")]
    [InlineData(29_595_000, "29.595.000")]
    [InlineData(9_007_199_254_740_991, "9.007.199.254.740.991")]
    public void An_amount_is_grouped_by_dots_as_the_client_writes_one(long coins, string written) => Assert.Equal(written, TaiXiuBigWins.Amount(coins));

    [Fact]
    public void One_frame_tells_every_name_its_line_each_name_then_its_amount()
    {
        var line = ((ITaiXiuWire)TaiXiuClassicSimmsJsonWire.Instance).BigWinLine!;

        Assert.Equal(
            """[5,{"cmd":10,"mgs":"Tài Xỉu %c thắng %y""" + "\\t" + """Tài Xỉu %c thắng %y","params":"""
                + """["bigwin0001","29.595.000","Trần Văn An","7.000.000"]}]""",
            TaiXiuBigWins.Frame(line, [new("bigwin0001", 29_595_000), new("Trần Văn An", 7_000_000)]).ToJsonString(Unescaped));
        Assert.Throws<ArgumentOutOfRangeException>(() => TaiXiuBigWins.Frame(line, []));
    }

    [Theory]
    [InlineData("Tài Xỉu %c thắng %y", false)]
    [InlineData("Tài Xỉu MD5 %c thắng %y", true)]
    public void The_line_has_one_place_for_the_name_and_one_for_the_amount_and_no_tab(string written, bool md5)
    {
        // BroadCast.onReceiveBroadCast (T602/BroadCast.ts:98-111) fills the FIRST %c left with an even param, the first %y left
        // with an odd one, and turns each tab into six spaces: a line with two of either, or a tab, would shift every name after it.
        // Each version its own words (the lead, 17/12): Tài Xỉu 100's and MD5's.
        var line = (md5 ? (ITaiXiuWire)TaiXiuMd5SimmsJsonWire.Instance : TaiXiuClassicSimmsJsonWire.Instance).BigWinLine!;

        Assert.Equal(written, line);

        Assert.Equal(1, Count(line, "%c"));
        Assert.Equal(1, Count(line, "%y"));
        Assert.DoesNotContain('\t', line);
        Assert.True(line.IndexOf("%c", StringComparison.Ordinal) < line.IndexOf("%y", StringComparison.Ordinal));
    }

    private static int Count(string text, string part) => text.Split(part).Length - 1;
}
