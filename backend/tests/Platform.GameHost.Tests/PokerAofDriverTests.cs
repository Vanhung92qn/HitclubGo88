using Games.Poker.Aof;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Poker.Aof;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Poker;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Poker;

namespace Platform.GameHost.Tests;

/// <summary>
/// Poker AOF's driver over real PostgreSQL across a deploy (docs/THIET-KE-VONG-DOI-DU-LIEU.md §12): a host of the code before V502 deals hands
/// their table does not name, under its lease until it gives the lease up. The driver that takes the lease must find such a hand, drive it to
/// its end and deal the next. Stepped by hand; the hand's times moved instead of waited for.
/// </summary>
public sealed class PokerAofDriverTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_hand_the_code_before_V502_dealt_is_driven_to_its_end_by_the_driver_that_takes_the_lease_and_the_next_is_dealt()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PokerWorld.CreateAsync(db, Ct);
        var table = await world.TableAsync(cancellationToken: Ct);
        var small = await world.SeatedAsync(table, 10_000, 1, Ct);
        await world.SeatedAsync(table, 10_000, 2, Ct);
        var old = await world.LeaseAsync(Ct);

        // After the migration, a host of the old code deals a hand: its table does not name it. The small blind folds.
        var hand = await PokerBeforeV502.DealAsync(world, old, table, 0, "2♣ 7♦", "3♣ 8♦");
        Assert.Null(await PokerBeforeV502.LatestAsync(db, table));
        Assert.True((await world.ActAsync(table, small, PokerWorld.Command(), AofMove.Fold)).IsDone);

        // Its drain offers the lease; a driver of this code takes it, and the table names its hand before the first look.
        Assert.True(await world.Store.OfferLeaseAsync(old, Ct));
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        var driver = Driver(world, gate, "host-b");
        var lease = await driver.TakeLeaseAsync(Ct);
        Assert.NotNull(lease);
        Assert.Equal(hand, await PokerBeforeV502.LatestAsync(db, table));

        // The driver closes that hand and settles it ...
        await driver.StepAsync(lease, Ct);
        await driver.StepAsync(lease, Ct);
        Assert.Equal((short)PokerHandStatus.Settled, await StatusAsync(db, hand));

        // ... and, its end over, deals the next and the table names it.
        await world.ShiftAsync(hand, TimeSpan.FromMinutes(1));
        await driver.StepAsync(lease, Ct);
        await driver.StepAsync(lease, Ct);
        var next = await db.ScalarAsync<long>($"SELECT max(id) FROM game.poker_hand WHERE table_id = {table}");
        Assert.True(next > hand);
        Assert.Equal((short)PokerHandStatus.Acting, await StatusAsync(db, next));
        Assert.Equal(next, await PokerBeforeV502.LatestAsync(db, table));
    }

    private static PokerAofDriver Driver(PokerWorld world, DatabaseGate gate, string host)
    {
        var time = new FakeTimeProvider();
        var narrator = new PokerAofNarrator(world.Store, new DatabaseWork(world.Db.Ledger, time, gate), new Cc30Clock(time), time, NullLogger<PokerAofNarrator>.Instance);
        return new PokerAofDriver(world.Store, new SeededSource(1), narrator, null, time, NullLogger.Instance, host, LeaseTiming.Production);
    }

    private static Task<short> StatusAsync(TestDatabase db, long hand) =>
        db.ScalarAsync<short>($"SELECT status FROM game.poker_hand WHERE id = {hand}");
}
