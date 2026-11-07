using System.Security.Cryptography;
using Games.Slots;
using Games.Slots.HaiTac;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// A session of Hải Tặc played through the real stores (docs/THIET-KE-SLOT-LON.md §18, E7), every shape the reconciliation and the compaction
/// read of it: a paid spin opening the treasure hunt; five Free symbols opening a chain at ×2; three of its eight free spins - a Wild sticking
/// reel 2, nothing new, a Wild sticking reel 3 and four coins on every line - leaving five; a pop at another stake. Paid spins are laid by an
/// operator's order; the free spins, which take none, by the draws themselves.
/// </summary>
/// <param name="Hunt">The paid spin of three Bonus symbols: its treasure hunt paid.</param>
/// <param name="Opened">The paid spin of five Free symbols: the chain of 8 at ×2.</param>
/// <param name="FreeFirst">The first free spin: reel 2 stuck, nothing paid.</param>
/// <param name="FreeSecond">The second: reel 2 still stuck, nothing paid.</param>
/// <param name="FreeThird">The third: reel 3 stuck too, four coins on every line at ×2 - 4,000,000; five free spins left after it.</param>
/// <param name="Pop">The pop at 10,000: the pool's seed and its 1%, Jackpot · Jackpot on two lines.</param>
internal sealed record HaiTacSession(SlotWorld World, TestPlayer Player, long Hunt, long Opened, long FreeFirst, long FreeSecond, long FreeThird, long Pop)
{
    public const short Game = HaiTacMachine.Gid;

    private static readonly int[] EveryLine = [.. Enumerable.Range(0, HaiTacMachine.LineCount)];

    // Paid grids as sbs, the bottom row first (codes 1 Jackpot · 6 10 · 7 9 · 8 8 · 9 Free · 10 Bonus); Nines and Tens run on no line.
    private static readonly short[] Flasks = [10, 6, 10, 6, 10, 6, 8, 7, 8, 6, 7, 6, 7, 6, 7];
    private static readonly short[] FiveFree = [9, 6, 9, 6, 9, 6, 8, 7, 8, 6, 9, 6, 7, 6, 9];
    private static readonly short[] Jackpots = [7, 6, 7, 6, 7, 1, 1, 1, 1, 1, 7, 6, 7, 6, 7];

    // Free spins as laid (codes 0 Wild · 4 book · 6 coin · 7 pouch): coin · pouch · book · coin · pouch on every row.
    private static readonly short[] WildOnReelTwo = [6, 0, 4, 6, 7, 6, 7, 4, 6, 7, 6, 7, 4, 6, 7];
    private static readonly short[] Plain = [6, 7, 4, 6, 7, 6, 7, 4, 6, 7, 6, 7, 4, 6, 7];
    private static readonly short[] WildOnReelThree = [6, 7, 4, 6, 7, 6, 7, 0, 6, 7, 6, 7, 4, 6, 7];

    public static async Task<HaiTacSession> PlayAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        var world = await SlotWorld.CreateAsync(db, cancellationToken);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, open: true, "the tests", "open for the tests", cancellationToken));
        var draws = new LaidThenDrawn();
        var store = new SlotSpinStore(db.App, db.Ledger, TimeProvider.System, draws, SlotWorld.SignUpClosed);
        var player = await world.Players.PlayerAsync(10_000_000, cancellationToken);

        var hunt = await PaidAsync(world, store, player, Flasks, 1_000, cancellationToken);
        Assert.True(hunt is { Free: false, BonusWon: > 0 });
        var opened = await PaidAsync(world, store, player, FiveFree, 1_000, cancellationToken);
        Assert.True(opened is { Free: false, FreeSpinsWon: HaiTacMachine.ChainSpins });

        var first = await FreeAsync(world, store, draws, player, WildOnReelTwo, cancellationToken);
        Assert.True(first is { Free: true, FreeSpinsLeft: 7, Paid: 0 });
        var second = await FreeAsync(world, store, draws, player, Plain, cancellationToken);
        Assert.True(second is { Free: true, FreeSpinsLeft: 6, Paid: 0 });
        var third = await FreeAsync(world, store, draws, player, WildOnReelThree, cancellationToken);
        Assert.True(third is { Free: true, FreeSpinsLeft: 5, Paid: 4_000_000 });

        var pop = await PaidAsync(world, store, player, Jackpots, 10_000, cancellationToken);
        Assert.True(pop is { Free: false, JackpotWon: > 0 });

        return new HaiTacSession(world, player, hunt.SpinId, opened.SpinId, first.SpinId, second.SpinId, third.SpinId, pop.SpinId);
    }

    private static async Task<SlotSpinTaken> PaidAsync(SlotWorld world, SlotSpinStore store, TestPlayer player, short[] symbols, long stake, CancellationToken cancellationToken)
    {
        await world.OrderAsync(player, Game, symbols, cancellationToken);
        return (await store.SpinAsync(await world.SpinOrderAsync(player, Game, stake, EveryLine, cancellationToken), cancellationToken)).Taken!;
    }

    private static async Task<SlotSpinTaken> FreeAsync(SlotWorld world, SlotSpinStore store, LaidThenDrawn draws, TestPlayer player, short[] laid, CancellationToken cancellationToken)
    {
        draws.Lay(HaiTacMachine.FreeReels, laid);
        return (await store.SpinAsync(await world.SpinOrderAsync(player, Game, 1_000, EveryLine, cancellationToken), cancellationToken)).Taken!;
    }

    /// <summary>The draws of laid grids, cell by cell as LineGrid.Draw takes them; every other draw (a treasure hunt's) the system's own.</summary>
    private sealed class LaidThenDrawn : IRandomSource
    {
        private readonly Queue<int> _laid = new();

        public void Lay(IReadOnlyList<WeightedSymbols> reels, short[] grid)
        {
            for (var at = 0; at < grid.Length; at++)
            {
                var index = 0;
                foreach (var (symbol, weight) in reels[at % 5].Weights)
                {
                    if (symbol == grid[at])
                    {
                        break;
                    }

                    index += weight;
                }

                _laid.Enqueue(index);
            }
        }

        public int NextBelow(int exclusiveMax) => _laid.TryDequeue(out var draw) ? draw : RandomNumberGenerator.GetInt32(exclusiveMax);
    }
}
