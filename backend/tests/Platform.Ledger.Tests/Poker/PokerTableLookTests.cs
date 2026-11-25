using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Poker;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Poker.PokerWorld;

namespace Platform.Ledger.Tests.Poker;

/// <summary>
/// The driver's look at Poker AOF's open tables (docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #2b, V502). Each table's last hand is the one the table
/// names, read by its primary key: a LATERAL "newest hand of the table" is the shape that walked whole round tables on production for
/// Blackjack and Xì Dách. Poker AOF's hands are never compacted, so they only grow: measured here over many hands on one table, with another
/// table that has none.
/// </summary>
public sealed class PokerTableLookTests(PostgresFixture fixture)
{
    private const int Hands = 50_000;

    /// <summary>The look reads the open tables, their seats and at most one hand (and its turn seat) each by key: 8 buffers measured; the walk took 1,365.</summary>
    private const long MostBuffers = 100;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_look_reads_each_tables_last_hand_in_a_few_buffers_however_many_hands_a_table_holds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PokerWorld.CreateAsync(db, Ct);
        var busy = await world.TableAsync(level: 1, capacity: 4, cancellationToken: Ct);
        var empty = await world.TableAsync(level: 1, capacity: 2, cancellationToken: Ct);
        Assert.NotEqual(busy, empty);
        await SeedSettledHandsAsync(db, busy, Hands);
        await world.SeatedAsync(busy, 10_000, 1, Ct);
        await world.SeatedAsync(busy, 10_000, 2, Ct);
        var lease = await world.LeaseAsync(Ct);
        var dealt = await world.DealAsync(lease, busy, 0, "2♣ 7♦", "3♣ 8♦");
        await using (var analyze = db.Admin.CreateCommand("ANALYZE game.poker_hand, game.poker_table, game.poker_seat, game.poker_hand_seat"))
        {
            await analyze.ExecuteNonQueryAsync(Ct);
        }

