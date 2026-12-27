namespace Games.RussianRoulette.Tests;

/// <summary>
/// The round's shape as the client plays it out (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §1): the starter fires the odd chambers,
/// whoever fires the live one loses, and so only twelve of the twenty-four triples can happen.
/// </summary>
public sealed class OutcomeTests
{
    [Fact]
    public void The_winner_is_the_starter_exactly_when_the_live_chamber_is_even()
    {
        foreach (var starter in Entries.Colours)
        {
            for (var chamber = 1; chamber <= Entries.Chambers; chamber++)
            {
                var outcome = Outcome.Of(starter, chamber);

                Assert.Equal(chamber % 2 == 0, outcome.Winner == outcome.Starter);
                Assert.Equal(chamber % 2 == 1 ? starter : Entries.OtherColour(starter), outcome.Loser);
            }
        }
    }

    [Fact]
    public void There_are_twelve_outcomes_and_no_two_are_the_same()
    {
        Assert.Equal(12, Outcome.Count);
        Assert.Equal(Outcome.Count, Outcome.All.Count);
        Assert.Equal(Outcome.Count, Outcome.All.Distinct().Count());
        Assert.Equal(
            Outcome.Count,
            Outcome.All.Select(outcome => (outcome.Starter, outcome.Winner, outcome.Chamber)).Distinct().Count());
    }

    [Theory]
    [InlineData(Entries.Green, 1, Entries.Red)]
    [InlineData(Entries.Green, 2, Entries.Green)]
    [InlineData(Entries.Red, 5, Entries.Green)]
    [InlineData(Entries.Red, 6, Entries.Red)]
    public void The_wire_triple_is_starter_winner_chamber(int starter, int chamber, int winner)
    {
        var outcome = Outcome.Of(starter, chamber);

        Assert.Equal([starter, winner, chamber], outcome.Wire);
        Assert.Equal(outcome, Outcome.OfWire(outcome.Wire));
    }

    [Fact]
    public void A_triple_that_breaks_the_invariant_is_refused_rather_than_read()
    {
        // Chamber 1 is the starter's own shot, so green cannot start and survive it.
        Assert.Throws<ArgumentOutOfRangeException>(() => Outcome.OfWire([Entries.Green, Entries.Green, 1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Outcome.OfWire([Entries.Red, Entries.Green, 4]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Outcome.OfWire([Entries.Green, 99, 2]));
        Assert.Throws<ArgumentException>(() => Outcome.OfWire([Entries.Green, Entries.Red]));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(10, 0)]
    [InlineData(10, 7)]
    [InlineData(12, 3)]
    public void A_starter_or_a_chamber_outside_the_game_is_refused(int starter, int chamber)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Outcome.Of(starter, chamber));
    }

    [Fact]
    public void Exactly_two_of_the_eight_gates_win_a_round_the_surviving_colour_and_the_live_chamber()
    {
        foreach (var outcome in Outcome.All)
        {
            // Entries.All lists the colours first, so the surviving gunman comes before the chamber.
            var winners = Entries.All.Where(outcome.Wins).ToList();

            Assert.Equal(new[] { outcome.Winner, outcome.Chamber }, winners);
        }
    }

    [Fact]
    public void The_jackpot_symbol_is_the_winning_colour_and_chamber_green_first()
    {
        // jp_green_1..6 are 1..6, jp_red_1..6 are 7..12 (T662/RRJackpotHistoryItem.ts:32-34).
        Assert.Equal(3, Outcome.Of(Entries.Red, 3).JackpotSymbol);
        Assert.Equal(9, Outcome.Of(Entries.Green, 3).JackpotSymbol);
        Assert.Equal(1, Outcome.Of(Entries.Red, 1).JackpotSymbol);
        Assert.Equal(12, Outcome.Of(Entries.Red, 6).JackpotSymbol);

        // The twelve outcomes show the twelve pictures, one each.
        Assert.Equal(
            Enumerable.Range(1, JackpotReels.Symbols),
            Outcome.All.Select(outcome => outcome.JackpotSymbol).OrderBy(symbol => symbol));
    }

    [Fact]
    public void A_gate_index_is_the_two_colours_then_the_six_chambers()
    {
        Assert.Equal([Entries.Green, Entries.Red, 1, 2, 3, 4, 5, 6], Entries.All);
        Assert.Equal(Enumerable.Range(0, Entries.All.Count), Entries.All.Select(Entries.IndexOf));
        Assert.Throws<ArgumentOutOfRangeException>(() => Entries.IndexOf(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Entries.IndexOf(7));
        Assert.Throws<ArgumentOutOfRangeException>(() => Entries.IndexOf(12));
    }
}
