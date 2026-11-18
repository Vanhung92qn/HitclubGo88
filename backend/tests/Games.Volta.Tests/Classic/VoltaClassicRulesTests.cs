using Games.Volta.Classic;
using Platform.Core.Live;

namespace Games.Volta.Tests.Classic;

/// <summary>
/// Volta 313's live rules (docs/THIET-KE-VOLTA.md §B.5.2) over every result and every gate. The oracle is written from the owner's answers of
/// 2026-11-18 (Q-V1 1.98 the stake included on the winner, nothing on the loser; Q-V3 Home and Away exclude each other; Q-V4 1.000 at least,
/// in steps of 1.000, 50 million a gate and a match), not from the code under test.
/// </summary>
public sealed class VoltaClassicRulesTests
{
    private static readonly short[] GateIds = [1, 2];

    private readonly VoltaClassicRules _rules = new();

    /// <summary>The oracle: what a bet on <paramref name="gate"/> gets back when the home team scored <paramref name="home"/>, the away team <paramref name="away"/>.</summary>
    private static int Oracle(short gate, int home, int away) => gate switch
    {
        1 => home > away ? 19_800 : 0,
        2 => away > home ? 19_800 : 0,
        _ => throw new ArgumentOutOfRangeException(nameof(gate)),
    };

    [Fact]
    public void It_is_game_313_at_one_ninety_eight_with_two_gates_no_rake_and_no_jackpot()
    {
        Assert.Equal(313, _rules.GameId);
        Assert.Equal(19_800, VoltaClassicRules.WinBp);
        Assert.Equal("1.98", VoltaClassicRules.DisplayOdds);
        Assert.Equal(GateIds, _rules.Gates);
        Assert.Equal(0, _rules.RakeBp);
        // The 313 page has no jackpot: never a jackpot rule (docs/THIET-KE-LIVE.md §5.14 — only a game whose rules are one is paid a pop).
        Assert.IsNotAssignableFrom<ILiveJackpotRules>(_rules);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void Every_gate_on_every_result_returns_what_the_owner_set_in_basis_points_of_the_stake(int home, int away)
    {
        var returns = _rules.Returns($"Atletico Madrid\tTottenham\t{home}\t{away}");

        Assert.NotNull(returns);
        Assert.Equal(GateIds, returns.Keys.Order());
        foreach (var gate in GateIds)
        {
            Assert.Equal(Oracle(gate, home, away), returns[gate]);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("Atletico Madrid\tTottenham\t1\t1")]
    [InlineData("Atletico Madrid\tTottenham\t0\t0")]
    [InlineData("Atletico Madrid\tTottenham\t2\t1")]
    [InlineData("Atletico Madrid\tTottenham\t1")]
    [InlineData("Atletico Madrid – Tottenham")]
    [InlineData("\tTottenham\t1\t0")]
    [InlineData("Atletico Madrid\tTottenham\tx\t0")]
    [InlineData("tiger")]
    [InlineData("345")]
    public void A_string_that_is_not_a_result_returns_nothing_so_the_round_is_refunded(string raw) =>
        Assert.Null(_rules.Returns(raw));

    [Fact]
    public void A_settled_match_pays_the_winner_one_ninety_eight_and_takes_the_loser()
    {
        // Through the money layer's own pure settlement: what the driver runs inside the settling transaction.
        var stakes = new[] { new LiveStake(7, 1, 50_000), new LiveStake(8, 2, 1_000) };

        var settled = LiveSettlement.TrySettle(_rules, "Atletico Madrid\tTottenham\t1\t0", stakes);

        Assert.NotNull(settled);
        Assert.Equal(99_000, settled.Players.Single(player => player.PlayerId == 7).Returned);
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
    [InlineData("Napoli\tTottenham\t0\t1", null)]
    [InlineData("", "empty")]
    [InlineData("Napoli\tTottenham\t1", "not-four-parts")]
    [InlineData("\tTottenham\t1\t0", "no-home-name")]
    [InlineData("Napoli\t \t1\t0", "no-away-name")]
    [InlineData("Napoli\tTottenham\tx\t0", "not-a-score")]
    [InlineData("Napoli\tTottenham\t1\t1", "level")]
    [InlineData("Napoli\tTottenham\t2\t1", "not-golden-goal")]
    public void A_string_that_is_no_result_is_diagnosed_with_a_stable_code_and_vietnamese_words(string raw, string? code)
    {
        var problem = _rules.Diagnose(raw);

        Assert.Equal(code, problem?.Code);
        Assert.Equal(code is null, _rules.Returns(raw) is not null);
        if (problem is not null)
        {
            Assert.All(problem.Code, letter => Assert.True(letter is >= 'a' and <= 'z' or '-'));
            Assert.False(string.IsNullOrWhiteSpace(problem.Words));
            Assert.DoesNotContain('\t', problem.Detail);
        }
    }

    [Fact]
    public void The_profile_history_says_the_gates_and_the_result_in_the_players_words()
    {
        Assert.Equal("Đội nhà", _rules.GateWords(1));
        Assert.Equal("Đội khách", _rules.GateWords(2));
        Assert.Equal("Cửa 9", _rules.GateWords(9));
        Assert.Equal("Napoli 0-1 Tottenham", _rules.ResultWords("Napoli\tTottenham\t0\t1"));
        Assert.Equal("Napoli Tottenham 1 1", _rules.ResultWords("Napoli\tTottenham\t1\t1"));
    }
}
