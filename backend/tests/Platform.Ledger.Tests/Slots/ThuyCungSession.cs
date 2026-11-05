using Games.Slots.ThuyCung;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// A session of Thủy Cung played through the real stores (docs/THIET-KE-SLOT-LON.md §16, C7), every shape the reconciliation and
/// the compaction read of it: a paid spin opening a treasure round; four clams on ten lines; three of the five free spins they
/// award - a treasure round, a pop, nothing - leaving two.
/// </summary>
/// <param name="Treasure">The paid spin of three bottles: its treasure round paid.</param>
/// <param name="FreeTreasure">The first free spin: three bottles again, the house betting for it.</param>
/// <param name="FreePop">The second free spin: five tridents, the pool popped.</param>
/// <param name="Middle">The third free spin: nothing won, two free spins left after it.</param>
internal sealed record ThuyCungSession(SlotWorld World, TestPlayer Player, long Treasure, long FreeTreasure, long FreePop, long Middle)
{
    public const short Game = ThuyCungMachine.Gid;

    private static readonly int[] EveryLine = [.. Enumerable.Range(0, 20)];
    private static readonly int[] TenLines = [.. Enumerable.Range(0, 10)];

    // Grids as a spin's sbs, the bottom row first; the bottom and top rows run on no line.
    private static readonly short[] Bottles = [2, 3, 4, 2, 3, 0, 0, 0, 4, 2, 2, 3, 4, 2, 3];
    private static readonly short[] FourClams = [2, 3, 4, 2, 3, 6, 6, 6, 6, 2, 2, 3, 4, 2, 3];
    private static readonly short[] Tridents = [2, 3, 4, 2, 3, 1, 1, 1, 1, 1, 2, 3, 4, 2, 3];
    private static readonly short[] Blank = [2, 3, 4, 2, 3, 4, 2, 3, 4, 2, 2, 3, 4, 2, 3];

    public static async Task<ThuyCungSession> PlayAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        var world = await SlotWorld.CreateAsync(db, cancellationToken);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, open: true, "the tests", "open for the tests", cancellationToken));
        var player = await world.Players.PlayerAsync(10_000_000, cancellationToken);

        var treasure = await SpinAsync(world, player, Bottles, EveryLine, cancellationToken);
        Assert.True(treasure is { Free: false, BonusWon: > 0 });
        var clams = await SpinAsync(world, player, FourClams, TenLines, cancellationToken);
        Assert.True(clams is { Free: false, FreeSpinsWon: 5, FreeSpinsLeft: 5 });

        // The free spins play the ten lines that won them; line 0 is among them.
        var freeTreasure = await SpinAsync(world, player, Bottles, EveryLine, cancellationToken);
        Assert.True(freeTreasure is { Free: true, FreeSpinsLeft: 4, BonusWon: > 0 });
        var freePop = await SpinAsync(world, player, Tridents, EveryLine, cancellationToken);
        Assert.True(freePop is { Free: true, FreeSpinsLeft: 3, JackpotWon: > 0 });
        var middle = await SpinAsync(world, player, Blank, EveryLine, cancellationToken);
        Assert.True(middle is { Free: true, FreeSpinsLeft: 2, Paid: 0 });

        return new ThuyCungSession(world, player, treasure.SpinId, freeTreasure.SpinId, freePop.SpinId, middle.SpinId);
    }

    private static async Task<SlotSpinTaken> SpinAsync(SlotWorld world, TestPlayer player, short[] symbols, int[] lines, CancellationToken cancellationToken)
    {
        await world.OrderAsync(player, Game, symbols, cancellationToken);
        return (await world.SpinAsync(player, Game, 100, lines, cancellationToken)).Taken!;
    }
}
