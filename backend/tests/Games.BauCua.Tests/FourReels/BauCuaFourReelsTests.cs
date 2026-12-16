using Games.BauCua.FourReels;

namespace Games.BauCua.Tests.FourReels;

/// <summary>
/// The four mini-slot cells of 2012 (docs/cong/go88/HOP-DONG-BAU-CUA.md §9.2, the lead's conditions 3 and 4): drawn in order from the
/// round's source, drawn again whole while all four show one animal — only a pop lays four alike —, and a pop's cells its animal four
/// times.
/// </summary>
public sealed class BauCuaFourReelsTests
{
    [Fact]
    public void Draw_reads_four_cells_in_order_from_the_source()
    {
        var source = new ScriptedSource(1, 4, 5, 3);
        var reels = BauCuaFourReels.Draw(source);

        Assert.Equal([Animal.Gourd, Animal.Crab, Animal.Shrimp, Animal.Fish], reels.Animals);
        Assert.Equal([6, 6, 6, 6], source.AskedFor);
        Assert.False(reels.AllAlike);
    }

    [Fact]
    public void Four_alike_at_the_first_draw_are_drawn_again_whole()
    {
        // The first four are all Cua: never a round's cells unless it popped. The second four are taken as they come.
        var source = new ScriptedSource(4, 4, 4, 4, 0, 0, 0, 2);
        var reels = BauCuaFourReels.Draw(source);

        Assert.Equal([Animal.Deer, Animal.Deer, Animal.Deer, Animal.Rooster], reels.Animals);
        Assert.Equal(8, source.AskedFor.Count);
    }

    [Fact]
    public void Draws_again_as_long_as_the_four_come_alike()
    {
        var source = new ScriptedSource(0, 0, 0, 0, 5, 5, 5, 5, 3, 3, 3, 3, 2, 2, 1, 2);
        Assert.Equal([Animal.Rooster, Animal.Rooster, Animal.Gourd, Animal.Rooster], BauCuaFourReels.Draw(source).Animals);
        Assert.Equal(16, source.AskedFor.Count);
    }

    [Fact]
    public void Three_alike_and_one_other_are_a_round_s_cells()
    {
        var source = new ScriptedSource(2, 2, 2, 5);
        Assert.Equal([Animal.Rooster, Animal.Rooster, Animal.Rooster, Animal.Shrimp], BauCuaFourReels.Draw(source).Animals);
        Assert.Equal(4, source.AskedFor.Count);
    }

    [Fact]
    public void Many_rounds_drawn_by_the_cryptographic_source_never_show_four_alike()
    {
        // Without the draw again, one round in 216 would be four alike: 200,000 rounds would show about 926 of them. Every one of the
        // 1,296 outcomes but the six alike must come, so the draw is no fixed answer.
        var source = new CryptoRandomSource();
        var seen = new HashSet<(Animal, Animal, Animal, Animal)>();
        for (var round = 0; round < 200_000; round++)
        {
            var reels = BauCuaFourReels.Draw(source);
            Assert.False(reels.AllAlike, $"Round {round} drew four alike: {string.Join(", ", reels.Animals)}.");
            seen.Add((reels.First, reels.Second, reels.Third, reels.Fourth));
        }

        Assert.Equal(1_296 - 6, seen.Count);
    }

    [Fact]
    public void A_pop_lays_its_animal_four_times()
    {
        foreach (var animal in Gates.All)
        {
            var popped = BauCuaFourReels.Popped(animal);
            Assert.True(popped.AllAlike);
            Assert.Equal([animal, animal, animal, animal], popped.Animals);
        }
    }

    [Fact]
    public void An_undefined_animal_cannot_be_a_cell()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BauCuaFourReels(Animal.Deer, Animal.Deer, Animal.Deer, (Animal)6));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaFourReels.Popped((Animal)(-1)));
    }

    private sealed class ScriptedSource(params int[] values) : IRandomSource
    {
        private int next;

        public List<int> AskedFor { get; } = [];

        public int NextBelow(int exclusiveMax)
        {
            AskedFor.Add(exclusiveMax);
            return values[next++];
        }
    }
}
