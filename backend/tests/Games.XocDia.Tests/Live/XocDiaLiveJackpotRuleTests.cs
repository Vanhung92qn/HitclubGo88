using Games.XocDia.Live;

namespace Games.XocDia.Tests.Live;

/// <summary>
/// When the mini slot pops, and on which gate (docs/THIET-KE-XOC-DIA-LIVE.md §3). The oracle is the prefab and the rules image, not the code
/// under test: each bet button shows a die (prefab_xocdialive.prefab — chan_bet Ig_bet_chan 6, le_bet Ig_bet_le 1, 4_do Ig_bet_2 2,
/// 3_trang Ig_bet_3 3, 4_trang Ig_bet_4 4, 3_do Ig_bet_5 5), and "4 hột xúc xắc trùng nhau và trùng với điểm xúc xắc tượng trưng cho 6 cửa
/// cược thì hũ sẽ nổ" (tut_xd.png).
/// </summary>
public sealed class XocDiaLiveJackpotRuleTests
{
    /// <summary>The die face each button shows, by the button's wire name.</summary>
    private static readonly Dictionary<int, string> ButtonOfFace = new()
    {
        [1] = "ODD", [2] = "RED_X4", [3] = "WHITE_X3", [4] = "WHITE_X4", [5] = "RED_X3", [6] = "EVEN",
    };

    [Fact]
    public void Over_every_four_dice_the_slot_pops_exactly_when_all_four_faces_are_equal_on_that_faces_gate()
    {
        var seen = 0;
        var pops = 0;
        for (var a = 1; a <= 6; a++)
        {
            for (var b = 1; b <= 6; b++)
            {
                for (var c = 1; c <= 6; c++)
                {
                    for (var d = 1; d <= 6; d++)
                    {
                        var popped = XocDiaLiveJackpotRule.PoppedGate($"{a},{b},{c},{d}");
                        seen++;
                        if (a == b && b == c && c == d)
                        {
                            Assert.NotNull(popped);
                            Assert.Equal(ButtonOfFace[a], XocDiaLiveGates.WireName(popped.Value));
                            pops++;
                        }
                        else
                        {
                            Assert.Null(popped);
                        }
                    }
                }
            }
        }

        Assert.Equal(6 * 6 * 6 * 6, seen);
        Assert.Equal(6, pops);
    }

    [Theory]
    [InlineData("5,3,2,1")] // the upstream's own, captured (docs/HOP-DONG-XOC-DIA-LIVE.md §3.3)
    [InlineData("3,4,3,4")]
    [InlineData("4,2,4,1")]
    [InlineData("2,1,2,6")]
    public void The_captured_slots_pop_nothing(string jackpotRaw) => Assert.Null(XocDiaLiveJackpotRule.PoppedGate(jackpotRaw));

    [Theory]
    [InlineData("")]
    [InlineData("4")]
    [InlineData("4,4,4")]
    [InlineData("4,4,4,4,4")]
    [InlineData("4444")]
    [InlineData("4, 4,4,4")]
    [InlineData(" 4,4,4,4")]
    [InlineData("4,4,4,4 ")]
    [InlineData("4;4;4;4")]
    [InlineData("0,0,0,0")]
    [InlineData("7,7,7,7")]
    [InlineData(",,,,,,,")]
    [InlineData("44,4,4,")]
    [InlineData("４,４,４,４")]
    [InlineData(null)]
    public void A_slot_it_cannot_read_pops_nothing(string? jackpotRaw) => Assert.Null(XocDiaLiveJackpotRule.PoppedGate(jackpotRaw));

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public void A_face_off_the_die_is_a_fault(int face) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaLiveJackpotRule.GateOfFace(face));
}
