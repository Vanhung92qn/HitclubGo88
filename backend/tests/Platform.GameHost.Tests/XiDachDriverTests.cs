using Games.XiDach;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.XiDach;
using Platform.GameHost.Games.XiDach.HoangGia;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.XiDach;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.XiDach;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xì Dách's driver over real PostgreSQL across a deploy (docs/THIET-KE-VONG-DOI-DU-LIEU.md §12): a host of the code before V501 opens rounds
/// their table does not name — under its lease until it gives the lease up, and "Ván mới" with no lease at all, so even after the next driver
/// took it. That driver must find each of them, drive it to its end and open the next. Stepped by hand; the rounds' times moved instead of
/// waited for.
/// </summary>
public sealed class XiDachDriverTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_the_code_before_V501_opened_is_driven_to_its_end_by_the_driver_that_takes_the_lease_and_the_next_opens()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XiDachWorld.CreateAsync(db, Ct);
        var old = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        await world.SeatedAsync(table, Funds, Ct);

        // After the migration, a host of the old code opens a round: its table does not name it.
        var round = await XiDachBeforeV501.OpenAsync(world, old, table, Ct);
        Assert.Null(await XiDachBeforeV501.LatestAsync(db, table));

        // Its drain offers the lease; a driver of this code takes it, and the table names its round before the first look.
        Assert.True(await world.Store.OfferLeaseAsync(old, Ct));
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        var driver = Driver(world, gate, "host-b");
        var lease = await driver.TakeLeaseAsync(Ct);
        Assert.NotNull(lease);
        Assert.Equal(round, await XiDachBeforeV501.LatestAsync(db, table));

        // Its betting over with no stake in it, the driver ends it empty ...
        await world.ShiftAsync(round, TimeSpan.FromMinutes(1), Ct);
        await driver.StepAsync(lease, Ct);
        Assert.Equal(XiDachRoundStatus.Empty, (await world.RoundAsync(round, Ct)).Status);

        // ... and, its end over, opens the table's next round and names it.
        await world.ShiftAsync(round, TimeSpan.FromMinutes(1), Ct);
        await driver.StepAsync(lease, Ct);
        var next = await NewestAsync(db, table);
        Assert.True(next > round);
        Assert.Equal(XiDachRoundStatus.Betting, (await world.RoundAsync(next, Ct)).Status);
        Assert.Equal(next, await XiDachBeforeV501.LatestAsync(db, table));
    }

    [Fact]
    public async Task A_solo_round_the_code_before_V501_opened_after_the_driver_took_the_lease_is_driven_to_its_end_and_the_next_opens()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XiDachWorld.CreateAsync(db, Ct);
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        var driver = Driver(world, gate, "host-b");
        var lease = await driver.TakeLeaseAsync(Ct);
        Assert.NotNull(lease);
        var (player, solo) = await world.SoloAsync(Funds, Ct);

        // "Ván mới" on a host of the old code asks no lease: after the driver took it and the tables caught up, its round is still unnamed.
        var round = await XiDachBeforeV501.OpenNextSoloAsync(world, solo, player.Id, Ct);
        Assert.Null(await XiDachBeforeV501.LatestAsync(db, solo));

        // The driver finds it all the same: its betting over with no stake in it, it ends empty ...
        await world.ShiftAsync(round, TimeSpan.FromMinutes(1), Ct);
        await driver.StepAsync(lease, Ct);
        Assert.Equal(XiDachRoundStatus.Empty, (await world.RoundAsync(round, Ct)).Status);

        // ... and, its end over, the owner's next round opens, named by its table.
        await world.ShiftAsync(round, TimeSpan.FromMinutes(1), Ct);
        await driver.StepAsync(lease, Ct);
        var next = await NewestAsync(db, solo);
        Assert.True(next > round);
        Assert.Equal(next, await XiDachBeforeV501.LatestAsync(db, solo));
    }

    private static XiDachDriver Driver(XiDachWorld world, DatabaseGate gate, string host)
    {
        var time = new FakeTimeProvider();
        var narrator = new XiDachHoangGiaNarrator(
            world.Store,
            new XiDachBotChatter(XiDachBotOptions.Off, XiDachVariants.HoangGiaGameId, time, NullLogger<XiDachBotChatter>.Instance),
            world.Db.Ledger,
            new DatabaseWork(world.Db.Ledger, time, gate),
            new Cc30Clock(time),
            time,
            NullLogger<XiDachHoangGiaNarrator>.Instance);
        return new XiDachDriver(world.Store, new ScriptedDeck(), narrator, time, NullLogger.Instance, host, LeaseTiming.Production);
    }

    private static Task<long> NewestAsync(TestDatabase db, long tableId) =>
        db.ScalarAsync<long>($"SELECT max(id) FROM game.xidach_round WHERE table_id = {tableId}");
}
