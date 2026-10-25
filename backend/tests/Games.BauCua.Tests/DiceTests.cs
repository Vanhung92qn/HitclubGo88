namespace Games.BauCua.Tests;

public sealed class DiceTests
{
    [Fact]
    public void CountOf_counts_matching_dice()
    {
        var dice = new Dice(Animal.Shrimp, Animal.Shrimp, Animal.Fish);
        Assert.Equal(2, dice.CountOf(Animal.Shrimp));
        Assert.Equal(1, dice.CountOf(Animal.Fish));
        Assert.Equal(0, dice.CountOf(Animal.Deer));
    }

    [Fact]
    public void IsTriple_is_true_only_when_all_three_match()
    {
        Assert.True(new Dice(Animal.Gourd, Animal.Gourd, Animal.Gourd).IsTriple);
        Assert.False(new Dice(Animal.Gourd, Animal.Gourd, Animal.Crab).IsTriple);
    }

    [Fact]
    public void An_undefined_animal_cannot_be_a_die()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Dice((Animal)6, Animal.Deer, Animal.Deer));
    }

    [Fact]
    public void CountOf_rejects_an_undefined_animal()
    {
        var dice = new Dice(Animal.Deer, Animal.Gourd, Animal.Rooster);
        Assert.Throws<ArgumentOutOfRangeException>(() => dice.CountOf((Animal)6));
    }

    [Fact]
    public void Roll_reads_three_faces_in_order_from_the_source()
    {
        var source = new ScriptedSource(2, 0, 5);
        var dice = Dice.Roll(source);

        Assert.Equal(Animal.Rooster, dice.First);
        Assert.Equal(Animal.Deer, dice.Second);
        Assert.Equal(Animal.Shrimp, dice.Third);
        Assert.Equal([6, 6, 6], source.AskedFor);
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
