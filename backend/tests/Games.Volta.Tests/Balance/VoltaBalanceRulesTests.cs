using Games.Volta.Balance;
using Platform.Core.Live;

namespace Games.Volta.Tests.Balance;

/// <summary>
/// Volta S 325's live rules (docs/THIET-KE-VOLTA.md §B.5.2) over every result and every gate. The oracle is written from the owner's answers of
/// 2026-11-18 (Q-V1 1.96 the stake included on the winner — the provider's number for 325, the lead's call —, nothing on the loser; Q-V3 Home and
/// Away exclude each other; Q-V4 1.000 at least, in steps of 1.000, 50 million a gate and a match; Q-V7 the page's jackpot is display only), not
/// from the code under test.
/// </summary>
public sealed class VoltaBalanceRulesTests
{
    private static readonly short[] GateIds = [1, 2];

    private readonly VoltaBalanceRules _rules = new();

    /// <summary>The oracle: what a bet on <paramref name="gate"/> gets back when the home team scored <paramref name="home"/>, the away team <paramref name="away"/>.</summary>
    private static int Oracle(short gate, int home, int away) => gate switch
    {
        1 => home > away ? 19_600 : 0,
        2 => away > home ? 19_600 : 0,
        _ => throw new ArgumentOutOfRangeException(nameof(gate)),
    };

    [Fact]
    public void It_is_game_325_at_one_ninety_six_with_two_gates_and_no_rake()
    {
        Assert.Equal(325, _rules.GameId);
        Assert.Equal(19_600, VoltaBalanceRules.WinBp);
        Assert.Equal(GateIds, _rules.Gates);
        Assert.Equal(0, _rules.RakeBp);
    }

    [Fact]
    public void Its_pages_jackpot_is_display_only_so_its_rules_are_never_a_jackpot_rule()
    {
        // Q-V7: the provider's jackpot shows on the 325 page, and no pop is ever paid on it — the core pays a pop only on a game whose rules are a
        // jackpot rule (docs/THIET-KE-LIVE.md §5.14). Making these rules one would pay real coins on the provider's display.
        Assert.IsNotAssignableFrom<ILiveJackpotRules>(_rules);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void Every_gate_on_every_result_returns_what_the_owner_set_in_basis_points_of_the_stake(int home, int away)
    {
        var returns = _rules.Returns($"Bayern Munchen\tChelsea\t{home}\t{away}");

        Assert.NotNull(returns);
        Assert.Equal(GateIds, returns.Keys.Order());
        foreach (var gate in GateIds)
        {
            Assert.Equal(Oracle(gate, home, away), returns[gate]);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("Bayern Munchen\tChelsea\t1\t1")]
    [InlineData("Bayern Munchen\tChelsea\t0\t0")]
    [InlineData("Bayern Munchen\tChelsea\t2\t1")]
    [InlineData("Bayern Munchen\tChelsea\t1")]
    [InlineData("Bayern Munchen – Chelsea")]
    [InlineData("\tChelsea\t1\t0")]
    [InlineData("Bayern Munchen\tChelsea\tx\t0")]
    [InlineData("Bayern Munchen\tChelsea\t-1\t0")]
    [InlineData("Bayern Munchen\tChelsea\t1\t0\t")]
    public void A_string_that_is_not_a_result_returns_nothing_so_the_round_is_refunded(string raw) =>
        Assert.Null(_rules.Returns(raw));

    [Fact]
    public void A_settled_match_pays_the_winner_one_ninety_six_and_takes_the_loser()
    {
        // Through the money layer's own pure settlement: what the driver runs inside the settling transaction.
        var stakes = new[] { new LiveStake(7, 2, 50_000), new LiveStake(8, 1, 1_000) };

        var settled = LiveSettlement.TrySettle(_rules, "Bayern Munchen\tChelsea\t0\t1", stakes);

        Assert.NotNull(settled);
        Assert.Equal(98_000, settled.Players.Single(player => player.PlayerId == 7).Returned);
        Assert.Equal(0, settled.Players.Single(player => player.PlayerId == 8).Returned);
    }

    [Fact]
    public void The_limits_are_the_owners_and_can_be_played_under()
    {
        Assert.Equal(new LiveStakeLimits(1_000, 1_000, 50_000_000, 50_000_000), _rules.Limits);
        Assert.True(_rules.Limits.AreSound);
    }

    [Fact]
    public void Home_and_away_exclude_each_other() =>
        Assert.Equal(GateIds, _rules.ExclusiveGates.Single().Order());

    [Theory]
    [InlineData("Bayern Munchen\tChelsea\t0\t1", null)]
    [InlineData("", "empty")]
    [InlineData("Bayern Munchen\tChelsea\t1\t1", "level")]
    [InlineData("Bayern Munchen\tChelsea\t2\t1", "not-golden-goal")]
    public void A_string_that_is_no_result_is_diagnosed_like_the_family_does(string raw, string? code)
    {
        Assert.Equal(code, _rules.Diagnose(raw)?.Code);
        Assert.Equal(code is null, _rules.Returns(raw) is not null);
    }

    [Fact]
    public void The_profile_history_says_the_gates_and_the_result_in_the_players_words()
    {
        Assert.Equal("Đội nhà", _rules.GateWords(1));
        Assert.Equal("Đội khách", _rules.GateWords(2));
        Assert.Equal("Bayern Munchen 0-1 Chelsea", _rules.ResultWords("Bayern Munchen\tChelsea\t0\t1"));
    }
}
