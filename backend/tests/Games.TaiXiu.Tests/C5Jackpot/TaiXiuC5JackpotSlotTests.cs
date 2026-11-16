using Games.TaiXiu.C5Jackpot;

namespace Games.TaiXiu.Tests.C5Jackpot;

/// <summary>
/// When Tài Xỉu Jackpot's jackpot pops (docs/THIET-KE-TAI-XIU-JACKPOT.md §3.3): every one of the 216 ordered rolls against every one of the 36
/// slot pairs, against the two cases of the page's rules image read here as a table; the upstream's own rounds of the 2026-11-16 capture; and
/// every slot string that is not one.
/// </summary>
public sealed class TaiXiuC5JackpotSlotTests
{
    private const short Tai = 1;
    private const short Xiu = 2;
    private const short Even = 3;
    private const short Odd = 4;

    /// <summary>The rules image (spr_introduce.png) as it is written: slot 1-1 + 1-1-1 ⇒ Xỉu + Lẻ; slot 6-6 + 6-6-6 ⇒ Tài + Chẵn.</summary>
    private static readonly Dictionary<int, short[]> RulesImage = new()
    {
        [1] = [Xiu, Odd],
        [6] = [Tai, Even],
    };

    public static TheoryData<string> NotASlot =>
    [
        "", "6", "66", "6,", ",6", "6,6,6", "6;6", "6 ,6", " 6,6", "6,6 ", "0,0", "7,7", "a,b", "６,６", "6.6", "[\"6\",\"6\"]", "6-6",
    ];

    /// <summary>
    /// The upstream's rounds of the capture (H:\game-live\capture\c5-327-77782-2026-11-16T1611.jsonl, the opening frame's 100-round history): every
    /// round whose slot showed a pair AND whose result's side is that pair's (1-1 with Xỉu, 6-6 with Tài), without the triple — 21 of 100 — and the
    /// two triples of another face under a pair. None popped: the last pop before them was round 553 278.
    /// </summary>
    public static TheoryData<long, string, string> CapturedNoPop => new()
    {
        { 553_707, "2,4,4", "1,1" }, { 553_703, "1,4,6", "6,6" }, { 553_700, "1,6,6", "6,6" }, { 553_698, "1,2,6", "1,1" },
        { 553_697, "1,3,5", "1,1" }, { 553_695, "1,2,6", "1,1" }, { 553_690, "1,2,4", "1,1" }, { 553_684, "4,6,6", "6,6" },
        { 553_683, "3,4,5", "6,6" }, { 553_675, "2,5,6", "6,6" }, { 553_671, "1,4,6", "6,6" }, { 553_667, "5,5,6", "6,6" },
        { 553_662, "1,1,4", "1,1" }, { 553_660, "1,1,6", "1,1" }, { 553_656, "2,2,5", "1,1" }, { 553_651, "2,3,4", "1,1" },
        { 553_649, "4,5,6", "6,6" }, { 553_643, "1,5,6", "6,6" }, { 553_631, "1,3,3", "1,1" }, { 553_629, "2,5,6", "6,6" },
        { 553_621, "3,3,4", "1,1" }, { 553_716, "3,3,3", "6,6" }, { 553_712, "3,3,3", "6,6" }, { 553_720, "2,5,6", "1,1" },
    };

    /// <summary>The upstream's last five pops (the capture's 117, page 1): each the triple of its slot pair; its record names the gate big or small.</summary>
    public static TheoryData<long, string, string, short> CapturedPops => new()
    {
        { 553_278, "6,6,6", "6,6", Tai },
        { 552_369, "6,6,6", "6,6", Tai },
        { 551_694, "1,1,1", "1,1", Xiu },
        { 550_988, "6,6,6", "6,6", Tai },
        { 550_208, "1,1,1", "1,1", Xiu },
    };

