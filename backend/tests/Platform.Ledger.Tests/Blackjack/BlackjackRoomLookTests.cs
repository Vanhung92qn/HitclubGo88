using System.Data;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Blackjack;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Blackjack.BlackjackWorld;

namespace Platform.Ledger.Tests.Blackjack;

/// <summary>
/// The driver's and the narrator's look at the rooms (docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #1, V500). Each room's newest round is the one the
/// room names, read by its primary key. On production a LATERAL "newest round of the room" walked every round of room 0 backwards for each
/// empty room: 615 ms and 1,188,892 buffers a look, about three looks a second. Measured here in buffers, over as many rounds as production
/// had, with the same statistics (every round in room 0).
/// </summary>
public sealed class BlackjackRoomLookTests(PostgresFixture fixture)
{
    private const int Rounds = 200_000;

    /// <summary>The look reads twelve rooms, their seats and at most twelve rounds by key: 5 buffers measured; the walk took 43,983.</summary>
    private const long MostBuffers = 100;

    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_look_reads_each_rooms_newest_round_in_a_few_buffers_however_many_rounds_room_0_holds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        await SeedSettledRoundsAsync(db, BlackjackRoundStore.AlwaysPlaying, Rounds);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var opened = await world.OpenAsync(lease, BlackjackRoundStore.AlwaysPlaying, Ct);
        await AdminAsync(db, "ANALYZE game.blackjack_round, game.blackjack_room, game.blackjack_seat");

