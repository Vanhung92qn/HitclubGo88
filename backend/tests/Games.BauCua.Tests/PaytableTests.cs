namespace Games.BauCua.Tests;

/// <summary>
/// The paytable against the classic "bầu cua tôm cá" odds, over every one of the 216 rolls and every gate. The oracle is
/// written from the odds themselves (a bet on an animal wins 2×/3×/4× on one/two/three matching dice), not from the code
/// under test, and the per-gate sum over all rolls pins the return-to-player of each gate exactly.
/// </summary>
public sealed class PaytableTests
{
    public static IEnumerable<Dice> AllRolls()
    {
        for (var a = 0; a < Gates.Count; a++)
        {
            for (var b = 0; b < Gates.Count; b++)
            {
                for (var c = 0; c < Gates.Count; c++)
                {
                    yield return new Dice((Animal)a, (Animal)b, (Animal)c);
                }
            }
        }
    }

    [Fact]
    public void There_are_six_cubed_rolls()
    {
        Assert.Equal(216, AllRolls().Count());
    }

    [Fact]
    public void Every_gate_on_every_roll_returns_what_the_classic_odds_say()
    {
        var checkedPairs = 0;
        foreach (var dice in AllRolls())
        {
            foreach (var gate in Gates.All)
            {
                Assert.Equal(Oracle(gate, dice), Paytable.ReturnMultiple(gate, dice));
                checkedPairs++;
            }
        }

        Assert.Equal(216 * 6, checkedPairs);
    }

    /// <summary>Σ over the 216 rolls of the return per coin is the same for every gate; RTP = 199 / 216 = 92.13%.</summary>
    [Fact]
    public void Each_gate_returns_199_over_the_216_rolls()
    {
        foreach (var gate in Gates.All)
        {
            Assert.Equal(199, AllRolls().Sum(dice => Paytable.ReturnMultiple(gate, dice)));
        }
    }

    [Fact]
    public void The_three_dice_land_on_exactly_three_gate_matches_each_roll()
    {
        foreach (var dice in AllRolls())
        {
            Assert.Equal(3, Gates.All.Sum(dice.CountOf));
        }
    }

    [Fact]
    public void A_gate_wins_exactly_when_a_die_shows_its_animal()
    {
        foreach (var dice in AllRolls())
        {
            foreach (var gate in Gates.All)
            {
                var wins = Paytable.ReturnMultiple(gate, dice) > 0;
                Assert.Equal(dice.CountOf(gate) > 0, wins);
            }
        }
    }

    [Fact]
    public void Winning_gates_are_exactly_the_animals_the_dice_show()
    {
        foreach (var dice in AllRolls())
        {
            var expected = Gates.All.Where(animal => dice.CountOf(animal) > 0).Select(animal => (int)animal);
            Assert.Equal(expected, Gates.Winning(dice));
        }
    }

    // The classic odds, independent of the code under test.
    private static int Oracle(Animal gate, Dice dice)
    {
        var count = new[] { dice.First, dice.Second, dice.Third }.Count(animal => animal == gate);
        return count switch
        {
            0 => 0,
            1 => 2,
            2 => 3,
            3 => 4,
            _ => throw new InvalidOperationException("Three dice cannot show one animal more than three times."),
        };
    }
}
