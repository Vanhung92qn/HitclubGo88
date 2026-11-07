using Games.Chan;
using Platform.Infrastructure.Games.Chan;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Chan;

/// <summary>Whole Chắn rounds for the tests that need some behind them (compaction, reconciliation): each at a table of its own, two fresh players.</summary>
internal static class ChanRounds
{
    /// <summary>Five same pairs, four rank pairs, Nhị Vạn twice: a win as dealt; Chi Chi first, so the drawer deals himself.</summary>
    public static readonly int[] HeavenHand = [24, 24, 9, 9, 10, 10, 12, 12, 14, 14, 1, 17, 2, 18, 5, 21, 15, 23, 0, 0];

    public const long Funds = 1_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Two players seated at the group (hall, Tự do, two seats, the stake), the other ready, the round started by the owner.</summary>
    public static async Task<(TestPlayer Owner, TestPlayer Other, long Table, long Round)> StartedAsync(ChanWorld world, short hallId, long stake, IRandomSource shuffle)
    {
        var group = await world.GroupAsync(hallId, WinRule.Free, 2, stake, Ct);
        var (owner, table) = await world.SeatedAsync(group.Id, Funds, Ct);
        var (other, _) = await world.SeatedAsync(group.Id, Funds, Ct);
        Assert.True((await world.Store.ReadyAsync(other.Id, Ct)).Done);
        var (answer, roundId) = await world.Store.StartAsync(table, owner.Id, shuffle, Ct);
        Assert.True(answer.Done, $"start: {answer}");
        return (owner, other, table, roundId!.Value);
    }

    /// <summary>A win as dealt, declared and called right (Thiên Ù, 4 points), settled: the owner takes 4 × stake from the other, less the rake.</summary>
    public static async Task<(TestPlayer Owner, TestPlayer Other, long Round)> HeavenWinAsync(ChanWorld world, short hallId, long stake)
    {
        var (owner, other, table, roundId) = await StartedAsync(world, hallId, stake, new StackedShuffle(StackedShuffle.TwoSeats(HeavenHand)));
        Assert.Equal(ChanMoveOutcome.Applied, (await world.MoveAsync(table, owner, new Move.ChooseStock(1), cancellationToken: Ct)).Outcome);
        Assert.Equal(ChanMoveOutcome.Applied, (await world.MoveAsync(table, owner, new Move.ChooseFlip(2), cancellationToken: Ct)).Outcome);
        await world.ShiftAsync(roundId, TimeSpan.FromSeconds(6), Ct);
        Assert.Equal((true, false), await world.Store.TickAsync(roundId, Ct));
        Assert.Equal(ChanMoveOutcome.Applied, (await world.MoveAsync(table, owner, new Move.DeclareWin(), cancellationToken: Ct)).Outcome);
        Assert.True((await world.MoveAsync(table, owner, new Move.CallOut(PatternTally.Of((Pattern.HeavenWin, 1))), cancellationToken: Ct)).Ended);
        Assert.True(await world.Store.SettleAsync(roundId, Ct));
        return (owner, other, roundId);
    }

    /// <summary>Nobody plays: the clock plays the round to a draw on the last stock card, settled — every hold back.</summary>
    public static async Task<long> DrawnAsync(ChanWorld world, short hallId, long stake)
    {
        var (_, _, _, roundId) = await StartedAsync(world, hallId, stake, new CryptoRandomSource());
        for (var ticks = 0; ; ticks++)
        {
            Assert.True(ticks < 500, "the clock never ends the round");
            await world.ShiftAsync(roundId, TimeSpan.FromSeconds(13), Ct);
            if ((await world.Store.TickAsync(roundId, Ct)).Ended)
            {
                break;
            }
        }

        Assert.True(await world.Store.SettleAsync(roundId, Ct));
        return roundId;
    }

    /// <summary>A round started and voided: every hold back.</summary>
    public static async Task<long> VoidedAsync(ChanWorld world, short hallId, long stake)
    {
        var (_, _, _, roundId) = await StartedAsync(world, hallId, stake, new CryptoRandomSource());
        Assert.True(await world.Store.VoidAsync(roundId, Ct));
        return roundId;
    }
}
