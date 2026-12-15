using Games.Slots;
using Games.Slots.ThanTai.Classic;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// A session of Than Tai played through the real stores (docs/THIET-KE-SLOT-LON.md §5), every shape the reconciliation and the
/// compaction read: a paid win gambled twice and stopped; three scatters on ten lines; three free spins - a bonus round, nothing,
/// then a win gambled and lost; a win at another stake gambled once and left playing.
/// </summary>
/// <param name="Bonus">The first free spin: its bonus round paid.</param>
/// <param name="Middle">The second free spin: nothing won, one free spin left after it.</param>
/// <param name="Collected">The gamble won twice and stopped by the player.</param>
/// <param name="Lost">The gamble of the last free spin's win, lost at its first pick.</param>
/// <param name="Playing">The gamble of the win at stake 1,000, won once and playing.</param>
internal sealed record BigSlotSession(SlotWorld World, SlotGambleStore Gambles, TestPlayer Player, long Bonus, long Middle, long Collected, long Lost, long Playing)
{
    public const short Game = ThanTaiClassicMachine.Gid;

    private static readonly int[] EveryLine = [.. Enumerable.Range(0, 25)];
    private static readonly int[] TenLines = [.. Enumerable.Range(0, 10)];

    /// <summary>Grids as a spin's <c>sbs</c>: bottom row, middle row, top row. Five aces on line 0, the middle row.</summary>
    private static readonly short[] Aces = [7, 6, 8, 8, 8, 5, 5, 5, 5, 5, 7, 6, 8, 8, 8];

    private static readonly short[] Blank = [7, 6, 8, 8, 8, 7, 6, 8, 8, 8, 7, 6, 8, 8, 8];
    private static readonly short[] Scatters = [7, 6, 8, 9, 8, 7, 6, 8, 8, 8, 7, 6, 9, 8, 9];
    private static readonly short[] Cats = [7, 6, 8, 10, 8, 7, 6, 8, 8, 8, 7, 6, 10, 8, 10];

    public static async Task<BigSlotSession> PlayAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        var world = await SlotWorld.CreateAsync(db, cancellationToken);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, open: true, "the tests", "open for the tests", cancellationToken));
        var draws = new Draws();
        var gambles = new SlotGambleStore(db.App, db.Ledger, TimeProvider.System, draws, SlotWorld.SignUpClosed, TimeSpan.Zero);
        var player = await world.Players.PlayerAsync(10_000_000, cancellationToken);

        await SpinAsync(world, player, Aces, 100, EveryLine, cancellationToken);
        var collected = (await PickAsync(gambles, player, cancellationToken)).GambleId;
        Assert.True((await PickAsync(gambles, player, cancellationToken)).Won);
        Assert.Equal(58_806L, await gambles.CollectAsync(player.Id, Game, SlotGambleCollector.Player, cancellationToken));

        await SpinAsync(world, player, Scatters, 100, TenLines, cancellationToken);
        var bonus = await SpinAsync(world, player, Cats, 100, EveryLine, cancellationToken);
        Assert.True(bonus is { Free: true, FreeSpinsLeft: 2, BonusWon: > 0 });
        var middle = await SpinAsync(world, player, Blank, 100, EveryLine, cancellationToken);
        Assert.True(middle is { Free: true, FreeSpinsLeft: 1 });
        var last = await SpinAsync(world, player, Aces, 100, EveryLine, cancellationToken);
        Assert.True(last is { Free: true, FreeSpinsLeft: 0, Paid: 15_000 });
        draws.Lose();
        var lost = await PickAsync(gambles, player, cancellationToken);
        Assert.False(lost.Won);

        await SpinAsync(world, player, Aces, 1_000, EveryLine, cancellationToken);
        var playing = await PickAsync(gambles, player, cancellationToken);
        Assert.Equal(297_000, playing.Credit);

        return new BigSlotSession(world, gambles, player, bonus.SpinId, middle.SpinId, collected, lost.GambleId, playing.GambleId);
    }

    private static async Task<SlotSpinTaken> SpinAsync(SlotWorld world, TestPlayer player, short[] symbols, long stake, int[] lines, CancellationToken cancellationToken)
    {
        await world.OrderAsync(player, Game, symbols, cancellationToken);
        return (await world.SpinAsync(player, Game, stake, lines, cancellationToken)).Taken!;
    }

    private static async Task<SlotGamblePicked> PickAsync(SlotGambleStore gambles, TestPlayer player, CancellationToken cancellationToken) =>
        (await gambles.PickAsync(new SlotGambleOrder(await gambles.NextGambleIdAsync(cancellationToken), player.Id, player.LoginId, Game), cancellationToken)).Picked!;

    /// <summary>The picks' draws: a win unless a loss was asked for.</summary>
    private sealed class Draws : IRandomSource
    {
        private readonly Queue<int> _draws = new();

        public void Lose() => _draws.Enqueue(1);

        public int NextBelow(int exclusiveMax) => _draws.TryDequeue(out var draw) ? draw % exclusiveMax : 0;
    }
}
