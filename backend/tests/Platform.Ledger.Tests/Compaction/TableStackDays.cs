using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Rounds of the TABLE STACK and of the hold model played through the card store as the runtime role, then moved back in time as
/// the owner — the rounds, the sittings, their buy-ins, the tables and the ledger together, so that every check of the card tables
/// still finds them as they were played — for the statistics' days to be over (V505, docs/THIET-KE-P7B-BAN-BAI.md part (a)).
/// <list type="bullet">
/// <item>Ann and Bob at a table of the table stack (<see cref="CardTableStackWorld.Game"/>): Ann buys 50,000, Bob 30,000; a round
///   Ann wins (+10,000, 9,800 after its 200 of rake; Bob −10,000); Ann buys 10,000 more; a round voided (Ann holding 69,800, Bob
///   20,000). Both still seated.</item>
/// <item>Cid and Dan at a table of the hold model (<see cref="CardTableWorld.Game"/>): Cid wins 7,000 (6,860 after 140).</item>
/// </list>
/// </summary>
internal sealed class TableStackDays
{
    /// <summary>Ann's and Bob's statistics of the table stack's game, as "game rounds voided staked voided refunded won lost rake table_stake".</summary>
    public const string AnnsStacks = "905 1 1 119800 69800 0 9800 0 200 1000";

    public const string BobsStacks = "905 1 1 50000 20000 0 0 10000 0 1000";

    public const string CidsHold = "1 1 0 100000 0 0 6860 0 140 1000";

    public const string DansHold = "1 1 0 100000 0 0 0 7000 0 1000";

    private TableStackDays(CardTableStackWorld stack) => Stack = stack;

    public CardTableStackWorld Stack { get; }

    public TestDatabase Db => Stack.Db;

    public TestPlayer Ann { get; private set; } = null!;

    public TestPlayer Bob { get; private set; } = null!;

    public TestPlayer Cid { get; private set; } = null!;

    public TestPlayer Dan { get; private set; } = null!;

    public long StackTable { get; private set; }

    public long Settled { get; private set; }

    public long Voided { get; private set; }

    public long HoldRound { get; private set; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<TableStackDays> PlayAsync(TestDatabase db, bool holdModelToo = true)
    {
        var world = new TableStackDays(await CardTableStackWorld.CreateAsync(db));
        await world.PlayStacksAsync();
        if (holdModelToo)
        {
            await world.PlayHoldAsync();
        }

        return world;
    }

    private async Task PlayStacksAsync()
    {
        Ann = await Stack.PlayerAsync();
        Bob = await Stack.PlayerAsync();
        var (table, rows) = await Stack.TableOfAsync(Ann, Bob);
        StackTable = table;
        await Stack.BuyAsync(table, rows[0], 0, Ann, 0, 50_000);
        await Stack.BuyAsync(table, rows[1], 1, Bob, 0, 30_000);

        (Settled, _) = await Stack.DealtAsync(table, Ann, Bob);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(
            await Stack.Store.SettleAsync(Stack.Cards.SettlementOf(Settled, 10_000, 10_000, -10_000), Ct));
        await Stack.BuyAsync(table, rows[0], 0, Ann, 1, 10_000);

        (Voided, _) = await Stack.DealtAsync(table, Ann, Bob);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await Stack.Store.VoidAsync(Voided, VoidReason.Stop, CardTableWorld.Refunded, Ct));
    }

    private async Task PlayHoldAsync()
    {
        Cid = await Stack.Cards.PlayerAsync();
        Dan = await Stack.Cards.PlayerAsync();
        (_, HoldRound) = await Stack.Cards.HeldAsync(Cid, Dan);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(
            await Stack.Cards.Store.SettleAsync(Stack.Cards.SettlementOf(HoldRound, 7_000, 7_000, -7_000), Ct));
    }

    /// <summary>
    /// Every instant of the card tables and of the ledger moved back (the owner, triggers off): the database's clock cannot be wound.
    /// Logins, leases and hosts stay in the present.
    /// </summary>
    public Task AgeAsync(TimeSpan back) => AgeAsync(Db, back);

    /// <inheritdoc cref="AgeAsync(TimeSpan)"/>
    public static async Task AgeAsync(TestDatabase db, TimeSpan back)
    {
        string[] tables = ["game.card_table", "game.card_seat", "game.card_buy_in", "game.card_round", "game.card_hold_answer", "ledger.transaction", "ledger.entry"];
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        foreach (var table in tables)
        {
            var columns = new List<string>();
            await using (var read = new NpgsqlCommand(
                """
                SELECT column_name FROM information_schema.columns
                 WHERE table_schema || '.' || table_name = $1 AND data_type = 'timestamp with time zone'
                 ORDER BY ordinal_position
                """,
                connection,
                transaction))
            {
                read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = table });
                await using var reader = await read.ExecuteReaderAsync(Ct);
                while (await reader.ReadAsync(Ct))
                {
                    columns.Add(reader.GetString(0));
                }
            }

