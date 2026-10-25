using Games.XocDia;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.XocDia;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.XocDia;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa's round driver over the real store (docs/THIET-KE-XOC-DIA.md §4.6): one lease drives the four rooms — each room's
/// round drawn and opened, closed at its time, settled once the plate is opened, paying what the bets won, and followed by
/// the next once it has ended; no room opens a round while the switch is closed; a room whose step fails holds no other room
/// back; and a drain NEVER voids — with nobody to take the lease it leaves the rounds live, and the next driver finishes them
/// by their own rules (E7). Real time on short schedules, waits with room.
/// </summary>
public sealed class XocDiaTuLinhDriverTests(PostgresFixture fixture)
{
    private const int Even = 2;
    private const int Odd = 5;

    /// <summary>About three seconds a round: 0.3 shaking, 1.5 betting, 0.2 locked, 0.5 revealing, 0.4 finish.</summary>
    private static readonly XocDiaTuLinhOptions Short = Options(TimeSpan.FromMilliseconds(1_500));

    /// <summary>Betting of 3 s: a drain begun at its start falls inside the round's last <see cref="XocDiaTuLinhDriver.HandOverGuard"/>.</summary>
    private static readonly XocDiaTuLinhOptions Guarded = Options(TimeSpan.FromSeconds(3));

