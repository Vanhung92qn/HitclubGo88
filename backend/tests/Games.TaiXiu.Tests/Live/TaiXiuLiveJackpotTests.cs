using Games.TaiXiu.Live;

namespace Games.TaiXiu.Tests.Live;

/// <summary>
/// When Tài Xỉu Live's jackpot pops (docs/THIET-KE-TAI-XIU-LIVE.md §3.5): every one of the 216 ordered rolls against every one of the 36 mini
/// slot pairs, against the six cases of the client's rules image read here as a table; and every mini slot string that is not one.
/// </summary>
public sealed class TaiXiuLiveJackpotTests
{
    private const short Tai = 1;
    private const short Xiu = 2;
    private const short Even = 3;
    private const short Odd = 4;

    /// <summary>The rules image, "Có 6 trường hợp nổ hũ" (tai_xiu_livestream/data/sprites/main/text_tutorials.png), as it is written.</summary>
    private static readonly Dictionary<int, short[]> RulesImage = new()
    {
        [1] = [Xiu, Odd],
        [2] = [Xiu, Even],
        [3] = [Xiu, Odd],
        [4] = [Tai, Even],
        [5] = [Tai, Odd],
        [6] = [Tai, Even],
    };

    public static TheoryData<string> NotASlot =>
    [
        "", "4", "44", "4,", ",4", "4,4,4", "4;4", "4 ,4", " 4,4", "4,4 ", "0,0", "7,7", "a,b", "４,４", "4.4",
    ];

    /// <summary>
    /// Sunwin's own word on real rounds: every 1956 of game 305 in the old tool's capture (H:\Backup_SOUCRE\DucLiveSunwin_backup, read through a
    /// redacting scanner, 2026-11-13) — its session, result, mini slot and its <c>isJackpot</c>, false on all ten.
    /// </summary>
    public static TheoryData<long, string, string> CapturedRounds => new()
    {
        { 2_273_066, "114", "3,4" },
        { 2_273_067, "145", "5,1" },
        { 2_273_068, "136", "2,3" },
        { 2_273_141, "123", "2,1" },
        { 2_273_653, "245", "4,2" },
        { 2_273_654, "223", "1,3" },
        { 2_273_686, "236", "3,3" },
        { 2_273_687, "122", "1,6" },
        { 2_283_998, "244", "1,3" },
        { 2_292_621, "116", "2,2" },
    };

    /// <summary>
    /// The rule agrees with Sunwin's own <c>isJackpot</c> on every round captured: none popped. Round 2,292,621 tells the rules image's "same X"
    /// apart from a looser reading (the lead's question, 2026-11-13: does a pop also need its gates to win?): the mini slot shows 2,2 and the
    /// table 1-1-6 — Xỉu and Chẵn, the very gates 2-2-2 would win — and Sunwin did not pop. A pair on the slot with its gates winning is not
    /// enough: the table must show the triple, and then its gates win by construction.
    /// </summary>
    [Theory]
    [MemberData(nameof(CapturedRounds))]
    public void The_rule_says_what_sunwins_own_flag_said_on_every_captured_round(long sessionId, string resultRaw, string jackpotRaw)
    {
        Assert.True(sessionId > 0);
        Assert.Empty(TaiXiuLiveJackpot.PoppingGates(resultRaw, jackpotRaw));
    }

    [Fact]
    public void Only_a_mini_slot_pair_with_the_same_triple_on_the_table_pops_and_on_the_images_two_gates()
    {
        var pops = 0;
        var combinations = 0;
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
                            var gates = TaiXiuLiveJackpot.PoppingGates($"{first}{second}{third}", $"{left},{right}");
                            short[] expected = first == second && second == third && left == first && right == first ? RulesImage[first] : [];

                            Assert.Equal(expected, gates);
                            pops += gates.Count > 0 ? 1 : 0;
                            combinations++;
                        }
                    }
                }
            }
        }

        Assert.Equal(216 * 36, combinations);
        Assert.Equal(6, pops);
    }

    [Theory]
    [InlineData("111", "1,1")]
    [InlineData("222", "2,2")]
    [InlineData("333", "3,3")]
    [InlineData("444", "4,4")]
    [InlineData("555", "5,5")]
    [InlineData("666", "6,6")]
    public void The_popping_gates_are_the_two_gates_the_triple_wins(string resultRaw, string jackpotRaw)
    {
        var returns = new TaiXiuLiveRules().Returns(resultRaw)!;

        Assert.Equal(
            returns.Where(gate => gate.Value == TaiXiuLiveRules.WinReturnBp).Select(gate => gate.Key).Order(),
            TaiXiuLiveJackpot.PoppingGates(resultRaw, jackpotRaw).Order());
    }

    [Theory]
    [MemberData(nameof(NotASlot))]
    public void A_mini_slot_that_is_not_two_faces_never_pops(string jackpotRaw)
    {
        Assert.Null(TaiXiuLiveJackpot.TryReadSlot(jackpotRaw));
        Assert.Empty(TaiXiuLiveJackpot.PoppingGates("444", jackpotRaw));
    }

    [Fact]
    public void A_round_without_a_mini_slot_never_pops()
    {
        Assert.Null(TaiXiuLiveJackpot.TryReadSlot(null));
        Assert.Empty(TaiXiuLiveJackpot.PoppingGates("444", null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("44")]
    [InlineData("4444")]
    [InlineData("044")]
    public void A_result_that_is_not_three_faces_never_pops(string? resultRaw) =>
        Assert.Empty(TaiXiuLiveJackpot.PoppingGates(resultRaw, "4,4"));

    [Theory]
    [InlineData("3,4", 3, 4)]
    [InlineData("2,2", 2, 2)]
    [InlineData("6,1", 6, 1)]
    public void A_mini_slot_reads_as_the_dealer_sends_it(string jackpotRaw, int first, int second) =>
        Assert.Equal((first, second), TaiXiuLiveJackpot.TryReadSlot(jackpotRaw));

    /// <summary>
    /// What the core is told (ILiveJackpotRules.PoppedGates, live-core-4): for every readable roll and mini slot, the gates the rules image pops,
    /// none when it does not; and null — nothing shared on a guess — when either string is not the game's.
    /// </summary>
    [Fact]
    public void The_core_is_told_the_popped_gates_and_nothing_for_a_string_not_the_games()
    {
        var rules = new TaiXiuLiveRules();
        Assert.IsAssignableFrom<Platform.Core.Live.ILiveJackpotRules>(rules);
        var seen = 0;
        for (var a = 1; a <= 6; a++)
        {
            for (var b = 1; b <= 6; b++)
            {
                for (var c = 1; c <= 6; c++)
                {
                    for (var x = 1; x <= 6; x++)
                    {
                        for (var y = 1; y <= 6; y++)
                        {
                            var raw = string.Concat(a, b, c);
                            var slot = string.Concat(x, ",", y);
                            var gates = rules.PoppedGates(raw, slot);
                            Assert.NotNull(gates);
                            var pops = a == b && b == c && x == a && y == a;
                            Assert.Equal(pops ? RulesImage[a] : [], gates);
                            seen++;
                        }
                    }
                }
            }
        }

        Assert.Equal(216 * 36, seen);
        foreach (var (raw, slot) in new[] { ("33", "3,3"), ("333", "33"), ("333", "3,3,3"), ("", ""), ("777", "7,7"), ("333", "3;3"), ("3 3 3", "3,3") })
        {
            Assert.Null(rules.PoppedGates(raw, slot));
        }
    }
}
