using Games.RongHo.Live;
using Platform.Core.Live;

namespace Games.RongHo.Tests.Live;

/// <summary>
/// Rồng Hổ Live's rules (docs/THIET-KE-RONG-HO-LIVE.md §3) over every result the Dealer can give and every gate, and over every pair of
/// cards the Dealer can deal. The oracle is written from the page's own guide (spr_introduce.png: Rồng/Hổ 1:2, Hoà 1:11, Hoà đồng hoa 1:51,
/// "hoàn 1/2 tiền cược ở cửa Rồng và Hổ"; "A &lt; 2 &lt; … &lt; K"; "Hai lá bài cùng điểm và đồng chất") and the owner's R1 (a suited tie is a
/// tie: the tie gate wins on it), not from the code under test. Anything that is not exactly one of the four wire names is not a result:
/// null, so the round is refunded and never paid on a guess.
/// </summary>
public sealed class RongHoLiveRulesTests
{
    private static readonly string[] Names = ["dragon", "tiger", "tie", "suited_tie"];

    private static readonly string[] Words = ["Rồng", "Hổ", "Hoà", "Hoà đồng hoa"];

    private static readonly short[] GateIds = [1, 2, 3, 4];

    private readonly RongHoLiveRules _rules = new();

    /// <summary>The oracle: what a bet on gate <paramref name="gate"/> (1..4) gets back, in basis points, when the Dealer says <paramref name="result"/>.</summary>
    private static int Oracle(short gate, string result)
    {
        var isTie = result is "tie" or "suited_tie";
        return gate switch
        {
            1 => result == "dragon" ? 20_000 : isTie ? 5_000 : 0,
            2 => result == "tiger" ? 20_000 : isTie ? 5_000 : 0,
            3 => isTie ? 110_000 : 0,
            4 => result == "suited_tie" ? 510_000 : 0,
            _ => throw new ArgumentOutOfRangeException(nameof(gate)),
        };
    }

    /// <summary>The oracle's reading of two cards: the higher value wins, ace lowest; equal values tie, suited when the suits are equal.</summary>
    private static string Oracle(int dragonSuit, int dragonValue, int tigerSuit, int tigerValue) =>
        dragonValue != tigerValue ? (dragonValue > tigerValue ? "dragon" : "tiger") : dragonSuit == tigerSuit ? "suited_tie" : "tie";

    [Fact]
    public void Every_gate_on_every_result_returns_what_the_page_says_in_basis_points_of_the_stake()
    {
        var seen = 0;
        foreach (var result in Names)
        {
            var returns = _rules.Returns(result);
            Assert.NotNull(returns);
            Assert.Equal(GateIds, returns.Keys.Order());
            foreach (var gate in GateIds)
            {
                Assert.Equal(Oracle(gate, result), returns[gate]);
                seen++;
            }
        }

        Assert.Equal(16, seen);
    }

    [Fact]
    public void Every_pair_of_cards_wins_the_gate_its_values_and_suits_say_and_pays_every_gate_through_it()
    {
        var byResult = new Dictionary<string, int>();
        var seen = 0;
        for (var ds = 1; ds <= 4; ds++)
        {
            for (var dv = 1; dv <= 13; dv++)
            {
                for (var ts = 1; ts <= 4; ts++)
                {
                    for (var tv = 1; tv <= 13; tv++)
                    {
                        var expected = Oracle(ds, dv, ts, tv);
                        var winner = RongHoLiveCards.WinnerOf(new RongHoLiveCard(ds, dv), new RongHoLiveCard(ts, tv));
                        Assert.Equal(expected, RongHoLiveGates.NameOf(winner));

                        // The long form the Dealer's history gives reads back to these cards, and the gate it names pays as the oracle.
                        var longForm = $"{expected}-s{ds}v{dv}:s{ts}v{tv}";
                        Assert.True(RongHoLiveCards.TryRead(longForm, out var read, out var dragon, out var tiger), longForm);
                        Assert.Equal((winner, new RongHoLiveCard(ds, dv), new RongHoLiveCard(ts, tv)), (read, dragon, tiger));
                        var returns = _rules.Returns(expected)!;
                        foreach (var gate in GateIds)
                        {
                            Assert.Equal(Oracle(gate, expected), returns[gate]);
                        }

                        byResult[expected] = byResult.GetValueOrDefault(expected) + 1;
                        seen++;
                    }
                }
            }
        }

        // 52 × 52 deals: 13 values × 4 × 4 suits are of one value, 52 of them one suit too; the rest split evenly.
        Assert.Equal(2_704, seen);
        Assert.Equal(1_248, byResult["dragon"]);
        Assert.Equal(1_248, byResult["tiger"]);
        Assert.Equal(156, byResult["tie"]);
        Assert.Equal(52, byResult["suited_tie"]);
    }

    [Theory]
    [InlineData("tiger-s4v10:s1v11")] // prod, round 1010609: the Dragon's 10 below the Tiger's jack.
    [InlineData("dragon-s1v9:s1v1")] // the capture of 2026-11-16, round 1010621.
    [InlineData("dragon-s4v10:s4v6")]
    [InlineData("suited_tie-s4v2:s4v2")]
    [InlineData("tie-s1v13:s3v13")]
    public void The_dealers_long_results_read_as_their_two_cards(string longForm) =>
        Assert.True(RongHoLiveCards.TryRead(longForm, out _, out _, out _));

