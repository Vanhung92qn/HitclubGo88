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

    /// <summary>The look reads twelve rooms, their seats and at most twelve rounds by key: tens of buffers. The walk took tens of thousands.</summary>
    private const long MostBuffers = 1_000;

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
