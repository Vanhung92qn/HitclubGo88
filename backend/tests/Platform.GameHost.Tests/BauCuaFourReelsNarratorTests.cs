using Games.BauCua;
using Platform.GameHost.Games.BauCua.FourReels;
using Platform.Infrastructure.Games.BauCua;
using Platform.Protocol.BauCua;

namespace Platform.GameHost.Tests;

/// <summary>
/// What 2012's room shows of the rounds before when its narrator follows a round (docs/cong/go88/HOP-DONG-BAU-CUA.md §4, §13): the
/// history reads a round from its reveal, the client learns it from its 1407 — so a round still locked, as a host that starts in its
/// lock finds it, is shown neither in <c>tr</c> nor in <c>jSRs</c>.
/// </summary>
public sealed class BauCuaFourReelsNarratorTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 16, 5, 0, 0, TimeSpan.Zero);

    // The history past the reveal, newest first: round 12 locked — its dice and its four crabs drawn —, 11 and 10 finished.
    private static readonly BauCuaResultRecord[] NewestFirst =
    [
        new(12, At, new Dice(Animal.Crab, Animal.Crab, Animal.Crab), new BauCuaReels(Animal.Crab, Animal.Crab, Animal.Crab, Animal.Crab)),
        new(11, At, new Dice(Animal.Gourd, Animal.Deer, Animal.Fish), new BauCuaReels(Animal.Fish, Animal.Gourd, Animal.Crab, Animal.Deer)),
        new(10, At, new Dice(Animal.Shrimp, Animal.Shrimp, Animal.Rooster), new BauCuaReels(Animal.Deer, Animal.Deer, Animal.Rooster, Animal.Shrimp)),
    ];

    [Fact]
    public void A_round_in_its_lock_shows_neither_its_dice_nor_its_cells_until_it_is_settled()
    {
        var locked = BauCuaFourReelsNarrator.Shown(NewestFirst, roundGn: 12, settled: false);
        Assert.Equal(new[] { new BauCuaDice(5, 5, 2), new BauCuaDice(1, 0, 3) }, locked.Results.ToArray());
        Assert.Equal([3, 1, 4, 0], locked.Cells!);

        var settled = BauCuaFourReelsNarrator.Shown(NewestFirst, roundGn: 12, settled: true);
        Assert.Equal(new[] { new BauCuaDice(5, 5, 2), new BauCuaDice(1, 0, 3), new BauCuaDice(4, 4, 4) }, settled.Results.ToArray());
        Assert.Equal([4, 4, 4, 4], settled.Cells!);

        // The round after it, just opened: every round before is finished.
        Assert.Equal(3, BauCuaFourReelsNarrator.Shown(NewestFirst, roundGn: 13, settled: false).Results.Length);
    }

    [Fact]
    public void The_soi_cau_holds_the_newest_31_oldest_first_and_nothing_before_the_first_round()
    {
        BauCuaResultRecord[] many =
        [
            .. Enumerable.Range(1, 32).Reverse().Select(gn => new BauCuaResultRecord(
                gn, At, new Dice((Animal)(gn % 6), Animal.Deer, Animal.Deer), new BauCuaReels(Animal.Deer, Animal.Gourd, Animal.Rooster, Animal.Fish))),
        ];

        var shown = BauCuaFourReelsNarrator.Shown(many, roundGn: 33, settled: false);
        Assert.Equal(31, shown.Results.Length);
        Assert.Equal(new BauCuaDice(2 % 6, 0, 0), shown.Results[0]);
        Assert.Equal(new BauCuaDice(32 % 6, 0, 0), shown.Results[^1]);

        var none = BauCuaFourReelsNarrator.Shown([], roundGn: 1, settled: false);
        Assert.Empty(none.Results);
        Assert.Null(none.Cells);
    }
}
