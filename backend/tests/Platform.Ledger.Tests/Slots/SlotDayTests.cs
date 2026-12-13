using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.KimCuong.Classic;
using Games.Slots.NaTra;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Cc30Slot;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// The slot games' daily summary (docs/THIET-KE-ADMIN-SLOT.md §6; V472, <see cref="SlotDayBuilder"/>), on a real database with the games' own
/// stores: a day built twice is the same rows; the reconciliation holds a built raw day to its spins, sessions and gambles, and names the day
/// whose summary says otherwise; a day the compaction reached is never written again; a day not over is refused.
/// </summary>
public sealed class SlotDayTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Every column but when it was built, key by key.
    private const string Rows = """
        SELECT coalesce(string_agg(concat_ws(':', d.business_day, d.game_id, d.level, d.extra_level, d.bot, d.source, d.plays, d.players, d.bet, d.paid,
                                             d.contribution, d.top_up, d.pops, d.popped, d.free_played, d.free_won, d.bonus_rounds, d.bonus_won,
                                             d.option_steps, d.free_steps, d.pick_steps, d.respin_steps, d.with_option, d.with_free, d.with_pick,
                                             d.with_respin, d.open_plays), ' | '
                                   ORDER BY d.game_id, d.level, d.extra_level, d.bot, d.source), '')
          FROM report.slot_day AS d
        """;

    [Fact]
    public async Task A_day_built_twice_is_the_same_rows_and_the_reconciliation_names_a_summary_that_says_otherwise()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (day, since, until) = await PlayADayAsync(db);
        var builder = Builder(db);

        var written = await builder.BuildAsync(day, since, until, Ct);
        Assert.True(written >= 2);
        var first = await db.ScalarAsync<string>(Rows);
        Assert.Equal(written, await builder.BuildAsync(day, since, until, Ct));
        Assert.Equal(first, await db.ScalarAsync<string>(Rows));

        // What the summary says is what the raw rows add up to: the people's Kim Cương spins of the day, one row a source.
        Assert.Equal(
            await db.ScalarAsync<long>($"SELECT sum(CASE WHEN free_spin THEN 0 ELSE total_bet END)::bigint FROM game.slot_spin WHERE game_id = {KimCuongClassicMachine.Gid}"),
            await db.ScalarAsync<long>($"SELECT sum(bet)::bigint FROM report.slot_day WHERE game_id = {KimCuongClassicMachine.Gid}"));
        Assert.Equal(
            await db.ScalarAsync<long>($"SELECT sum(won)::bigint FROM game.cc30_slot_session WHERE game_id = {NaTraGame.Gid}"),
            await db.ScalarAsync<long>($"SELECT sum(paid)::bigint FROM report.slot_day WHERE game_id = {NaTraGame.Gid}"));
        Assert.Equal(2, await db.ScalarAsync<int>($"SELECT players FROM report.slot_day_game WHERE game_id = {KimCuongClassicMachine.Gid} AND NOT bot"));

        // Nothing moved after the build: the hourly tick leaves the day as it is.
        var builtAt = await db.ScalarAsync<DateTime>("SELECT built_at FROM report.slot_day_build");
        await builder.BuildDueAsync(Ct);
        Assert.Equal(builtAt, await db.ScalarAsync<DateTime>("SELECT built_at FROM report.slot_day_build"));

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => v.Check == ReconciliationCheck.SlotDayMatchesItsRawRows);

        // A number of the summary changed behind the builder's back: the day is named.
        await ExecAsync(db, $"UPDATE report.slot_day SET paid = paid + 1 WHERE game_id = {NaTraGame.Gid}");
        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Equal(
            [long.Parse(day.ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)],
            broken.Violations.Where(v => v.Check == ReconciliationCheck.SlotDayMatchesItsRawRows).Select(v => v.Subject!.Value).Distinct());

        // A row of the summary gone: named too.
        await builder.BuildAsync(day, since, until, Ct);
        await ExecAsync(db, $"DELETE FROM report.slot_day WHERE game_id = {KimCuongClassicMachine.Gid}");
        Assert.Contains(
            (await Reconciler(db).RunAsync(Ct)).Violations,
            v => v.Check == ReconciliationCheck.SlotDayMatchesItsRawRows && v.Detail.Contains($"game {KimCuongClassicMachine.Gid}", StringComparison.Ordinal));

        // Built again from the raw rows: clean.
        await builder.BuildAsync(day, since, until, Ct);
        Assert.DoesNotContain((await Reconciler(db).RunAsync(Ct)).Violations, v => v.Check == ReconciliationCheck.SlotDayMatchesItsRawRows);
    }

    [Fact]
    public async Task A_day_the_compaction_reached_is_never_written_again_and_a_day_not_over_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (day, since, until) = await PlayADayAsync(db);
        var builder = Builder(db);
        await builder.BuildAsync(day, since, until, Ct);
        var built = await db.ScalarAsync<string>(Rows);

        // A compaction run whose horizon passed the day: its raw rows may be going; what was built stays as it is.
        await ExecAsync(db, string.Create(CultureInfo.InvariantCulture,
            $"INSERT INTO ledger.compaction_run (started_by, cutoff, finished_at, compacted_until) VALUES ('the tests', '{until.UtcDateTime:O}', clock_timestamp(), '{until.UtcDateTime:O}')"));
        await ExecAsync(db, $"DELETE FROM game.slot_spin WHERE game_id = {KimCuongClassicMachine.Gid} AND id = (SELECT min(id) FROM game.slot_spin)");
        Assert.Null(await builder.BuildAsync(day, since, until, Ct));
        Assert.Equal(built, await db.ScalarAsync<string>(Rows));

        // Today is not over.
        var today = Calendar.BusinessDayOf(DateTimeOffset.UtcNow);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => builder.BuildAsync(today, Calendar.StartOf(today), Calendar.StartOf(today.AddDays(1)), Ct));
        Assert.Equal(PostgresErrorCodes.InvalidParameterValue, refused.SqlState);

        // The builder belongs to ledger_compactor, as the roll-up of report.player_day, and the runtime role alone runs it.
        Assert.Equal("ledger_compactor", await db.ScalarAsync<string>("SELECT r.rolname FROM pg_proc AS p JOIN pg_roles AS r ON r.oid = p.proowner WHERE p.oid = 'report.build_slot_day(date, timestamptz, timestamptz, text)'::regprocedure"));
        Assert.True(await db.ScalarAsync<bool>("SELECT has_function_privilege('platform_app', 'report.build_slot_day(date, timestamptz, timestamptz, text)', 'EXECUTE')"));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_function_privilege('backoffice_app', 'report.build_slot_day(date, timestamptz, timestamptz, text)', 'EXECUTE')"));

        // Nor does the runtime role write the summary itself: only the builder does.
        await using var write = db.App.CreateCommand($"UPDATE report.slot_day SET paid = 0");
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => write.ExecuteNonQueryAsync(Ct))).SqlState);
    }

    /// <summary>
    /// A batch of the slots' kinds that reached a day refuses to write it again, whatever became of its run (V557: a run that stopped after
    /// the slots, ending partly or killed, leaves no horizon — but its batch went); the day after it is still built, and another kind's
    /// batch says nothing of the slots.
    /// </summary>
    [Fact]
    public async Task A_day_a_batch_of_the_slots_reached_is_never_written_again_whatever_became_of_its_run()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (day, since, until) = await PlayADayAsync(db);
        var builder = Builder(db);
        await builder.BuildAsync(day, since, until, Ct);
        var built = await db.ScalarAsync<string>(Rows);
        var run = await db.ScalarAsync<long>("INSERT INTO ledger.compaction_run (started_by, cutoff) VALUES ('the tests', now() - interval '31 days') RETURNING id");

        // A Tài Xỉu batch past the day: nothing of the slots went, the day is built again.
        var other = await BatchAsync(db, run, 2, until);
        Assert.NotNull(await builder.BuildAsync(day, since, until, Ct));
        await ExecAsync(db, $"DELETE FROM ledger.compaction_batch WHERE id = {other}");

        // A spin's, a gamble's, a cc30 session's batch that ended the instant the day started, its run open: the day is kept as built.
        foreach (short kind in new short[] { 15, 19, 25 })
        {
            var batch = await BatchAsync(db, run, kind, since);
            Assert.Null(await builder.BuildAsync(day, since, until, Ct));
            Assert.Equal(built, await db.ScalarAsync<string>(Rows));
            Assert.NotNull(await builder.BuildAsync(day.AddDays(1), until, Calendar.StartOf(day.AddDays(2)), Ct));
            await ExecAsync(db, $"DELETE FROM ledger.compaction_batch WHERE id = {batch}");
        }

        // Just before the day: the day's rows are whole, and it is built again.
        await BatchAsync(db, run, 15, since.AddTicks(-10));
        Assert.NotNull(await builder.BuildAsync(day, since, until, Ct));
    }

    /// <summary>
    /// The Slot section's statistics read a day with no build from its raw rows only while no batch of the slots' kinds reached it (V557):
    /// reached, whatever became of the batch's run, the day is read from its net, as one the horizon passed; another kind's batch says
    /// nothing of the slots.
    /// </summary>
    [Fact]
    public async Task The_statistics_read_a_day_a_batch_of_the_slots_reached_from_its_net()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (day, since, until) = await PlayADayAsync(db);
        Assert.Equal("raw", await ReadFromAsync(db, day, since, until));
        var run = await db.ScalarAsync<long>("INSERT INTO ledger.compaction_run (started_by, cutoff) VALUES ('the tests', now() - interval '31 days') RETURNING id");

        var other = await BatchAsync(db, run, 2, until);
        Assert.Equal("raw", await ReadFromAsync(db, day, since, until));
        await ExecAsync(db, $"DELETE FROM ledger.compaction_batch WHERE id = {other}");

        foreach (short kind in new short[] { 15, 19, 25 })
        {
            var batch = await BatchAsync(db, run, kind, since);
            Assert.Equal("net", await ReadFromAsync(db, day, since, until));
            await ExecAsync(db, $"DELETE FROM ledger.compaction_batch WHERE id = {batch}");
        }

        await BatchAsync(db, run, 15, since.AddTicks(-10));
        Assert.Equal("raw", await ReadFromAsync(db, day, since, until));
    }

    /// <summary>Where the Slot section's statistics read a day from (game.slot_admin_stats, run as its owner, admin_board_reader).</summary>
    private static Task<string> ReadFromAsync(TestDatabase db, DateOnly day, DateTimeOffset since, DateTimeOffset until) => db.ScalarAsync<string>(string.Create(
        CultureInfo.InvariantCulture,
        $"SELECT game.slot_admin_stats(ARRAY['{day:yyyy-MM-dd}']::date[], ARRAY['{since.UtcDateTime:O}']::timestamptz[], ARRAY['{until.UtcDateTime:O}']::timestamptz[], NULL) -> 'days' -> 0 ->> 'kind'"));

    private static Task<long> BatchAsync(TestDatabase db, long run, short kind, DateTimeOffset endedUntil) => db.ScalarAsync<long>(string.Create(
        CultureInfo.InvariantCulture,
        $"INSERT INTO ledger.compaction_batch (run_id, reference_kind, rounds, first_round_id, last_round_id, ended_from, ended_until, transactions, entries, escrow_entries, escrows, rows_deleted) VALUES ({run}, {kind}, 1, 1, 1, '{endedUntil.UtcDateTime:O}', '{endedUntil.UtcDateTime:O}', 0, 0, 0, 0, '{{}}') RETURNING id"));

    /// <summary>
    /// A business day three days back played: two people spin Kim Cương, one of them under an auto-lose too, a third plays a Na Tra
    /// session out; every row moved to the day (as the cluster's admin, the guards set aside: a finished session never changes).
    /// </summary>
    private static async Task<(DateOnly Day, DateTimeOffset Since, DateTimeOffset Until)> PlayADayAsync(TestDatabase db)
    {
        var spins = await SlotWorld.CreateAsync(db, Ct);
        var a = await spins.Players.PlayerAsync(Funds, Ct);
        var b = await spins.Players.PlayerAsync(Funds, Ct);
        for (var i = 0; i < 4; i++)
        {
            Assert.NotNull((await spins.SpinAsync(a, KimCuongClassicMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken);
        }

        await spins.SetAutoLoseAsync(KimCuongClassicMachine.Gid, 10_000, Ct);
        Assert.NotNull((await spins.SpinAsync(b, KimCuongClassicMachine.Gid, 1000, SlotWorld.OneLine, Ct)).Taken);

        var sessions = await Cc30SlotWorld.CreateAsync(db, Ct);
        var c = await sessions.Players.PlayerAsync(Funds, Ct);
        await sessions.OrderAsync(c, NaTraOrders.JackpotPick, JackpotTier.Mini);
        await sessions.SpinAsync(c, "11", Ct);
        await sessions.PlayOutAsync(c, 1, Ct);

        var day = Calendar.BusinessDayOf(DateTimeOffset.UtcNow).AddDays(-3);
        var since = Calendar.StartOf(day);
        var until = Calendar.StartOf(day.AddDays(1));
        var at = (since + TimeSpan.FromHours(2)).UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        await ExecAsync(db, string.Create(CultureInfo.InvariantCulture,
            $"""
             BEGIN;
             SET LOCAL session_replication_role = replica;
             UPDATE game.slot_spin SET created_at = '{at}';
             UPDATE game.cc30_slot_session
                SET business_day = '{day:yyyy-MM-dd}', opened_at = '{at}', stepped_at = '{at}', finished_at = CASE WHEN status = 2 THEN '{at}'::timestamptz END;
             UPDATE game.cc30_slot_step SET created_at = '{at}';
             COMMIT;
             """));
        return (day, since, until);
    }

    private static SlotDayBuilder Builder(TestDatabase db) => new(db.App, Calendar, TimeProvider.System, NullLogger<SlotDayBuilder>.Instance);

    private static LedgerReconciler Reconciler(TestDatabase db) =>
        // A threshold no test reaches: no relay runs here (CompactionWorld.Reconciler).
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance);

    private static async Task ExecAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
