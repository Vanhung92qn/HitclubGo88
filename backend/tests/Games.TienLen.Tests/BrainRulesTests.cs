using System.Collections;

namespace Games.TienLen.Tests;

/// <summary>
/// The brains' rules (<see cref="BrainRules"/>) hold LightBombs' values, value for value: its prices, and its rules of every round
/// after a table's opening one. A brain weighs a move under them exactly as under LightBombs' own.
/// </summary>
public sealed class BrainRulesTests
{
    [Fact]
    public void The_brains_price_a_round_exactly_as_the_light_bombs_rules_do()
    {
        Assert.Equal(LightBombsRules.Prices, BrainRules.Prices);
        Assert.Equal(100, BrainRules.Prices.MaximumBillInCards);

        // Every public value of the rules, a list compared item by item: a value added to the rules later is compared too.
        var compared = 0;
        foreach (var property in typeof(TienLenRules).GetProperties())
        {
            var expected = property.GetValue(LightBombsRules.OtherRounds);
            var actual = property.GetValue(BrainRules.PlayedOut);
            if (expected is IEnumerable list)
            {
                Assert.Equal(list.Cast<object>(), ((IEnumerable)actual!).Cast<object>());
            }
            else
            {
                Assert.Equal(expected, actual);
            }

            compared++;
        }

        // A check that looked at nothing proves nothing: instant wins, prices, chained chops, round ending, four pair-straights.
        Assert.True(compared >= 5, $"{compared} values compared");
        Assert.Equal(6, BrainRules.PlayedOut.InstantWins.Length);
    }
}