    [Theory]
    [InlineData("dragon-s1v9:s1v10")] // the cards win the Tiger, not the gate named.
    [InlineData("tie-s4v2:s4v2")] // a suited tie named a plain one.
    [InlineData("suited_tie-s1v2:s4v2")] // a plain tie named a suited one.
    [InlineData("dragon")]
    [InlineData("dragon-s1v10")]
    [InlineData("dragon-s1v10:")]
    [InlineData("dragon-s0v10:s1v9")]
    [InlineData("dragon-s5v10:s1v9")]
    [InlineData("dragon-s1v14:s1v9")]
    [InlineData("dragon-s1v10:s1v0")]
    [InlineData("dragon-s1v10:s1v09")]
    [InlineData("dragon-S1V10:s1v9")]
    [InlineData("Dragon-s1v10:s1v9")]
    [InlineData("dragon-s1v10:s1v9 ")]
    [InlineData("dragon-s1v10:s1v9:s1v8")]
    [InlineData("dragon-10:1:9:1")]
    [InlineData("")]
    public void Anything_else_draws_no_card(string text) =>
        Assert.False(RongHoLiveCards.TryRead(text, out _, out _, out _));

    [Theory]
    [InlineData("")]
    [InlineData("Dragon")]
    [InlineData("DRAGON")]
    [InlineData(" dragon")]
    [InlineData("dragon ")]
    [InlineData("dragon\n")]
    [InlineData("suited-tie")]
    [InlineData("suitedtie")]
    [InlineData("suited tie")]
    [InlineData("tie-")]
    [InlineData("dragon-s1v10:s1v9")] // the long form never reaches result_raw (V354); met, the round is refunded.
    [InlineData("banker")]
    [InlineData("rồng")]
    [InlineData("1")]
    [InlineData("dragon,tiger")]
    public void Anything_but_one_of_the_four_wire_names_is_not_a_result(string raw)
    {
        Assert.Null(_rules.Returns(raw));
        Assert.Null(RongHoLiveGates.WinnerOf(raw));
    }

    [Fact]
    public void A_result_far_longer_than_any_the_dealer_gives_is_not_read()
    {
        Assert.Null(_rules.Returns("suited_tie" + new string('x', 1_000)));
        Assert.Equal(RongHoLiveGates.MostResultLength, "suited_tie".Length);
        Assert.NotNull(_rules.Returns("suited_tie"));
    }

    [Fact]
    public void The_gates_are_one_to_four_in_the_pages_order_none_exclusive_and_no_rake()
    {
        Assert.Equal(320, _rules.GameId);
        Assert.Equal(GateIds, _rules.Gates);
        Assert.Empty(_rules.ExclusiveGates);
        Assert.Equal(0, _rules.RakeBp);
        for (var i = 0; i < 4; i++)
        {
            var gate = (RongHoLiveGate)(i + 1);
            Assert.Equal((short)(i + 1), RongHoLiveGates.IdOf(gate));
            Assert.True(RongHoLiveGates.TryGate(Names[i], out var named));
            Assert.Equal(gate, named);
            Assert.Equal(Names[i], RongHoLiveGates.NameOf(gate));
            Assert.True(RongHoLiveGates.TryGateOfId((short)(i + 1), out var ofId));
            Assert.Equal(gate, ofId);
        }

        Assert.False(RongHoLiveGates.TryGateOfId(0, out _));
        Assert.False(RongHoLiveGates.TryGateOfId(5, out _));
        Assert.False(RongHoLiveGates.TryGate("Tiger", out _));
        Assert.False(RongHoLiveGates.TryGate(null, out _));
    }

    [Fact]
    public void The_limits_are_the_owners_and_can_be_played_under()
    {
        Assert.Equal(new LiveStakeLimits(10_000, 10_000, 500_000_000, 2_000_000_000), _rules.Limits);
        Assert.True(_rules.Limits.AreSound);
    }

    [Fact]
    public void A_suited_tie_settles_to_the_coin_as_the_dealers_top_winners_of_that_round_were_paid()
    {
        // The capture's round 1010625 (suited tie): its top winners were paid 12 750 000 = 250 000 × 51 and 10 325 000 = 200 000 × 51 +
        // 250 000 / 2 — a suited tie bet 51 times back and a Dragon bet half back. Here those two players, and a third on Hoà and Hổ.
        LiveStake[] stakes =
        [
            new(1, 4, 250_000),
            new(2, 4, 200_000),
            new(2, 1, 250_000),
            new(3, 3, 10_000),
            new(3, 2, 20_000),
        ];

        var settled = LiveSettlement.Settle(_rules, "suited_tie", stakes)!;

        Assert.Equal(new LivePlayerResult(1, 250_000, 12_750_000, 0), settled.Players.Single(p => p.PlayerId == 1));
        Assert.Equal(new LivePlayerResult(2, 450_000, 10_325_000, 0), settled.Players.Single(p => p.PlayerId == 2));
        Assert.Equal(new LivePlayerResult(3, 30_000, 110_000 + 10_000, 0), settled.Players.Single(p => p.PlayerId == 3));
        Assert.Equal(730_000 - (12_750_000 + 10_325_000 + 120_000), settled.HouseNet);
    }

    [Fact]
    public void A_plain_tie_pays_the_tie_gate_returns_half_on_the_sides_and_takes_a_suited_tie_bet()
    {
        LiveStake[] stakes = [new(1, 1, 100_000), new(1, 2, 60_000), new(1, 3, 10_000), new(1, 4, 10_000)];

        var settled = LiveSettlement.Settle(_rules, "tie", stakes)!;

        Assert.Equal(new LivePlayerResult(1, 180_000, 50_000 + 30_000 + 110_000, 0), settled.Players.Single());
    }

    [Fact]
    public void The_history_says_the_gates_as_the_page_does()
    {
        Assert.Equal(Words, GateIds.Select(_rules.GateWords));
        Assert.Equal("Cửa 9", _rules.GateWords(9));
        Assert.Equal(Words, Names.Select(_rules.ResultWords));
        Assert.Equal("Dragon", _rules.ResultWords("Dragon"));
    }
}
