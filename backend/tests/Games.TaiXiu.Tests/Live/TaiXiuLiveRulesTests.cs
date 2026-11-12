using Games.TaiXiu.Live;
using Platform.Core.Ledger;
using Platform.Core.Live;

namespace Games.TaiXiu.Tests.Live;

/// <summary>
/// Tài Xỉu Live's rules (docs/THIET-KE-TAI-XIU-LIVE.md §3): every ordered roll of three dice against a table worked out here from the faces
/// alone, every string that is not one, the limits, the pairs a player may not mix, and the words of the profile history — then the
/// core's own pure admission and settlement under these rules.
/// </summary>
public sealed class TaiXiuLiveRulesTests
{
    private const short Tai = 1;
    private const short Xiu = 2;
    private const short Even = 3;
    private const short Odd = 4;

    private static readonly TaiXiuLiveRules Rules = new();

    public static TheoryData<string> NotAResult =>
    [
        "", " ", "34", "3456", "045", "347", "945", " 345", "345 ", "34a", "a45", "３４５", "+12", "-12", "1,2,3", "1-2-3",
        "3 4", "٣٤٥", "\t34",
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
                        [Tai] = total >= 11 ? 19_800 : 0,
                        [Xiu] = total <= 10 ? 19_800 : 0,
                        [Even] = total % 2 == 0 ? 19_800 : 0,
                        [Odd] = total % 2 == 1 ? 19_800 : 0,
                    };

                    var returns = Rules.Returns($"{first}{second}{third}");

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
    [InlineData("111", Xiu, Odd)]
    [InlineData("222", Xiu, Even)]
    [InlineData("333", Xiu, Odd)]
    [InlineData("444", Tai, Even)]
    [InlineData("555", Tai, Odd)]
    [InlineData("666", Tai, Even)]
    public void A_triple_is_paid_by_its_total_like_any_roll(string triple, short side, short parity)
    {
        var returns = Rules.Returns(triple)!;

        Assert.Equal(new[] { side, parity }.Order(), returns.Where(gate => gate.Value == TaiXiuLiveRules.WinReturnBp).Select(gate => gate.Key).Order());
    }

    [Theory]
    [MemberData(nameof(NotAResult))]
    public void A_string_that_is_not_three_faces_is_no_result_and_is_never_paid_on(string raw)
    {
        Assert.Null(Rules.Returns(raw));
        Assert.Null(TaiXiuLiveRules.TryReadDice(raw));
        Assert.Equal(raw, Rules.ResultWords(raw));
    }

    [Fact]
    public void No_result_at_all_is_no_result()
    {
        Assert.Null(Rules.Returns(null!));
        Assert.Null(TaiXiuLiveRules.TryReadDice(null));
    }

    [Fact]
    public void The_four_gates_are_the_clients_and_each_has_a_return_in_every_result()
    {
        Assert.Equal(new[] { Tai, Xiu, Even, Odd }, Rules.Gates);
        Assert.Equal(305, Rules.GameId);
        Assert.Equal(0, Rules.RakeBp);
        Assert.Equal(Rules.Gates.Order(), Rules.Returns("125")!.Keys.Order());
    }

    [Fact]
    public void The_limits_are_the_smallest_chip_and_no_ceiling_but_the_balance()
    {
        var limits = Rules.Limits;

        Assert.True(limits.AreSound);
        Assert.Equal(new LiveStakeLimits(1_000, 1_000, MoneyLimits.MaxAbsoluteAmount, MoneyLimits.MaxAbsoluteAmount), limits);
    }

    [Fact]
    public void Tai_and_Xiu_are_one_pair_and_Chan_and_Le_another()
    {
        Assert.Equal(2, Rules.ExclusiveGates.Count);
        Assert.Equal(new[] { Tai, Xiu }, Rules.ExclusiveGates[0]);
        Assert.Equal(new[] { Even, Odd }, Rules.ExclusiveGates[1]);
    }

