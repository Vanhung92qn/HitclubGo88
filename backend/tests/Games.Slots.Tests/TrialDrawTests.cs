using Games.Slots.Avenger;
using Games.Slots.MiniPoker;

namespace Games.Slots.Tests;

/// <summary>
/// The trial that is there to win (docs/THIET-KE-SLOT-LON.md §19, CT1, approved 2026-11-08): every trial spin of a big slot wins,
/// each bag of spins shows every kind the version has once, no two spins in a row are of one kind, each grid is of its kind by
/// the version's own rules, and the trial's free spins all win too.
/// </summary>
public sealed class TrialDrawTests(ITestOutputHelper output)
{
    private const int Bags = 300;

    public static TheoryData<short> BigSlots => [SlotMachines.ThanTaiWildPopsGid, AvengerMachine.Gid];

    /// <summary>A big slot by its gid: Avenger's rules stand alone, kept as the base of a portal version (docs/KE-HOACH-DON-SUNWIN.md §10).</summary>
    private static ISlotMachine MachineOf(short game) => game == AvengerMachine.Gid ? new AvengerMachine() : SlotMachines.Of(game)!;

    [Theory]
    [MemberData(nameof(BigSlots))]
    public void Every_trial_spin_wins_one_kind_after_another_and_its_free_spins_win_too(short game)
    {
        var machine = MachineOf(game);
        var random = new CryptoRandomSource();
        int[] lines = [.. Enumerable.Range(0, machine.Lines.Count)];
        var stake = machine.Stakes[^1];
        var kinds = TrialDeck.KindsOf(machine);
        var deck = new TrialDeck(machine);
        TrialKind? last = null;
        var freeSpins = 0;

        for (var bag = 0; bag < Bags; bag++)
        {
            var seen = new List<TrialKind>();
            for (var spin = 0; spin < kinds.Length; spin++)
            {
                var kind = deck.Next(random);
                Assert.NotEqual(last, kind);
                last = kind;
                seen.Add(kind);

                var symbols = TrialDraw.Of(machine, kind, random, stake, lines);
                Assert.True(machine.Accepts(symbols));
                var outcome = machine.Evaluate(symbols, stake, lines);
                Assert.True(TrialDraw.Is(kind, outcome, stake), $"{kind}: {string.Join(',', symbols)}");

                // Money on screen, every one: the lines, the pop, or the bonus round drawn until it pays.
                var paid = outcome.Won;
                if (outcome.OpensBonus)
                {
                    var (round, won) = TrialDraw.BonusRound(machine.Bonus!, random, outcome.BonusSymbols, stake, lines.Length);
                    Assert.True(machine.Bonus!.Holds(round, outcome.BonusSymbols));
                    paid += won;
                }

                Assert.True(paid > 0 || outcome.Jackpot, $"{kind} paid nothing");

                // The free spins it awards are spun as the version spins its own, each a win that awards nothing more.
                var state = machine.Chain is null ? ChainState.None : ChainState.Opened(outcome.FreeSpinMultiplier);
                for (var free = 0; free < outcome.FreeSpins; free++)
                {
                    var (freeSymbols, freeOutcome, after) = TrialDraw.Free(machine, state, random, stake, lines);
                    Assert.True(machine.Chain?.AcceptsFree(freeSymbols, state) ?? machine.Accepts(freeSymbols));
                    Assert.True(freeOutcome is { Won: > 0, Jackpot: false, FreeSpins: 0, OpensBonus: false });
                    state = after;
                    freeSpins++;
                }
            }

            Assert.Equal(kinds.Order(), seen.Order());
        }

        // One award a bag at the least.
        Assert.True(freeSpins >= Bags, $"{freeSpins} free spins over {Bags} bags");
        output.WriteLine($"{game}: {Bags} bags of {kinds.Length}, {freeSpins} free spins, every one a win");
    }

    [Fact]
    public void A_version_shows_only_the_kinds_it_has()
    {
        TrialKind[] all = [TrialKind.Jackpot, TrialKind.BigWin, TrialKind.Bonus, TrialKind.FreeSpins, TrialKind.Win];
        foreach (var game in new[] { SlotMachines.ThanTaiWildPopsGid, AvengerMachine.Gid })
        {
            Assert.Equal(all, TrialDeck.KindsOf(MachineOf(game)));
        }

        // A mini slot has neither a bonus round nor free spins.
        Assert.Equal([TrialKind.Jackpot, TrialKind.BigWin, TrialKind.Win], TrialDeck.KindsOf(SlotMachines.Of(MiniPokerMachine.Gid)!));
    }

    [Fact]
    public void A_kind_is_one_feature_and_always_a_win()
    {
        var plain = new SpinOutcome([], 500, false);
        var big = new SpinOutcome([], 100 * 100, false);

        Assert.True(TrialDraw.Is(TrialKind.Win, plain, 100));
        Assert.False(TrialDraw.Is(TrialKind.Win, big, 100));
        Assert.True(TrialDraw.Is(TrialKind.BigWin, big, 100));
        Assert.False(TrialDraw.Is(TrialKind.Win, new SpinOutcome([], 0, false), 100));
        Assert.False(TrialDraw.Is(TrialKind.BigWin, big with { FreeSpins = 3 }, 100));
        Assert.True(TrialDraw.Is(TrialKind.FreeSpins, plain with { FreeSpins = 3 }, 100));
        Assert.False(TrialDraw.Is(TrialKind.FreeSpins, new SpinOutcome([], 0, false) { FreeSpins = 3 }, 100));
        Assert.False(TrialDraw.Is(TrialKind.FreeSpins, plain with { FreeSpins = 3, BonusSymbols = 3 }, 100));
        Assert.True(TrialDraw.Is(TrialKind.Bonus, new SpinOutcome([], 0, false) { BonusSymbols = 3 }, 100));
        Assert.True(TrialDraw.Is(TrialKind.Jackpot, new SpinOutcome([], 0, true), 100));
        Assert.False(TrialDraw.Is(TrialKind.Jackpot, new SpinOutcome([], 0, true) { FreeSpins = 3 }, 100));
    }
}