        var buffers = await PlanBuffers.OfAsync(
            db.App,
            BlackjackRoundStore.LookAtRoomsSql,
            [
                new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId },
                new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)BlackjackRoundStore.SeatKept.TotalMilliseconds },
            ],
            Ct);
        Assert.True(buffers < MostBuffers, $"the look touched {buffers} buffers over {Rounds} rounds of room 0 (at most {MostBuffers})");

        var look = await world.Store.LookAtRoomsAsync(Ct);
        Assert.Equal(12, look.Rooms.Count);
        Assert.Equal(opened, look.Rooms.Single(room => room.Room == BlackjackRoundStore.AlwaysPlaying).RoundId);
        Assert.All(look.Rooms.Where(room => room.Room != BlackjackRoundStore.AlwaysPlaying), room => Assert.Null(room.RoundId));
    }

    [Fact]
    public async Task Opening_a_round_makes_it_its_rooms_newest_and_a_compacted_newest_reads_as_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.SeatedAsync(Funds, cancellationToken: Ct);

        var first = await world.OpenAsync(lease, cancellationToken: Ct);
        Assert.Equal(first, await LatestAsync(db, Room));
        Assert.Null(await LatestAsync(db, 1));

        // Compaction deletes a room's newest round once it is 30 days old and not the game's newest (P7b, kind 14): the room's id then
        // finds nothing, and the look reads no round there, so the room opens its next round as a room that never had one.
        await AdminAsync(db, $"DELETE FROM game.blackjack_round WHERE id = {first}");
        var gone = (await world.Store.LookAtRoomsAsync(Ct)).Rooms.Single(room => room.Room == Room);
        Assert.Null(gone.RoundId);
        Assert.True(gone.NextMayOpen);

        var next = await world.OpenAsync(lease, cancellationToken: Ct);
        Assert.True(next > first);
        Assert.Equal(next, await LatestAsync(db, Room));
    }

    [Fact]
    public async Task A_round_the_code_before_V500_opened_is_named_again_when_a_driver_takes_the_lease()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var old = await world.LeaseAsync(cancellationToken: Ct);
        await world.SeatedAsync(Funds, cancellationToken: Ct);
        var named = await world.OpenAsync(old, BlackjackRoundStore.AlwaysPlaying, Ct);

        // A host of the old code, still driving after the migration, opens a round: nothing names it in its room.
        Assert.True(await BlackjackBeforeV500.OpenAsync(db, old, Room, Ct));
        var orphan = await db.ScalarAsync<long>($"SELECT id FROM game.blackjack_round WHERE room = {Room}");
        Assert.Null(await BlackjackBeforeV500.LatestAsync(db, Room, Ct));

        // It gives the lease up; the next driver takes it and, before anything else, the rooms catch up — that one only.
        Assert.True(await world.Store.OfferLeaseAsync(old, Ct));
        Assert.NotNull(await world.Store.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct));
        Assert.Equal(1, await world.Store.CatchUpNewestRoundsAsync(Ct));
        Assert.Equal(orphan, await BlackjackBeforeV500.LatestAsync(db, Room, Ct));
        Assert.Equal(named, await BlackjackBeforeV500.LatestAsync(db, BlackjackRoundStore.AlwaysPlaying, Ct));

        // A room that names its newest round already is left alone.
        Assert.Equal(0, await world.Store.CatchUpNewestRoundsAsync(Ct));
    }

    [Fact]
    public async Task An_open_still_in_flight_under_the_old_lease_is_named_once_it_commits()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var old = await world.LeaseAsync(cancellationToken: Ct);
        await world.SeatedAsync(Funds, cancellationToken: Ct);

        // The old host's open is under way: the room locked, its round in, not committed.
        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, Ct);
        Assert.True(await BlackjackBeforeV500.OpenAsync(connection, transaction, old, Room, Ct));

        // Its lease runs out meanwhile (a step that outlives the drain's wait), and another host takes it.
        await AdminAsync(db, $"UPDATE game.lease SET expires_at = clock_timestamp() - interval '1 second' WHERE game_id = {GameId}");
        Assert.NotNull(await world.Store.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct));

        // The catch-up waits for the room the open holds, and reads the newest once the open is in.
        var catchUp = world.Store.CatchUpNewestRoundsAsync(Ct);
        await LockWaits.UntilOneAsync(db, Ct);
        Assert.False(catchUp.IsCompleted);
        await transaction.CommitAsync(Ct);

        Assert.Equal(1, await catchUp);
        var round = await db.ScalarAsync<long>($"SELECT id FROM game.blackjack_round WHERE room = {Room}");
        Assert.Equal(round, await BlackjackBeforeV500.LatestAsync(db, Room, Ct));
    }

    [Fact]
    public async Task The_look_finds_a_live_round_its_room_does_not_name()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var old = await world.LeaseAsync(cancellationToken: Ct);
        await world.SeatedAsync(Funds, cancellationToken: Ct);
        Assert.True(await BlackjackBeforeV500.OpenAsync(db, old, Room, Ct));
        var orphan = await db.ScalarAsync<long>($"SELECT id FROM game.blackjack_round WHERE room = {Room}");

        // No catch-up has run: the room names nothing, and the look still reads its live round — to be driven, not opened over.
        Assert.Null(await BlackjackBeforeV500.LatestAsync(db, Room, Ct));
        var room = (await world.Store.LookAtRoomsAsync(Ct)).Rooms.Single(found => found.Room == Room);
        Assert.Equal(orphan, room.RoundId);
        Assert.Equal(BlackjackRoundStatus.Betting, room.Status);
        Assert.False(room.NextMayOpen);
    }

    /// <summary>Settled rounds of a room, written as the owner with the rounds' step trigger off (it lets a round in only betting).</summary>
    private static async Task SeedSettledRoundsAsync(TestDatabase db, short room, int count)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var insert = new NpgsqlCommand(
            $"""
            INSERT INTO game.blackjack_round (game_id, room, gn, status, stake, opens_at, closes_at, closed_at, phase_ends_at, ends_at, settled_at)
            SELECT {GameId}, {room}, g, 6, 100, c.at, c.at, c.at, c.at, c.at, c.at
              FROM generate_series(1, {count}) AS g, (SELECT clock_timestamp() - interval '1 day' AS at) AS c
            """,
            connection,
            transaction))
        {
            Assert.Equal(count, await insert.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    private static async Task<long?> LatestAsync(TestDatabase db, short room)
    {
        await using var command = db.Admin.CreateCommand($"SELECT latest_round_id FROM game.blackjack_room WHERE game_id = {GameId} AND room = {room}");
        return await command.ExecuteScalarAsync(Ct) is long id ? id : null;
    }

    private static async Task AdminAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
