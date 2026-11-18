using Games.BauCua.Live;
using Platform.Core.Live;

namespace Games.BauCua.Tests.Live;

/// <summary>
/// Bầu Cua Live's rules (docs/THIET-KE-BAU-CUA-LIVE.md §3) over every result the Dealer can give — all 216 ordered triples of the six wire
/// names — and every gate. The oracle is written from the page's own words ("x2(3,4) nếu ra 1(2,3) xí ngầu"), counting the dice itself,
/// not from the family's paytable the rules use. Anything that is not exactly three wire names is not a result: null, so the round is
/// refunded and never paid on a guess.
/// </summary>
public sealed class BauCuaLiveRulesTests
{
    private static readonly string[] Names = ["deer", "gourd", "chicken", "fish", "crab", "shrimp"];

    private static readonly string[] Words = ["Nai", "Bầu", "Gà", "Cá", "Cua", "Tôm"];

    private static readonly short[] GateIds = [1, 2, 3, 4, 5, 6];

    private readonly BauCuaLiveRules _rules = new();

    public static IEnumerable<string[]> AllResults()
    {
        foreach (var a in Names)
        {
            foreach (var b in Names)
            {
                foreach (var c in Names)
                {
                    yield return [a, b, c];
                }
            }
        }
    }

    [Fact]
    public void Every_gate_on_every_result_returns_what_the_page_says_in_basis_points_of_the_stake()
    {
        var seen = 0;
        foreach (var dice in AllResults())
        {
            var returns = _rules.Returns(string.Join('-', dice));
            Assert.NotNull(returns);
            Assert.Equal(6, returns.Count);
            for (var gate = (short)1; gate <= 6; gate++)
            {
                var shown = dice.Count(name => name == Names[gate - 1]);
                Assert.Equal(shown switch { 0 => 0, 1 => 20_000, 2 => 30_000, _ => 40_000 }, returns[gate]);
                seen++;
            }
        }

        Assert.Equal(216 * 6, seen);
    }

    [Fact]
    public void Each_gate_returns_199_stakes_over_the_216_results_a_return_to_player_of_199_over_216()
    {
        for (var gate = (short)1; gate <= 6; gate++)
        {
            Assert.Equal(1_990_000L, AllResults().Sum(dice => (long)_rules.Returns(string.Join('-', dice))![gate]));
        }
    }