    /// <summary>
    /// Betting of 12 s: a drain begun at its start offers the lease and waits out <see cref="XocDiaTuLinhDriver.HandOverWait"/>
    /// before the round's last <see cref="XocDiaTuLinhDriver.HandOverGuard"/> — in them, the drain would close the round itself.
    /// </summary>
    private static readonly XocDiaTuLinhOptions LongBetting = Options(TimeSpan.FromSeconds(12));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_room_plays_its_rounds_under_one_lease_and_a_bet_is_paid_to_the_coin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, Short, "host-a");

        var round = await RoundAsync(world, XocDiaTuLinhRoom.HaiHuyenVu, r => r.Status == XocDiaRoundStatus.Open && DateTimeOffset.UtcNow >= r.Times.BettingStarts);
        // Chẵn and Lẻ: exactly one of them wins, whatever the coins — 10,000 back as 19,800.
        var request = XocDiaWorld.Request(player, (Even, 10_000), (Odd, 10_000));
        var outcome = await world.BetAsync(round.Id, Ct, request);
        Assert.Equal(XocDiaBetFate.Taken, outcome.Answers[request.RequestId].Fate);

        var settled = await RoundAsync(world, round.Id, r => r.Status == XocDiaRoundStatus.Settled);
        Assert.Equal(100_000 - 20_000 + 19_800, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.True(settled.SettledAt >= settled.Times.Settles, "settled before the plate was opened, on the database's clock");

        var next = await RoundAsync(world, XocDiaTuLinhRoom.HaiHuyenVu, r => r.Gn == round.Gn + 1);
        Assert.True(next.Times.Opens >= settled.Times.Ends, "the room's next round opened before its last one ended");
        foreach (var room in XocDiaTuLinhOptions.AllRooms)
        {
            var second = await RoundAsync(world, room, r => r.Gn >= 2);
            Assert.Equal(second.Draw.Md5, Commitment.Md5Of(second.Draw.Coins, second.Draw.Key));
        }
    }

    [Fact]
    public async Task While_the_switch_is_closed_no_room_opens_a_round_and_each_does_once_it_is_opened()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var switches = new GameSwitchStore(db.App);
        var store = new XocDiaRoundStore(db.App, db.Ledger, TimeProvider.System, XocDiaTuLinhOptions.GameId, (short)XocDiaTuLinhOptions.AllRooms.Count);
        await using var driver = new XocDiaTuLinhDriver(
            store, Short, new CryptoRandomSource(), TimeProvider.System, XocDiaMetrics.Unread, new RoundDriverHarness.DriverLog("host-a"), "host-a",
            RoundDriverHarness.Fast, switches);
        await driver.StartAsync(Ct);

        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        foreach (var room in XocDiaTuLinhOptions.AllRooms)
        {
            Assert.Null(await store.ReadLatestRoundAsync((short)room, Ct));
        }

        // Opened as an operator opens it.
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        foreach (var room in XocDiaTuLinhOptions.AllRooms)
        {
            Assert.Equal(1, (await RoundAsync(world, room, _ => true)).Gn);
        }
    }

    [Fact]
    public async Task A_room_whose_step_keeps_failing_holds_no_other_room_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        await using var driver = new XocDiaTuLinhDriver(
            new RoomFailing(world.Store, XocDiaTuLinhRoom.HoaChuTuoc), Short, new CryptoRandomSource(), TimeProvider.System, XocDiaMetrics.Unread,
            new RoundDriverHarness.DriverLog("host-a"), "host-a", RoundDriverHarness.Fast, new GameSwitchStore(db.App));
        await driver.StartAsync(Ct);

        foreach (var room in XocDiaTuLinhOptions.AllRooms.Where(room => room != XocDiaTuLinhRoom.HoaChuTuoc))
        {
            await RoundAsync(world, room, r => r.Gn >= 2);
        }

        Assert.Null(await world.Store.ReadLatestRoundAsync((short)XocDiaTuLinhRoom.HoaChuTuoc, Ct));
    }

    /// <summary>
    /// A drain begun in a round's last seconds closes it — the holder present at its close — offers the lease, and with
    /// nobody to take it stops: nothing frozen, nothing refunded, the stakes still in escrow. The next driver settles it.
    /// </summary>
    [Fact]
    public async Task A_drain_with_nobody_to_take_the_lease_voids_nothing_and_the_next_driver_settles_what_it_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, Guarded, "host-a");
        var round = await RoundAsync(world, XocDiaTuLinhRoom.HoangKimLong, r => r.Status == XocDiaRoundStatus.Open && DateTimeOffset.UtcNow >= r.Times.BettingStarts);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(player, (Even, 10_000), (Odd, 10_000)));

        await DrainAsync(driver);

        Assert.Equal(XocDiaRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.Equal(20_000, await world.EscrowAsync(round.Id, Ct));
        await AssertNothingFrozenOrVoidedAsync(world);

        await using var next = await StartedAsync(world, Guarded, "host-b");
        await RoundAsync(world, round.Id, r => r.Status == XocDiaRoundStatus.Settled);
        Assert.Equal(100_000 - 20_000 + 19_800, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>
    /// A drain begun early in betting offers the lease at once and, with nobody to take it, leaves the round OPEN — not
    /// refunded because a host left. Nobody drives at its close; the driver that comes after was not there at it, and refunds
    /// it whole: the round's rule, not the drain's.
    /// </summary>
    [Fact]
    public async Task A_round_a_drain_left_open_is_refunded_whole_by_the_next_driver_once_its_close_was_missed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, LongBetting, "host-a");
        var round = await RoundAsync(world, XocDiaTuLinhRoom.PhongBachHo, r => r.Status == XocDiaRoundStatus.Open && DateTimeOffset.UtcNow >= r.Times.BettingStarts);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(player, (Even, 10_000)));
        Assert.True(
            round.Times.Closes - DateTimeOffset.UtcNow > XocDiaTuLinhDriver.HandOverGuard + XocDiaTuLinhDriver.HandOverWait + TimeSpan.FromSeconds(1),
            "the drain was to end before the round's last seconds");

        await DrainAsync(driver);

        Assert.Equal(XocDiaRoundStatus.Open, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        await AssertNothingFrozenOrVoidedAsync(world);

        var untilClose = round.Times.Closes - DateTimeOffset.UtcNow;
        if (untilClose > TimeSpan.Zero)
        {
            await Task.Delay(untilClose + TimeSpan.FromMilliseconds(300), Ct);
        }

        await using var next = await StartedAsync(world, LongBetting, "host-b");
        await RoundAsync(world, round.Id, r => r.Status == XocDiaRoundStatus.Voided);
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    private static XocDiaTuLinhOptions Options(TimeSpan betting) => new(
        new RoundSchedule(
            shaking: TimeSpan.FromMilliseconds(300),
            betting: betting,
            locked: TimeSpan.FromMilliseconds(200),
            revealing: TimeSpan.FromMilliseconds(500),
            finish: TimeSpan.FromMilliseconds(400)),
        XocDiaTuLinhOptions.Production.Rooms);

    private static async Task<XocDiaTuLinhDriver> StartedAsync(XocDiaWorld world, XocDiaTuLinhOptions options, string host)
    {
        var driver = new XocDiaTuLinhDriver(
            world.Store, options, new CryptoRandomSource(), TimeProvider.System, XocDiaMetrics.Unread, new RoundDriverHarness.DriverLog(host), host,
            RoundDriverHarness.Fast, new GameSwitchStore(world.Db.App));
        await driver.StartAsync(Ct);
        return driver;
    }

    private static async Task DrainAsync(XocDiaTuLinhDriver driver)
    {
        using var drainTime = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        drainTime.CancelAfter(TimeSpan.FromSeconds(30));
        await driver.DrainAsync(drainTime.Token);
    }

    private static async Task AssertNothingFrozenOrVoidedAsync(XocDiaWorld world) =>
        Assert.Equal(0L, await world.Db.ScalarAsync<long>("SELECT count(*) FROM game.xocdia_round WHERE status IN (4, 5)"));

    private static async Task<XocDiaRoundRecord> RoundAsync(XocDiaWorld world, XocDiaTuLinhRoom room, Func<XocDiaRoundRecord, bool> condition) =>
        await WaitAsync(() => world.Store.ReadLatestRoundAsync((short)room, Ct), condition, $"the newest round of {room}");

    private static async Task<XocDiaRoundRecord> RoundAsync(XocDiaWorld world, long roundId, Func<XocDiaRoundRecord, bool> condition) =>
        await WaitAsync(() => world.Store.ReadRoundAsync(roundId, Ct), condition, $"round {roundId}");

    private static async Task<XocDiaRoundRecord> WaitAsync(Func<Task<XocDiaRoundRecord?>> read, Func<XocDiaRoundRecord, bool> condition, string what)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        XocDiaRoundRecord? last = null;
        try
        {
            while (true)
            {
                last = await read();
                if (last is { } round && condition(round))
                {
                    return round;
                }

                await Task.Delay(50, timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            throw new Xunit.Sdk.XunitException($"{what} never got there. Last read: {last}" + Environment.NewLine + "Drivers:" + Environment.NewLine + RoundDriverHarness.DriverLog.Lines);
        }
    }

    /// <summary>The real store, whose read of one room's newest round fails every time: what a room broken for good looks like to the driver.</summary>
    private sealed class RoomFailing(IXocDiaRoundStore inner, XocDiaTuLinhRoom broken) : IXocDiaRoundStore
    {
        public short GameId => inner.GameId;

        public short Rooms => inner.Rooms;

        public Task<XocDiaRoundRecord?> ReadLatestRoundAsync(short room, CancellationToken cancellationToken) =>
            room == (short)broken ? throw new InvalidOperationException($"the test breaks room {(XocDiaTuLinhRoom)room}") : inner.ReadLatestRoundAsync(room, cancellationToken);

        public Task<XocDiaLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken) =>
            inner.TryAcquireLeaseAsync(host, holderId, lifetime, cancellationToken);

        public Task<bool> RenewLeaseAsync(XocDiaLease lease, TimeSpan lifetime, CancellationToken cancellationToken) =>
            inner.RenewLeaseAsync(lease, lifetime, cancellationToken);

        public Task<bool> OfferLeaseAsync(XocDiaLease lease, CancellationToken cancellationToken) => inner.OfferLeaseAsync(lease, cancellationToken);

        public Task<XocDiaLeaseStanding> ReadLeaseStandingAsync(CancellationToken cancellationToken) => inner.ReadLeaseStandingAsync(cancellationToken);

        public Task<XocDiaRoundSeen> ReadLatestRoundSeenAsync(short room, CancellationToken cancellationToken) =>
            inner.ReadLatestRoundSeenAsync(room, cancellationToken);

        public Task<XocDiaRoomsSeen> ReadLatestRoundsSeenAsync(CancellationToken cancellationToken) => inner.ReadLatestRoundsSeenAsync(cancellationToken);

        public Task<XocDiaRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken) => inner.ReadRoundAsync(roundId, cancellationToken);

        public Task<XocDiaRoundRecord?> OpenAsync(XocDiaLease lease, short room, RoundSchedule schedule, long minimumStake, RoundDraw draw, CancellationToken cancellationToken) =>
            inner.OpenAsync(lease, room, schedule, minimumStake, draw, cancellationToken);

        public Task<bool> CloseAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken) => inner.CloseAsync(lease, roundId, cancellationToken);

        public Task<bool> FreezeForVoidAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken) =>
            inner.FreezeForVoidAsync(lease, roundId, cancellationToken);

        public Task<bool> FreezeMissedCloseAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken) =>
            inner.FreezeMissedCloseAsync(lease, roundId, cancellationToken);

        public Task<bool> SettleAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken) => inner.SettleAsync(lease, roundId, cancellationToken);

        public Task<bool> VoidAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken) => inner.VoidAsync(lease, roundId, cancellationToken);

        public Task<XocDiaBetBatchOutcome> PostBetBatchAsync(XocDiaBetBatch batch, CancellationToken cancellationToken) => inner.PostBetBatchAsync(batch, cancellationToken);

        public Task<XocDiaBetBatchOutcome?> ReadBetBatchFateAsync(XocDiaBetBatch batch, CancellationToken cancellationToken) =>
            inner.ReadBetBatchFateAsync(batch, cancellationToken);

        public Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken) =>
            inner.ReadPlayerStakesAsync(roundId, players, cancellationToken);

        public Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken) => inner.ReadGateTotalsAsync(roundId, cancellationToken);

        public Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken) => inner.ReadRoundBetsAsync(roundId, cancellationToken);

        public Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken) =>
            inner.ReadBetsAfterAsync(roundId, afterBetId, cancellationToken);

        public Task<IReadOnlyList<XocDiaNamedBet>> ReadNamedBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken) =>
            inner.ReadNamedBetsAfterAsync(roundId, afterBetId, cancellationToken);

        public Task<IReadOnlyList<XocDiaRoundPlayer>> ReadRoundPlayersAsync(long roundId, CancellationToken cancellationToken) =>
            inner.ReadRoundPlayersAsync(roundId, cancellationToken);

        public Task<IReadOnlyList<XocDiaHistoryRound>> ReadPlayerHistoryAsync(short room, long playerId, int limit, int skip, CancellationToken cancellationToken) =>
            inner.ReadPlayerHistoryAsync(room, playerId, limit, skip, cancellationToken);

        public Task<IReadOnlyList<XocDiaTopBettor>> ReadTopBettorsAsync(
            short room, DateTimeOffset openedFrom, DateTimeOffset openedUntil, int count, CancellationToken cancellationToken) =>
            inner.ReadTopBettorsAsync(room, openedFrom, openedUntil, count, cancellationToken);

        public Task<IReadOnlyList<XocDiaRoundRecord>> ReadShownRoundsAsync(short room, int limit, CancellationToken cancellationToken) =>
            inner.ReadShownRoundsAsync(room, limit, cancellationToken);

        public Task<IReadOnlyList<XocDiaCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken) => inner.ReadCrowdNamesAsync(cancellationToken);
    }
}