    [Theory]
    [InlineData(Tai, Xiu, false)]
    [InlineData(Xiu, Tai, false)]
    [InlineData(Even, Odd, false)]
    [InlineData(Odd, Even, false)]
    [InlineData(Tai, Even, true)]
    [InlineData(Xiu, Odd, true)]
    [InlineData(Tai, Tai, true)]
    public void A_player_who_holds_one_gate_of_a_pair_is_refused_the_other(short held, short asked, bool taken)
    {
        var decisions = Admit(new Dictionary<(long, short), long> { [(7, held)] = 1_000 }, Line(asked, 1_000));

        Assert.Equal(taken ? null : (LiveBetRefusal?)LiveBetRefusal.ExclusiveGate, decisions.Single().Refusal);
    }

    [Theory]
    [InlineData(Tai, Xiu)]
    [InlineData(Even, Odd)]
    public void One_request_with_both_gates_of_a_pair_is_refused_whole(short first, short second)
    {
        var decisions = Admit(new Dictionary<(long, short), long>(), Line(first, 1_000), Line(second, 1_000), Line(first == Tai ? Even : Tai, 1_000));

        Assert.Equal(LiveBetRefusal.ExclusiveGate, decisions.Single().Refusal);
    }

    [Theory]
    [InlineData(999L, LiveBetRefusal.BelowLeast)]
    [InlineData(1_500L, LiveBetRefusal.NotAUnit)]
    [InlineData(1_000L, null)]
    [InlineData(500_000_000L, null)]
    public void A_bet_is_a_whole_number_of_thousands_from_a_thousand(long amount, LiveBetRefusal? refusal)
    {
        var decisions = Admit(new Dictionary<(long, short), long>(), Line(Tai, amount));

        Assert.Equal(refusal, decisions.Single().Refusal);
    }

    [Fact]
    public void Settled_by_the_core_a_win_returns_the_stake_and_098_and_a_loss_nothing()
    {
        // 4-5-6 = 15: Tài and Lẻ win. Player 7 bets Tài 1,000 and Chẵn 3,000; player 8 bets Xỉu 2,000 and Lẻ 5,000.
        var result = LiveSettlement.Settle(
            Rules,
            "456",
            [new LiveStake(7, Tai, 1_000), new LiveStake(7, Even, 3_000), new LiveStake(8, Xiu, 2_000), new LiveStake(8, Odd, 5_000)]);

        Assert.NotNull(result);
        Assert.Equal(
            new[] { (7L, 4_000L, 1_980L), (8L, 7_000L, 9_900L) },
            result.Players.OrderBy(p => p.PlayerId).Select(p => (p.PlayerId, p.Stake, p.Returned)));
        Assert.Equal(0, result.TotalRake);
        Assert.Equal(11_000 - 11_880, result.HouseNet);
    }

    [Theory]
    [InlineData(Tai, "Tài")]
    [InlineData(Xiu, "Xỉu")]
    [InlineData(Even, "Chẵn")]
    [InlineData(Odd, "Lẻ")]
    [InlineData(9, "Cửa 9")]
    public void A_gate_has_the_games_word(short gate, string words) => Assert.Equal(words, Rules.GateWords(gate));

    [Theory]
    [InlineData("345", "3-4-5(Tài, Chẵn)")]
    [InlineData("111", "1-1-1(Xỉu, Lẻ)")]
    [InlineData("136", "1-3-6(Xỉu, Chẵn)")]
    [InlineData("566", "5-6-6(Tài, Lẻ)")]
    public void A_result_is_told_as_its_dice_its_side_and_its_parity(string raw, string words) => Assert.Equal(words, Rules.ResultWords(raw));

    private static LiveBetLine Line(short gate, long amount) => new(gate, amount);

    private static IReadOnlyList<LiveBetDecision> Admit(IReadOnlyDictionary<(long PlayerId, short Gate), long> held, params LiveBetLine[] lines) =>
        LiveBetAdmission.Decide(
            Rules,
            roundOpen: true,
            [new LiveBetRequest(Guid.NewGuid(), LoginId: 70, PlayerId: 7, lines)],
            new Dictionary<long, long> { [70] = 7 },
            held,
            new Dictionary<long, long> { [7] = 1_000_000_000 });
}
