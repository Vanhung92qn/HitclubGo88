using System.Diagnostics;
using Games.TaiXiu;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;
using Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// The positions of many (round, player) pairs in one statement (<see cref="TaiXiuRoundStore.ReadPositionsAsync(IReadOnlyList{ValueTuple{long, long}}, CancellationToken)"/>):
/// what the game host's positions' reader sends for the zones that ask for their own bet together. On real PostgreSQL,
/// through the runtime role.
/// </summary>
public sealed class TaiXiuPositionsReadTests(PostgresFixture fixture, ITestOutputHelper output)
{
    private static readonly Dice Thirteen = new(2, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_positions_of_many_pairs_are_what_each_pairs_own_read_answers_whatever_their_rounds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.PlayerAsync(100_000, Ct);
        var b = await world.PlayerAsync(100_000, Ct);
        var c = await world.PlayerAsync(100_000, Ct);
        // A round closed and paid — its positions carry what they were paid — then the round that is open.
        var paid = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(paid.Id, TaiXiuWorld.Bet(a, Side.Tai, 6_000), TaiXiuWorld.Bet(b, Side.Xiu, 3_000)), Ct);
        await world.MakeDueAsync(paid.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, paid.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, paid.Id, Ct));
        var open = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(open.Id, TaiXiuWorld.Bet(a, Side.Xiu, 2_000)), Ct);
        // Player a in both rounds (asked twice in the first), b in the first only, c in none; a round that does not exist.
        (long RoundId, long PlayerId)[] pairs =
            [(paid.Id, a.Id), (open.Id, b.Id), (paid.Id, c.Id), (open.Id, a.Id), (paid.Id, b.Id), (paid.Id, a.Id), (open.Id + 1_000, a.Id), (open.Id, c.Id)];

        var found = await world.Store.ReadPositionsAsync(pairs, Ct);

        Assert.Equal(
            new Dictionary<(long RoundId, long PlayerId), PositionRecord>
            {
                [(paid.Id, a.Id)] = new(a.Id, Side.Tai, 6_000, 3_000, 5_940, 60),
                [(paid.Id, b.Id)] = new(b.Id, Side.Xiu, 3_000, 0, 0, 0),
                [(open.Id, a.Id)] = new(a.Id, Side.Xiu, 2_000, null, null, null),
            },
            found);
        foreach (var pair in pairs)
        {
            Assert.Equal(await world.Store.ReadPositionAsync(pair.RoundId, pair.PlayerId, Ct), found.GetValueOrDefault(pair));
        }

        Assert.Empty(await world.Store.ReadPositionsAsync([], Ct));
    }

    /// <summary>
    /// Its own five seconds, as the balances read for a screen (BoundedStatementsTests): on a pool where nothing gives up
    /// by itself, behind a lock nobody lets go of, the statement ends on its own command timeout — the failure a caller
    /// takes for "try again".
    /// </summary>
    [Fact]
    public async Task The_read_of_many_positions_gives_up_after_its_own_five_seconds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(db.AppConnectionString)
        {
            CommandTimeout = 0,
            Options = "-c lock_timeout=0 -c statement_timeout=0",
        }.ConnectionString);
        var store = new TaiXiuRoundStore(source, TestDatabase.LedgerOver(source), TimeProvider.System, TaiXiuClassicGame.GameId);
        Assert.Equal(TimeSpan.FromSeconds(5), TaiXiuRoundStore.PositionsRead);
        await using var locker = await db.Admin.OpenConnectionAsync(Ct);
        await using var held = await locker.BeginTransactionAsync(Ct);
        await using (var lockIt = new NpgsqlCommand("LOCK TABLE game.round_player IN ACCESS EXCLUSIVE MODE", locker, held))
        {
            await lockIt.ExecuteNonQueryAsync(Ct);
        }

        // Several times the timeout it pins: the wait of the test for the statement to give up on its own.
        var gaveUp = await Assert.ThrowsAnyAsync<NpgsqlException>(() => store.ReadPositionsAsync([(1, 1)], Ct).WaitAsync(TimeSpan.FromSeconds(30), Ct));

        Assert.IsType<TimeoutException>(gaveUp.InnerException);
        Assert.True(DatabaseErrors.IsTransient(gaveUp));
    }

    /// <summary>
    /// What the statement costs at the size the reader sends it (1,000 pairs), in a round of 20,000 positions among 200,000:
    /// printed, never asserted — a time is no test. It reads by the table's key: the plan is checked instead.
    /// </summary>
    [Fact]
    public async Task A_thousand_pairs_are_read_by_the_tables_key()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        // 200,000 positions — 20,000 players in the round and in nine round ids after it — written as the OWNER with the
        // triggers and the foreign keys off (like TaiXiuWorld.MakeDueAsync): no bet, no player and no round is behind
        // them, and the read does not look.
        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        {
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var fill = new NpgsqlCommand(
                """
                INSERT INTO game.round_player (round_id, player_id, side, stake, bets)
                SELECT $1 + r, 1000000 + p, 1 + (p % 2), 1000 + p, 1
                FROM generate_series(0, 9) AS r, generate_series(1, 20000) AS p
                """,
                connection,
                transaction))
            {
                fill.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = round.Id });
                Assert.Equal(200_000, await fill.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        await using (var analyze = db.Admin.CreateCommand("ANALYZE game.round_player"))
        {
            await analyze.ExecuteNonQueryAsync(Ct);
        }

        (long RoundId, long PlayerId)[] pairs = [.. Enumerable.Range(1, 1_000).Select(i => (round.Id, 1_000_000L + (i * 17)))];

        var found = await world.Store.ReadPositionsAsync(pairs, Ct);

        Assert.Equal(1_000, found.Count);
        Assert.All(pairs, pair => Assert.Equal(new PositionRecord(pair.PlayerId, (Side)(1 + (pair.PlayerId % 2)), 1_000 + (pair.PlayerId - 1_000_000), null, null, null), found[pair]));
        var timings = new List<double>();
        for (var i = 0; i < 20; i++)
        {
            var started = Stopwatch.GetTimestamp();
            await world.Store.ReadPositionsAsync(pairs, Ct);
            timings.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }

        timings.Sort();
        output.WriteLine($"1,000 pairs of one round, 200,000 positions in the table: median {timings[10]:F2} ms, fastest {timings[0]:F2} ms, slowest {timings[^1]:F2} ms (20 reads)");

        // The plan of the store's own statement: every pair by the primary key, never the table from end to end.
        var plan = new List<string>();
        await using (var explain = db.Admin.CreateCommand("EXPLAIN " + TaiXiuRoundStore.SelectPositionsOfPairs))
        {
            explain.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = pairs.Select(pair => pair.RoundId).ToArray() });
            explain.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = pairs.Select(pair => pair.PlayerId).ToArray() });
            await using var reader = await explain.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct))
            {
                plan.Add(reader.GetString(0));
            }
        }

        output.WriteLine(string.Join(Environment.NewLine, plan));
        Assert.Contains(plan, line => line.Contains("round_player_pkey", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, line => line.Contains("Seq Scan on round_player", StringComparison.Ordinal));
    }
}
