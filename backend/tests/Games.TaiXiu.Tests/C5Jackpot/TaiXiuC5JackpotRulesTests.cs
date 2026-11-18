using Games.TaiXiu.C5Jackpot;
using Platform.Core.Live;

namespace Games.TaiXiu.Tests.C5Jackpot;

/// <summary>
/// Tài Xỉu Jackpot's rules (docs/THIET-KE-TAI-XIU-JACKPOT.md §3): every ordered roll of three dice against a table worked out here from the faces
/// alone, every string that is not one, the limits, both sides of a pair allowed, and the words of the profile history — then the core's own
/// pure admission and settlement under these rules.
/// </summary>
public sealed class TaiXiuC5JackpotRulesTests
{
    private const short Tai = 1;
    private const short Xiu = 2;
    private const short Even = 3;
    private const short Odd = 4;

    /// <summary>What a winning bet returns under the page's "1:1.95", the stake included, worked out here: 1.95 × 10 000.</summary>
    private const int Win = 19_500;

    private static readonly TaiXiuC5JackpotRules Rules = new();

    public static TheoryData<string> NotAResult =>
    [
        "", " ", "113", "1,1", "1,1,", ",1,1", "1,1,3,", "1,1,3,4", " 1,1,3", "1,1,3 ", "1, 1,3", "1,1 ,3", "0,1,1", "1,1,7", "9,1,1",
        "1;1;3", "1-1-3", "1.1.3", "1,,1,3", "a,1,3", "１,1,3", "1,1,３", "+1,1,3", "\t1,1,3", "٣,٤,٥", "1,1,3\n", "11,1,3",
    ];

    [Fact]
    public void Every_ordered_roll_pays_its_side_and_its_parity_and_nothing_else()
    {
        var rolls = 0;
        for (var first = 1; first <= 6; first++)
        {
            for (var second = 1; second <= 6; second++)
            {
                for (var third = 1; third <= 6; third++)
                {
                    var total = first + second + third;
                    var expected = new Dictionary<short, int>
                    {
                        [Tai] = total >= 11 ? Win : 0,
                        [Xiu] = total <= 10 ? Win : 0,
                        [Even] = total % 2 == 0 ? Win : 0,
                        [Odd] = total % 2 == 1 ? Win : 0,
                    };

                    var returns = Rules.Returns($"{first},{second},{third}");

                    Assert.NotNull(returns);
                    Assert.Equal(expected.OrderBy(gate => gate.Key), returns.OrderBy(gate => gate.Key));
                    Assert.Equal(2, returns.Values.Count(value => value > 0));
                    rolls++;
                }
            }
        }

        Assert.Equal(216, rolls);
    }

    [Theory]
    [InlineData("1,1,1", Xiu, Odd)]
    [InlineData("2,2,2", Xiu, Even)]
    [InlineData("3,3,3", Xiu, Odd)]
    [InlineData("4,4,4", Tai, Even)]
    [InlineData("5,5,5", Tai, Odd)]
    [InlineData("6,6,6", Tai, Even)]
    public void A_triple_is_paid_by_its_total_like_any_roll(string triple, short side, short parity)
    {
        var returns = Rules.Returns(triple)!;

        Assert.Equal(new[] { side, parity }.Order(), returns.Where(gate => gate.Value == TaiXiuC5JackpotRules.WinReturnBp).Select(gate => gate.Key).Order());
    }

    [Theory]
    [MemberData(nameof(NotAResult))]
    public void A_string_that_is_not_three_faces_with_commas_is_no_result_and_is_never_paid_on(string raw)
    {
        Assert.Null(Rules.Returns(raw));
        Assert.Null(TaiXiuC5JackpotRules.TryReadDice(raw));
        Assert.Equal(raw, Rules.ResultWords(raw));
    }

    [Fact]
    public void No_result_at_all_is_no_result()
    {
        Assert.Null(Rules.Returns(null!));
        Assert.Null(TaiXiuC5JackpotRules.TryReadDice(null));
    }

    [Fact]
    public void The_four_gates_are_the_pages_and_each_has_a_return_in_every_result()
    {
        Assert.Equal(new[] { Tai, Xiu, Even, Odd }, Rules.Gates);
        Assert.Equal(327, Rules.GameId);
        Assert.Equal(0, Rules.RakeBp);
        Assert.Equal(Rules.Gates.Order(), Rules.Returns("1,2,5")!.Keys.Order());
    }

    [Fact]
    public void The_limits_are_the_least_chip_in_its_steps_and_500_million_a_gate()
    {
        var limits = Rules.Limits;

        Assert.True(limits.AreSound);
        Assert.Equal(new LiveStakeLimits(10_000, 10_000, 500_000_000, 2_000_000_000), limits);
    }