            Assert.NotEmpty(columns);
            var set = string.Join(", ", columns.Select(c => $"{c} = {c} - $1 * interval '1 second'"));
            await using var update = new NpgsqlCommand($"UPDATE {table} SET {set}", connection, transaction);
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalSeconds });
            await update.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>
    /// Every business day over rolled up as the worker of the release before V505 did (<see cref="RollUpBeforeV505"/>): from the day
    /// the first card round ended. The days, in order.
    /// </summary>
    public async Task<List<DateOnly>> RollUpBeforeV505Async(DateOnly? from = null)
    {
        var calendar = CompactionWorld.Calendar;
        var now = await InstantAsync("SELECT clock_timestamp()");
        var day = from ?? calendar.BusinessDayOf(await InstantAsync("SELECT min(ended_at) FROM game.card_round WHERE status IN (2, 3)"));
        var days = new List<DateOnly>();
        for (; calendar.StartOf(day.AddDays(1)) + LedgerCompactor.RollUpGrace <= now; day = day.AddDays(1))
        {
            await RollUpBeforeV505.RollUpAsync(Db.App, new RolledUpDay(day, calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), null), "the release before", Ct);
            days.Add(day);
        }

        return days;
    }

    public LedgerReconciler Reconciler() =>
        new(Db.App, new OutboxMonitor(Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance);

    public LedgerCompactor Compactor() =>
        new(Db.App, Reconciler(), CompactionWorld.Calendar, Options.Create(new CompactionOptions { PauseBetweenBatches = TimeSpan.Zero }),
            NullLogger<LedgerCompactor>.Instance);

    /// <summary>The books' violations of a reconciliation (the checks of the running of the games set aside).</summary>
    public async Task<List<ReconciliationViolation>> BooksAsync() =>
        [.. (await Reconciler().RunAsync(Ct)).Violations.Where(v => !ReconciliationChecks.IsOperational(v.Check))];

    /// <summary>The books' violations of a reconciliation, as "check subject", in order.</summary>
    public async Task<List<string>> BooksViolationsAsync() =>
        [.. (await BooksAsync()).Select(v => $"{v.Check} {v.Subject}").Order(StringComparer.Ordinal)];

    /// <summary>Each player's lifetime, as report.player_lifetime reads it: "player: game rounds voided staked voided refunded won lost rake table_stake | …".</summary>
    public async Task<string> LifetimesAsync()
    {
        var lines = new List<string>();
        foreach (var player in Players())
        {
            await using var command = Db.App.CreateCommand(
                "SELECT game_id, rounds, voided_rounds, staked, voided, refunded, won, lost, rake, table_stake FROM report.player_lifetime($1)");
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = player.Id });
            await using var reader = await command.ExecuteReaderAsync(Ct);
            var games = new List<string>();
            while (await reader.ReadAsync(Ct))
            {
                games.Add(string.Join(' ', Enumerable.Range(0, reader.FieldCount).Select(i => Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture))));
            }

            lines.Add($"{player.Id}: {string.Join(" | ", games)}");
        }

        return string.Join('\n', lines);
    }

    /// <summary>A player's statistics of one game over every day, as "game rounds voided staked voided refunded won lost rake table_stake" ("" for none).</summary>
    public Task<string> StatisticsAsync(TestPlayer player, int game) =>
        Db.ScalarAsync<string>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT coalesce(string_agg(concat_ws(' ', x.game_id, x.rounds, x.voided_rounds, x.staked, x.voided, x.refunded, x.won, x.lost, x.rake, x.table_stake), ','), '')
              FROM (SELECT p.game_id, sum(p.rounds) AS rounds, sum(p.voided_rounds) AS voided_rounds, sum(p.staked) AS staked,
                           sum(p.voided) AS voided, sum(p.refunded) AS refunded, sum(p.won) AS won, sum(p.lost) AS lost,
                           sum(p.rake) AS rake, sum(p.table_stake) AS table_stake
                      FROM report.player_day AS p
                     WHERE p.player_id = {player.Id} AND p.game_id = {game}
                     GROUP BY p.game_id) AS x
            """));

    public Task<long> CountAsync(string fromAndWhere) => Db.ScalarAsync<long>($"SELECT count(*) FROM {fromAndWhere}");

    public async Task AsOwnerAsync(string sql) => await Stack.Cards.AsOwnerAsync(sql);

    private IEnumerable<TestPlayer> Players() => new[] { Ann, Bob, Cid, Dan }.Where(p => p is not null);

    private async Task<DateTimeOffset> InstantAsync(string sql)
    {
        await using var command = Db.Admin.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        return reader.GetFieldValue<DateTimeOffset>(0);
    }
}
