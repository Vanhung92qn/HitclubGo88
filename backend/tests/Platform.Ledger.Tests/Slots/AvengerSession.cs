using Games.Slots.Avenger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// A session of Avenger played through the real stores (docs/THIET-KE-SLOT-LON.md §17, D7), every shape the reconciliation and the
/// compaction read of it: a paid spin opening the six stones; three free spin symbols anywhere; three of the five free spins they
/// award - the six stones, a pop on covered wild reels, nothing - leaving two.
/// </summary>
/// <param name="Stones">The paid spin of four gauntlets: its round paid.</param>
/// <param name="FreeStones">The first free spin: four gauntlets again, the house betting for it.</param>
/// <param name="FreePop">The second free spin: Jackpot · Wild · Jackpot · Wild · Jackpot, the pool popped.</param>
/// <param name="Middle">The third free spin: nothing won, two free spins left after it.</param>
internal sealed record AvengerSession(SlotWorld World, TestPlayer Player, long Stones, long FreeStones, long FreePop, long Middle)
{
    public const short Game = AvengerMachine.Gid;

    private static readonly int[] EveryLine = [.. Enumerable.Range(0, AvengerMachine.LineCount)];

    // Grids as a spin's sbs, the bottom row first; the rows hold Groot, Ant-Man, Hammer, Groot, Ant-Man, which run on no line.
    private static readonly short[] Gauntlets = [13, 7, 8, 6, 7, 6, 7, 13, 6, 7, 6, 13, 8, 6, 13];
    private static readonly short[] ThreeFree = [14, 7, 8, 6, 7, 6, 7, 14, 6, 7, 6, 7, 8, 6, 14];
    private static readonly short[] Pop = [6, 0, 8, 1, 7, 6, 0, 8, 1, 7, 2, 0, 2, 1, 2];
    private static readonly short[] Blank = [6, 7, 8, 6, 7, 6, 7, 8, 6, 7, 6, 7, 8, 6, 7];

    public static async Task<AvengerSession> PlayAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        var world = await SlotWorld.CreateAsync(db, cancellationToken);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, open: true, "the tests", "open for the tests", cancellationToken));
        var player = await world.Players.PlayerAsync(10_000_000, cancellationToken);

        var stones = await SpinAsync(world, player, Gauntlets, cancellationToken);
        Assert.True(stones is { Free: false, BonusWon: > 0 });
        var frees = await SpinAsync(world, player, ThreeFree, cancellationToken);
        Assert.True(frees is { Free: false, FreeSpinsWon: 5, FreeSpinsLeft: 5 });

        // The free spins play the 20 lines that won them.
        var freeStones = await SpinAsync(world, player, Gauntlets, cancellationToken);
        Assert.True(freeStones is { Free: true, FreeSpinsLeft: 4, BonusWon: > 0 });
        var freePop = await SpinAsync(world, player, Pop, cancellationToken);
        Assert.True(freePop is { Free: true, FreeSpinsLeft: 3, JackpotWon: > 0 });
        var middle = await SpinAsync(world, player, Blank, cancellationToken);
        Assert.True(middle is { Free: true, FreeSpinsLeft: 2, Paid: 0 });

        return new AvengerSession(world, player, stones.SpinId, freeStones.SpinId, freePop.SpinId, middle.SpinId);
    }

    private static async Task<SlotSpinTaken> SpinAsync(SlotWorld world, TestPlayer player, short[] symbols, CancellationToken cancellationToken)
    {
        await world.OrderAsync(player, Game, symbols, cancellationToken);
        return (await world.SpinAsync(player, Game, 100, EveryLine, cancellationToken)).Taken!;
    }
}
