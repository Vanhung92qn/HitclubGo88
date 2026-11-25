using Games.Blackjack;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.Blackjack;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.Blackjack;
using Platform.Ledger.Tests.Blackjack;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Blackjack.BlackjackWorld;
using IRandomSource = Games.Blackjack.IRandomSource;

namespace Platform.GameHost.Tests;

/// <summary>
/// The clock's steps over real PostgreSQL (docs/THIET-KE-BLACKJACK.md §7): the driver is stepped by hand, its clock the test's, so that what it does at each
/// phase, what a new driver does with a round another left, and what it does with a round that cannot go on are each seen without waiting.
/// </summary>
public sealed class BlackjackDriverTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static BlackjackDriver Driver(BlackjackWorld world, IRandomSource cards, TimeProvider time, string host = "host-a") =>
        new(world.Store, cards, time, NullLogger.Instance, host, LeaseTiming.Production);

    [Fact]
    public async Task A_round_is_driven_from_its_open_to_its_results_and_the_next_opens_only_after_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(Funds, cancellationToken: Ct);
        var driver = Driver(world, new Stacked(C(10), C(13), C(9), C(8)), new FakeTimeProvider());

        await driver.StepAsync(lease, Ct);
        var round = await db.ScalarAsync<long>($"SELECT id FROM game.blackjack_round WHERE room = {Room}");
        await world.BetAsync(round, player, 1_000, cancellationToken: Ct);

        // Betting runs: nothing moves until its clock is out.
        await driver.StepAsync(lease, Ct);
        Assert.Equal(1, await StatusAsync(db, round));

        await world.ClockRunsOutAsync(round, Ct);
        await driver.StepAsync(lease, Ct);
        Assert.Equal((short)BlackjackRoundStatus.Checking, await StatusAsync(db, round));

        await world.ClockRunsOutAsync(round, Ct);
        await driver.StepAsync(lease, Ct);
        Assert.Equal((short)BlackjackRoundStatus.Playing, await StatusAsync(db, round));

        // Its turn stands by itself: 19 against 18.
        await driver.StepAsync(lease, Ct);
        Assert.Equal((short)BlackjackRoundStatus.Playing, await StatusAsync(db, round));
        await world.ClockRunsOutAsync(round, Ct);
        await driver.StepAsync(lease, Ct);
        Assert.Equal((short)BlackjackRoundStatus.DealerTurn, await StatusAsync(db, round));
        await driver.StepAsync(lease, Ct);
        Assert.Equal((short)BlackjackRoundStatus.Settled, await StatusAsync(db, round));
        Assert.Equal(Funds + 1_000, await world.GoldAsync(player, Ct));

        // The results are on the client's screen: no round yet.
        await driver.StepAsync(lease, Ct);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.blackjack_round WHERE room = {Room}"));
    }

    [Fact]
    public async Task A_driver_that_comes_goes_on_with_the_round_the_last_one_left()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(Funds, cancellationToken: Ct);
        var round = await world.OpenAsync(lease, cancellationToken: Ct);
        await world.BetAsync(round, player, 1_000, cancellationToken: Ct);
        await world.DealAsync(lease, round, new Stacked(C(10), C(13), C(9), C(8)), cancellationToken: Ct);

        // A drain: the lease offered, and the other colour takes it.
        Assert.True(await world.Store.OfferLeaseAsync(lease, Ct));
        var next = await world.Store.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);
        Assert.NotNull(next);
        var driver = Driver(world, new Stacked(), new FakeTimeProvider(), "host-b");

        await world.ClockRunsOutAsync(round, Ct);
        await driver.StepAsync(next, Ct);
        Assert.Equal((short)BlackjackRoundStatus.Playing, await StatusAsync(db, round));
        await world.ClockRunsOutAsync(round, Ct);
        await driver.StepAsync(next, Ct);
        await driver.StepAsync(next, Ct);

        Assert.Equal((short)BlackjackRoundStatus.Settled, await StatusAsync(db, round));
        Assert.Equal(Funds + 1_000, await world.GoldAsync(player, Ct));
    }

    [Fact]
    public async Task A_round_the_code_before_V500_opened_is_driven_to_its_results_by_the_driver_that_takes_the_lease_and_the_next_opens()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var old = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(Funds, cancellationToken: Ct);

        // After the migration, a host of the old code opens a round: nothing names it in its room. A bet goes in.
        Assert.True(await BlackjackBeforeV500.OpenAsync(db, old, Room, Ct));
        var round = await db.ScalarAsync<long>($"SELECT id FROM game.blackjack_round WHERE room = {Room}");
        Assert.Null(await BlackjackBeforeV500.LatestAsync(db, Room, Ct));
        await world.BetAsync(round, player, 1_000, cancellationToken: Ct);

        // Its drain offers the lease; a driver of this code takes it, and the room names its round before the first look.
        Assert.True(await world.Store.OfferLeaseAsync(old, Ct));
        var driver = Driver(world, new Stacked(C(10), C(13), C(9), C(8)), new FakeTimeProvider(), "host-b");
        var lease = await driver.TakeLeaseAsync(Ct);
        Assert.NotNull(lease);
        Assert.Equal(round, await BlackjackBeforeV500.LatestAsync(db, Room, Ct));

        // The driver goes on with that round, phase by phase, to its results: 19 against 18.
        await world.ClockRunsOutAsync(round, Ct);
        await driver.StepAsync(lease, Ct);
        Assert.Equal((short)BlackjackRoundStatus.Checking, await StatusAsync(db, round));
        await world.ClockRunsOutAsync(round, Ct);
        await driver.StepAsync(lease, Ct);
        Assert.Equal((short)BlackjackRoundStatus.Playing, await StatusAsync(db, round));
        await world.ClockRunsOutAsync(round, Ct);
        await driver.StepAsync(lease, Ct);
        await driver.StepAsync(lease, Ct);
        Assert.Equal((short)BlackjackRoundStatus.Settled, await StatusAsync(db, round));
        Assert.Equal(Funds + 1_000, await world.GoldAsync(player, Ct));

        // Its results over, the room opens its next round, and names it.
        Assert.Equal(1, await db.ScalarAsync<int>(
            $"WITH over AS (UPDATE game.blackjack_round SET ends_at = clock_timestamp() - interval '1 second' WHERE id = {round} RETURNING 1) SELECT count(*)::int FROM over"));
        await driver.StepAsync(lease, Ct);
        var next = await db.ScalarAsync<long>($"SELECT max(id) FROM game.blackjack_round WHERE room = {Room}");
        Assert.True(next > round);
        Assert.Equal((short)BlackjackRoundStatus.Betting, await StatusAsync(db, next));
        Assert.Equal(next, await BlackjackBeforeV500.LatestAsync(db, Room, Ct));
    }

    [Fact]
    public async Task A_round_that_cannot_go_on_is_given_up_after_its_time_and_its_money_comes_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(Funds, cancellationToken: Ct);
        var round = await world.OpenAsync(lease, cancellationToken: Ct);
        await world.BetAsync(round, player, 1_000, cancellationToken: Ct);
        await world.ClockRunsOutAsync(round, Ct);
        Assert.True(await world.Store.CloseBettingAsync(lease, round, Room, Ct));

        // Its deal keeps failing: an empty stack.
        var time = new FakeTimeProvider();
        var driver = Driver(world, new Stacked(), time);
        await driver.StepAsync(lease, Ct);
        await driver.StepAsync(lease, Ct);
        Assert.Equal((short)BlackjackRoundStatus.Dealing, await StatusAsync(db, round));

        time.Advance(BlackjackDriver.GivenUpAfter + TimeSpan.FromSeconds(1));
        await driver.StepAsync(lease, Ct);
        Assert.Equal((short)BlackjackRoundStatus.Voiding, await StatusAsync(db, round));
        await driver.StepAsync(lease, Ct);

        Assert.Equal((short)BlackjackRoundStatus.Voided, await StatusAsync(db, round));
        Assert.Equal(Funds, await world.GoldAsync(player, Ct));
        Assert.Equal(0, await world.EscrowAsync(round, Ct));
    }

    [Fact]
    public async Task The_room_that_always_plays_opens_with_nobody()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var driver = Driver(world, new Stacked(), new FakeTimeProvider());

        await driver.StepAsync(lease, Ct);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.blackjack_round"));
        Assert.Equal((short)BlackjackRoundStore.AlwaysPlaying, await db.ScalarAsync<short>("SELECT room FROM game.blackjack_round"));
    }

    private static Task<short> StatusAsync(TestDatabase db, long round) =>
        db.ScalarAsync<short>($"SELECT status FROM game.blackjack_round WHERE id = {round}");
}
