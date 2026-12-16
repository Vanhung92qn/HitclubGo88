using Platform.Api.Dialects.SimmsJson;
using Platform.Infrastructure.Games.Aviator;

namespace Platform.Identity.Tests;

/// <summary>
/// Aviator Classic's history row (docs/cong/go88/HOP-DONG-AVIATOR.md §10, §10.2): its net, and its <c>game_your_bet</c> — the rate it cashed
/// out at, and 🔴 its OWN share of the pop: the player's share split between its bets in the round by the core's rule, never the whole
/// share copied onto each.
/// </summary>
public sealed class AviatorClassicYourBetTests
{
    [Fact]
    public void The_contracts_example_splits_a_share_between_two_bets_by_stake_the_coin_left_to_the_larger_remainder()
    {
        // 1,000,001 over 100,000 and 200,000: 333,333.67 and 666,667.33 floored leave a coin, to the first (contract §10.2).
        IReadOnlyList<AviatorPanelStake> stakes = [new(1, 100_000), new(2, 200_000)];
        Assert.Equal(333_334, SimmsJsonRest.AviatorClassicJackpotOfBet(Bet(1, 100_000, 1_000_001, stakes)));
        Assert.Equal(666_667, SimmsJsonRest.AviatorClassicJackpotOfBet(Bet(2, 200_000, 1_000_001, stakes)));
    }

    [Fact]
    public void One_bet_has_the_share_whole_and_equal_remainders_and_stakes_leave_the_coin_to_the_lower_panel()
    {
        Assert.Equal(7_146_107, SimmsJsonRest.AviatorClassicJackpotOfBet(Bet(1, 50_000, 7_146_107, [new(1, 50_000)])));

        IReadOnlyList<AviatorPanelStake> even = [new(1, 500), new(2, 500)];
        Assert.Equal((2L, 1L), (SimmsJsonRest.AviatorClassicJackpotOfBet(Bet(1, 500, 3, even)), SimmsJsonRest.AviatorClassicJackpotOfBet(Bet(2, 500, 3, even))));
        Assert.Equal(0, SimmsJsonRest.AviatorClassicJackpotOfBet(Bet(1, 500, 0, even)));
    }

    [Fact]
    public void The_bet_says_its_rate_only_when_it_cashed_out_and_its_jackpot_only_when_it_has_one()
    {
        Assert.Equal("""{"sessionId":7,"pEOd":2.35}""", SimmsJsonRest.AviatorClassicYourBet(Bet(1, 10_000, 0, [new(1, 10_000)], AviatorBetStatus.CashedOut, 235, 23_500)));
        Assert.Equal("""{"sessionId":7,"jackpot":5}""", SimmsJsonRest.AviatorClassicYourBet(Bet(1, 10_000, 5, [new(1, 10_000)], AviatorBetStatus.Lost)));
        Assert.Equal("""{"sessionId":7}""", SimmsJsonRest.AviatorClassicYourBet(Bet(1, 10_000, 0, [new(1, 10_000)], AviatorBetStatus.Refunded)));
        Assert.Equal("""{"sessionId":7,"pEOd":1197.27,"jackpot":9}""", SimmsJsonRest.AviatorClassicYourBet(Bet(1, 100, 9, [new(1, 100)], AviatorBetStatus.CashedOut, 119_727, 119_727)));
    }

    [Fact]
    public void The_net_is_what_came_back_less_the_stake_and_a_bet_still_open_is_no_row()
    {
        Assert.Equal(13_500, SimmsJsonRest.AviatorClassicNetOf(Bet(1, 10_000, 0, [], AviatorBetStatus.CashedOut, 235, 23_500)));
        Assert.Equal(-10_000, SimmsJsonRest.AviatorClassicNetOf(Bet(1, 10_000, 0, [], AviatorBetStatus.Lost)));
        Assert.Equal(0, SimmsJsonRest.AviatorClassicNetOf(Bet(1, 10_000, 0, [], AviatorBetStatus.Refunded)));
        Assert.Throws<InvalidOperationException>(() => SimmsJsonRest.AviatorClassicNetOf(Bet(1, 10_000, 0, [], AviatorBetStatus.Open)));
    }

    private static AviatorBetLine Bet(
        int eid, long stake, long share, IReadOnlyList<AviatorPanelStake> stakes, AviatorBetStatus status = AviatorBetStatus.Lost, int? cashRate = null, long? won = null) =>
        new(7, DateTimeOffset.UnixEpoch, eid, stake, status, cashRate, won, share, stakes);
}