    [Theory]
    [InlineData("gourd-gourd-chicken", 0, 30_000, 20_000, 0, 0, 0)]
    [InlineData("gourd-fish-deer", 20_000, 20_000, 0, 20_000, 0, 0)]
    [InlineData("crab-deer-chicken", 20_000, 0, 20_000, 0, 20_000, 0)]
    [InlineData("shrimp-shrimp-shrimp", 0, 0, 0, 0, 0, 40_000)]
    public void The_results_measured_on_prod_read_as_their_dice(string raw, int deer, int gourd, int chicken, int fish, int crab, int shrimp)
    {
        var returns = _rules.Returns(raw)!;
        Assert.Equal(new[] { deer, gourd, chicken, fish, crab, shrimp }, Enumerable.Range(1, 6).Select(gate => returns[(short)gate]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("chicken")]
    [InlineData("chicken-crab")]
    [InlineData("chicken-crab-gourd-deer")]
    [InlineData("Chicken-crab-gourd")]
    [InlineData("CHICKEN-CRAB-GOURD")]
    [InlineData(" chicken-crab-gourd")]
    [InlineData("chicken-crab-gourd ")]
    [InlineData("chicken-crab-gourd\n")]
    [InlineData("chicken - crab - gourd")]
    [InlineData("chicken--crab")]
    [InlineData("chicken-crab-")]
    [InlineData("-chicken-crab")]
    [InlineData("chicken,crab,gourd")]
    [InlineData("chicken_crab_gourd")]
    [InlineData("[\"chicken\",\"crab\",\"gourd\"]")]
    [InlineData("rooster-crab-gourd")]
    [InlineData("gà-cua-bầu")]
    [InlineData("1-2-3")]
    [InlineData("chicken-crab-gourd|crab:3=10")]
    public void Anything_but_three_wire_names_is_not_a_result(string raw)
    {
        Assert.Null(_rules.Returns(raw));
        Assert.Null(BauCuaLiveAnimals.DiceOf(raw));
    }

    [Fact]
    public void A_result_far_longer_than_any_the_dealer_gives_is_not_read()
    {
        Assert.Null(_rules.Returns(string.Join('-', Enumerable.Repeat("chicken", 3)) + new string('x', 1_000)));
        Assert.NotNull(_rules.Returns("chicken-chicken-chicken"));
        Assert.Equal(BauCuaLiveAnimals.MostResultLength, "chicken-chicken-chicken".Length);
    }

    [Fact]
    public void The_gates_are_one_to_six_in_the_animals_order_none_exclusive_and_no_rake()
    {
        Assert.Equal(323, _rules.GameId);
        Assert.Equal(GateIds, _rules.Gates);
        Assert.Empty(_rules.ExclusiveGates);
        Assert.Equal(0, _rules.RakeBp);
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal((short)(i + 1), BauCuaLiveAnimals.GateOf((Animal)i));
            Assert.True(BauCuaLiveAnimals.TryAnimal(Names[i], out var animal));
            Assert.Equal((Animal)i, animal);
            Assert.Equal(Names[i], BauCuaLiveAnimals.NameOf((Animal)i));
            Assert.True(BauCuaLiveAnimals.TryAnimalOfGate((short)(i + 1), out var ofGate));
            Assert.Equal((Animal)i, ofGate);
        }

        Assert.Equal("chicken", BauCuaLiveAnimals.NameOf(Animal.Rooster));
        Assert.False(BauCuaLiveAnimals.TryAnimalOfGate(0, out _));
        Assert.False(BauCuaLiveAnimals.TryAnimalOfGate(7, out _));
        Assert.False(BauCuaLiveAnimals.TryAnimal("Deer", out _));
        Assert.False(BauCuaLiveAnimals.TryAnimal(null, out _));
    }

    [Fact]
    public void The_limits_are_the_owners_and_can_be_played_under()
    {
        Assert.Equal(new LiveStakeLimits(10_000, 10_000, 500_000_000, 3_000_000_000), _rules.Limits);
        Assert.True(_rules.Limits.AreSound);
    }

    [Fact]
    public void A_round_settles_on_these_rules_to_the_coin()
    {
        // Two players on "chicken-chicken-crab": Gà twice ⇒ 3×, Cua once ⇒ 2×, the rest lose.
        LiveStake[] stakes =
        [
            new(1, BauCuaLiveAnimals.GateOf(Animal.Rooster), 10_000),
            new(1, BauCuaLiveAnimals.GateOf(Animal.Crab), 20_000),
            new(1, BauCuaLiveAnimals.GateOf(Animal.Deer), 50_000),
            new(2, BauCuaLiveAnimals.GateOf(Animal.Shrimp), 500_000_000),
        ];

        var settled = LiveSettlement.Settle(_rules, "chicken-chicken-crab", stakes)!;

        Assert.Equal(new LivePlayerResult(1, 80_000, 70_000, 0), settled.Players.Single(p => p.PlayerId == 1));
        Assert.Equal(new LivePlayerResult(2, 500_000_000, 0, 0), settled.Players.Single(p => p.PlayerId == 2));
        Assert.Equal(500_080_000 - 70_000, settled.HouseNet);
    }

    [Fact]
    public void The_history_says_the_animals_as_the_page_does()
    {
        Assert.Equal(Words, Enumerable.Range(1, 6).Select(gate => _rules.GateWords((short)gate)));
        Assert.Equal("Cửa 9", _rules.GateWords(9));
        Assert.Equal("Bầu,Bầu,Gà", _rules.ResultWords("gourd-gourd-chicken"));
        Assert.Equal("Gourd-x", _rules.ResultWords("Gourd-x"));
    }
}