    [Fact]
    public void Only_a_slot_pair_of_1_or_6_with_the_same_triple_on_the_table_pops_and_on_the_images_two_gates()
    {
        var cases = 0;
        var pops = 0;
        for (var first = 1; first <= 6; first++)
        {
            for (var second = 1; second <= 6; second++)
            {
                for (var third = 1; third <= 6; third++)
                {
                    for (var left = 1; left <= 6; left++)
                    {
                        for (var right = 1; right <= 6; right++)
                        {
                            var pop = left == right && first == left && second == left && third == left && RulesImage.ContainsKey(left);
                            var gates = TaiXiuC5JackpotSlot.PoppingGates($"{first},{second},{third}", $"{left},{right}");

                            Assert.Equal(pop ? RulesImage[left] : [], gates);
                            pops += pop ? 1 : 0;
                            cases++;
                        }
                    }
                }
            }
        }

        Assert.Equal(216 * 36, cases);
        Assert.Equal(2, pops);
    }

    [Theory]
    [MemberData(nameof(CapturedNoPop))]
    public void A_slot_pair_whose_side_wins_without_the_triple_never_popped_upstream_nor_here(long round, string resultRaw, string jackpotRaw)
    {
        Assert.True(round > 0);
        Assert.Empty(TaiXiuC5JackpotSlot.PoppingGates(resultRaw, jackpotRaw));
    }

    [Theory]
    [MemberData(nameof(CapturedPops))]
    public void Every_upstream_pop_pops_here_on_the_gate_it_named_and_its_parity(long round, string resultRaw, string jackpotRaw, short named)
    {
        var gates = TaiXiuC5JackpotSlot.PoppingGates(resultRaw, jackpotRaw);

        Assert.True(round > 0);
        Assert.Equal(2, gates.Count);
        Assert.Equal(named, gates[0]);
        Assert.Equal(named == Tai ? Even : Odd, gates[1]);
    }

    [Theory]
    [InlineData("2,2,2", "2,2")]
    [InlineData("3,3,3", "3,3")]
    [InlineData("4,4,4", "4,4")]
    [InlineData("5,5,5", "5,5")]
    public void A_pair_of_another_face_with_its_triple_does_not_pop(string resultRaw, string jackpotRaw) =>
        Assert.Empty(TaiXiuC5JackpotSlot.PoppingGates(resultRaw, jackpotRaw));

    [Theory]
    [MemberData(nameof(NotASlot))]
    public void A_slot_that_is_not_two_faces_never_pops(string jackpotRaw)
    {
        Assert.Null(TaiXiuC5JackpotSlot.TryRead(jackpotRaw));
        Assert.Empty(TaiXiuC5JackpotSlot.PoppingGates("6,6,6", jackpotRaw));
    }

    [Fact]
    public void A_round_without_a_slot_or_a_result_never_pops()
    {
        Assert.Empty(TaiXiuC5JackpotSlot.PoppingGates("6,6,6", null));
        Assert.Empty(TaiXiuC5JackpotSlot.PoppingGates(null, "6,6"));
        Assert.Empty(TaiXiuC5JackpotSlot.PoppingGates("666", "6,6"));
    }

    [Fact]
    public void The_core_is_told_the_popped_gates_and_nothing_for_a_string_not_the_games()
    {
        // The core is told them once its step B declares ILiveJackpotRules on the rules (TaiXiuC5JackpotRules' summary).
        var rules = new TaiXiuC5JackpotRules();

        Assert.Equal(new[] { Tai, Even }, rules.PoppedGates("6,6,6", "6,6"));
        Assert.Equal(new[] { Xiu, Odd }, rules.PoppedGates("1,1,1", "1,1"));
        Assert.Empty(rules.PoppedGates("4,6,6", "6,6")!);
        Assert.Empty(rules.PoppedGates("3,3,3", "3,3")!);
        Assert.Null(rules.PoppedGates("666", "6,6"));
        Assert.Null(rules.PoppedGates("6,6,6", "66"));
        Assert.Null(rules.PoppedGates("6,6,6", ""));
    }

    [Theory]
    [InlineData("1,1", 1, 1)]
    [InlineData("6,6", 6, 6)]
    [InlineData("1,6", 1, 6)]
    [InlineData("3,4", 3, 4)]
    public void A_slot_reads_as_the_mirror_keeps_it(string jackpotRaw, int first, int second) =>
        Assert.Equal((first, second), TaiXiuC5JackpotSlot.TryRead(jackpotRaw));
}