        var buffers = await PlanBuffers.OfAsync(
            db.App,
            PokerTableStore.LookSql,
            [new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId }],
            Ct);
        Assert.True(buffers < MostBuffers, $"the look touched {buffers} buffers over {Hands} hands of table {busy} (at most {MostBuffers})");

        var (tables, _) = await world.Store.LookAsync(Ct);
        Assert.Equal(dealt, tables.Single(table => table.TableId == busy).HandId);
        Assert.Null(tables.Single(table => table.TableId == empty).HandId);
    }

    [Fact]
    public async Task A_dealt_hand_is_its_tables_last_and_a_hand_that_is_gone_reads_as_none()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PokerWorld.CreateAsync(db, Ct);
        var table = await world.TableAsync(cancellationToken: Ct);
        var small = await world.SeatedAsync(table, 10_000, 1, Ct);
        await world.SeatedAsync(table, 10_000, 2, Ct);
        var lease = await world.LeaseAsync(Ct);

        var hand = await world.DealAsync(lease, table, 0, "2♣ 7♦", "3♣ 8♦");
        Assert.Equal(hand, await db.ScalarAsync<long>($"SELECT latest_hand_id FROM game.poker_table WHERE id = {table}"));

        // A hand some later clean-up deleted — a settled one, as any clean-up takes: the table's id finds nothing and the look reads no hand.
        Assert.True((await world.ActAsync(table, small, Command(), Games.Poker.Aof.AofMove.Fold)).IsDone);
        await world.CloseAndSettleAsync(lease, hand);
        await world.AsOwnerAsync($"UPDATE game.poker_table SET latest_hand_id = {hand + 1_000_000} WHERE id = {table}");
        Assert.Null((await world.Store.LookAsync(Ct)).Tables.Single(look => look.TableId == table).HandId);
    }

    [Fact]
    public async Task A_hand_the_code_before_V502_dealt_is_named_again_when_a_driver_takes_the_lease()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PokerWorld.CreateAsync(db, Ct);
        var table = await world.TableAsync(cancellationToken: Ct);
        await world.SeatedAsync(table, 10_000, 1, Ct);
        await world.SeatedAsync(table, 10_000, 2, Ct);
        var bare = await world.TableAsync(level: 1, capacity: 2, cancellationToken: Ct);
        var old = await world.LeaseAsync(Ct);

        // A host of the old code, still driving after the migration, deals a hand: its table does not name it.
        var orphan = await PokerBeforeV502.DealAsync(world, old, table, 0, "2♣ 7♦", "3♣ 8♦");
        Assert.Null(await PokerBeforeV502.LatestAsync(db, table));

        // It gives the lease up; the next driver takes it and the open tables catch up — that one only.
        Assert.True(await world.Store.OfferLeaseAsync(old, Ct));
        Assert.NotNull(await world.Store.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct));
        Assert.Equal(1, await world.Store.CatchUpLatestHandsAsync(Ct));
        Assert.Equal(orphan, await PokerBeforeV502.LatestAsync(db, table));
        Assert.Null(await PokerBeforeV502.LatestAsync(db, bare));

        // A table that names its last hand already is left alone.
        Assert.Equal(0, await world.Store.CatchUpLatestHandsAsync(Ct));
    }

    [Fact]
    public async Task A_closed_table_is_left_as_it_closed_by_the_catch_up()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PokerWorld.CreateAsync(db, Ct);
        var table = await world.TableAsync(cancellationToken: Ct);
        var small = await world.SeatedAsync(table, 10_000, 1, Ct);
        await world.SeatedAsync(table, 10_000, 2, Ct);
        var lease = await world.LeaseAsync(Ct);

        // A table that dealt under the old code and closed before V502: it names no hand, and a closed table changes no more (V310).
        var hand = await PokerBeforeV502.DealAsync(world, lease, table, 0, "2♣ 7♦", "3♣ 8♦");
        Assert.True((await world.ActAsync(table, small, Command(), Games.Poker.Aof.AofMove.Fold)).IsDone);
        await world.CloseAndSettleAsync(lease, hand);
        await world.AsOwnerAsync($"UPDATE game.poker_table SET status = 2, closed_at = clock_timestamp() WHERE id = {table}");
        Assert.Null(await PokerBeforeV502.LatestAsync(db, table));

        // The catch-up does not touch it: had it tried, the table's trigger would have refused it, and with it every lease the driver takes.
        Assert.Equal(0, await world.Store.CatchUpLatestHandsAsync(Ct));
        Assert.Null(await PokerBeforeV502.LatestAsync(db, table));
    }

    [Fact]
    public async Task A_hand_written_while_its_table_is_held_is_named_once_it_commits()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PokerWorld.CreateAsync(db, Ct);
        var table = await world.TableAsync(cancellationToken: Ct);

        // A deal of the old code under way when its lease went: its table locked, its hand in, not committed.
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var locked = new NpgsqlCommand($"SELECT id FROM game.poker_table WHERE id = {table} FOR UPDATE", connection, transaction))
        {
            await locked.ExecuteNonQueryAsync(Ct);
        }

        long hand;
        await using (var insert = new NpgsqlCommand(
            $"""
            INSERT INTO game.poker_hand (game_id, table_id, gn, status, rules_version, small_blind, big_blind, rake_bp, button,
                                         small_blind_seat, big_blind_seat, opened_at, dealt_at, acting_from, closed_at, showdown,
                                         finish_at, confirm_at, ends_at, settled_at, collected, rake)
            SELECT {GameId}, {table}, nextval('game.poker_hand_gn'), 3, 1, 250, 500, 0, 1, 1, 2,
                   c.at, c.at + interval '1 second', c.at + interval '2 seconds', c.at + interval '3 seconds', false,
                   c.at + interval '4 seconds', c.at + interval '5 seconds', c.at + interval '6 seconds', c.at + interval '6 seconds', 0, 0
              FROM (SELECT clock_timestamp() AS at) AS c
            RETURNING id
            """,
            connection,
            transaction))
        {
            hand = (long)(await insert.ExecuteScalarAsync(Ct))!;
        }

        // The catch-up waits for the table, and reads the newest once that hand is in.
        var catchUp = world.Store.CatchUpLatestHandsAsync(Ct);
        await LockWaits.UntilOneAsync(db, Ct);
        Assert.False(catchUp.IsCompleted);
        await transaction.CommitAsync(Ct);

        Assert.Equal(1, await catchUp);
        Assert.Equal(hand, await PokerBeforeV502.LatestAsync(db, table));
    }

    [Fact]
    public async Task The_look_finds_a_live_hand_its_table_does_not_name()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PokerWorld.CreateAsync(db, Ct);
        var table = await world.TableAsync(cancellationToken: Ct);
        await world.SeatedAsync(table, 10_000, 1, Ct);
        await world.SeatedAsync(table, 10_000, 2, Ct);
        var old = await world.LeaseAsync(Ct);
        var orphan = await PokerBeforeV502.DealAsync(world, old, table, 0, "2♣ 7♦", "3♣ 8♦");

        // No catch-up has run: the table names nothing, and the look still reads its live hand — to be driven, not dealt over.
        Assert.Null(await PokerBeforeV502.LatestAsync(db, table));
        var look = (await world.Store.LookAsync(Ct)).Tables.Single(found => found.TableId == table);
        Assert.Equal(orphan, look.HandId);
        Assert.Equal(PokerHandStatus.Acting, look.Status);
    }

    /// <summary>Settled hands nobody showed down, written as the owner (no insert trigger on poker_hand).</summary>
    private static async Task SeedSettledHandsAsync(TestDatabase db, long tableId, int count)
    {
        await using var command = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.poker_hand (game_id, table_id, gn, status, rules_version, small_blind, big_blind, rake_bp, button,
                                         small_blind_seat, big_blind_seat, opened_at, dealt_at, acting_from, closed_at, showdown,
                                         finish_at, confirm_at, ends_at, settled_at, collected, rake)
            SELECT {GameId}, {tableId}, nextval('game.poker_hand_gn'), 3, 1, 250, 500, 0, 1, 1, 2,
                   c.at, c.at + interval '1 second', c.at + interval '2 seconds', c.at + interval '3 seconds', false,
                   c.at + interval '4 seconds', c.at + interval '5 seconds', c.at + interval '6 seconds', c.at + interval '6 seconds', 0, 0
              FROM generate_series(1, {count}) AS g, (SELECT clock_timestamp() - interval '1 day' AS at) AS c
            """);
        Assert.Equal(count, await command.ExecuteNonQueryAsync(Ct));
    }
}