    [Fact]
    public void A_player_may_bet_both_sides_of_a_pair()
    {
        Assert.Empty(Rules.ExclusiveGates);

        var held = Admit(new Dictionary<(long, short), long> { [(7, Tai)] = 10_000, [(7, Even)] = 10_000 }, Line(Xiu, 10_000), Line(Odd, 10_000));
        var together = Admit(new Dictionary<(long, short), long>(), Line(Tai, 10_000), Line(Xiu, 10_000), Line(Even, 10_000), Line(Odd, 10_000));

        Assert.Null(held.Single().Refusal);
        Assert.Null(together.Single().Refusal);
    }

    [Theory]
    [InlineData(9_999L, LiveBetRefusal.BelowLeast)]
    [InlineData(15_000L, LiveBetRefusal.NotAUnit)]
    [InlineData(10_000L, null)]
    [InlineData(50_000_000L, null)]
    [InlineData(500_000_000L, null)]
    [InlineData(500_010_000L, LiveBetRefusal.OverGateLimit)]
    public void A_bet_is_a_whole_number_of_ten_thousands_up_to_500_million_a_gate(long amount, LiveBetRefusal? refusal)
    {
        var decisions = Admit(new Dictionary<(long, short), long>(), Line(Tai, amount));

        Assert.Equal(refusal, decisions.Single().Refusal);
    }

    [Fact]
    public void Settled_by_the_core_a_win_returns_the_stake_and_095_and_a_loss_nothing()
    {
        // 4-5-6 = 15: Tài and Lẻ win. Player 7 bets Tài 10,000 and Chẵn 30,000; player 8 bets Xỉu 20,000 and Lẻ 50,000.
        var result = LiveSettlement.Settle(
            Rules,
            "4,5,6",
            [new LiveStake(7, Tai, 10_000), new LiveStake(7, Even, 30_000), new LiveStake(8, Xiu, 20_000), new LiveStake(8, Odd, 50_000)]);

        Assert.NotNull(result);
        Assert.Equal(
            new[] { (7L, 40_000L, 19_500L), (8L, 70_000L, 97_500L) },
            result.Players.OrderBy(p => p.PlayerId).Select(p => (p.PlayerId, p.Stake, p.Returned)));
        Assert.Equal(0, result.TotalRake);
        Assert.Equal(110_000 - 117_000, result.HouseNet);
    }

    [Fact]
    public void Both_sides_of_both_pairs_return_195_percent_of_half_the_money()
    {
        // 1-1-3 = 5: Xỉu and Lẻ win. One player, 10,000 on each gate: 40,000 in, 2 × 19,500 back — the house keeps 1,000.
        var result = LiveSettlement.Settle(
            Rules,
            "1,1,3",
            [new LiveStake(7, Tai, 10_000), new LiveStake(7, Xiu, 10_000), new LiveStake(7, Even, 10_000), new LiveStake(7, Odd, 10_000)]);

        Assert.NotNull(result);
        Assert.Equal(39_000, result.Players.Single().Returned);
        Assert.Equal(1_000, result.HouseNet);
    }

    [Theory]
    [InlineData(Tai, "Tài")]
    [InlineData(Xiu, "Xỉu")]
    [InlineData(Even, "Chẵn")]
    [InlineData(Odd, "Lẻ")]
    [InlineData(9, "Cửa 9")]
    public void A_gate_has_the_games_word(short gate, string words) => Assert.Equal(words, Rules.GateWords(gate));

    [Theory]
    [InlineData("3,4,5", "3-4-5(Tài, Chẵn)")]
    [InlineData("1,1,1", "1-1-1(Xỉu, Lẻ)")]
    [InlineData("1,3,6", "1-3-6(Xỉu, Chẵn)")]
    [InlineData("5,6,6", "5-6-6(Tài, Lẻ)")]
    [InlineData("1,1,3", "1-1-3(Xỉu, Lẻ)")]
    public void A_result_is_told_as_its_dice_its_side_and_its_parity(string raw, string words) => Assert.Equal(words, Rules.ResultWords(raw));

    private static LiveBetLine Line(short gate, long amount) => new(gate, amount);

    private static IReadOnlyList<LiveBetDecision> Admit(IReadOnlyDictionary<(long PlayerId, short Gate), long> held, params LiveBetLine[] lines) =>
        LiveBetAdmission.Decide(
            Rules,
            roundOpen: true,
            [new LiveBetRequest(Guid.NewGuid(), LoginId: 70, PlayerId: 7, lines)],
            new Dictionary<long, long> { [70] = 7 },
            held,
            new Dictionary<long, long> { [7] = 10_000_000_000 });
}
