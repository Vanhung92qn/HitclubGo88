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

    /// <summary>
    /// The core's question (ILiveJackpotRules): on every result and every spin, ONE gate of the rules' own gates when four faces are equal AND the
    /// gate the button of that face shows wins the round — none otherwise. The oracle for "wins" is the family's condition, counted by hand: reds
    /// even ⇒ Chẵn, odd ⇒ Lẻ, 4 ⇒ 4 Đỏ, 0 ⇒ 4 Trắng, 3 ⇒ 3 Đỏ, 1 ⇒ 3 Trắng.
    /// </summary>
    [Fact]
    public void The_core_is_told_one_gate_of_ours_exactly_when_the_slot_pops_on_a_gate_that_wins()
    {
        var winsOn = new Dictionary<string, string[]>
        {
            ["0"] = ["EVEN", "WHITE_X4"], ["1"] = ["ODD", "WHITE_X3"], ["2"] = ["EVEN"], ["3"] = ["ODD", "RED_X3"], ["4"] = ["EVEN", "RED_X4"],
        };
        var pops = 0;
        var rules = new XocDiaLiveRules();
        var asked = 0;
        foreach (var result in new[] { "0", "1", "2", "3", "4" })
        {
            for (var spin = 0; spin < 6 * 6 * 6 * 6; spin++)
            {
                int[] faces = [(spin / 216) + 1, (spin / 36 % 6) + 1, (spin / 6 % 6) + 1, (spin % 6) + 1];
                var gates = rules.PoppedGates(result, string.Join(',', faces));
                asked++;
                Assert.NotNull(gates);
                if (faces.All(face => face == faces[0]) && winsOn[result].Contains(ButtonOfFace[faces[0]]))
                {
                    var gate = Assert.Single(gates);
                    Assert.Contains(gate, rules.Gates);
                    Assert.Equal(ButtonOfFace[faces[0]], XocDiaLiveGates.WireName((XocDiaLiveGate)gate));
                    pops++;
                }
                else
                {
                    Assert.Empty(gates);
                }
            }
        }

        Assert.Equal(5 * 6 * 6 * 6 * 6, asked);
        Assert.Equal(9, pops); // each result's winning gates whose face the slot can show four times: 2 + 2 + 1 + 2 + 2
    }

    /// <summary>Sunwin's own rounds on prod (2026-11-13), as the feed recorded them: is_jackpot false and true.</summary>
    [Theory]
    [InlineData("3", "3,3,3,3", null)]      // round 2586621: four 3s name 3 Trắng; three red faces — 3 Trắng lost — no pop
    [InlineData("1", "1,1,1,1", "ODD")]     // round 2586636: four 1s name Lẻ; one red face — Lẻ won — popped, the jackpot back to its seed
    [InlineData("3", "6,6,6,6", null)]      // round 2587020: four 6s name Chẵn; three red faces — Chẵn lost — no pop
    public void Sunwins_own_rounds_pop_as_sunwin_said(string resultRaw, string jackpotRaw, string? popped)
    {
        var gates = new XocDiaLiveRules().PoppedGates(resultRaw, jackpotRaw);
        Assert.NotNull(gates);
        Assert.Equal(popped is null ? [] : [popped], gates.Select(gate => XocDiaLiveGates.WireName((XocDiaLiveGate)gate)));
    }

    [Theory]
    [InlineData("4", "")]
    [InlineData("4", "4,4,4")]
    [InlineData("4", "4,4,4,4 ")]
    [InlineData("4", "7,7,7,7")]
    [InlineData("4", "0,1,2,3")]
    [InlineData("4", "5;3;2;1")]
    [InlineData("5", "4,4,4,4")]
    [InlineData("", "4,4,4,4")]
    [InlineData("44", "4,4,4,4")]
    [InlineData("-1", "1,1,1,1")]
    public void The_core_is_told_nothing_on_a_string_that_is_not_the_games(string resultRaw, string jackpotRaw) =>
        Assert.Null(new XocDiaLiveRules().PoppedGates(resultRaw, jackpotRaw));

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
