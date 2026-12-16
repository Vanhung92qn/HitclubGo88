using Games.Slots;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Games.TrenDuoi;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Slots;
using Platform.Ledger.Tests.TrenDuoi;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// A kind of round that fails no longer stops the compaction for good (docs/THIET-KE-VONG-DOI-DU-LIEU.md §16.5, V557). Before it, a kind
/// after the slots that failed — or a run stopped after the slots — left the slots' batches committed and no run finished: the slot days
/// the batches had reached were still "raw" by the newest finished run's mark, the reconciliation found them short of what their summary
/// said, and every later run was refused over books that did not reconcile (shown on pg-test, 2026-12-12). Now the slot days count the
/// slots' own batches, a kind that fails stops alone and the run ends partly, and the next run marks a dead run abandoned.
/// </summary>
public sealed class CompactionIsolationTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    /// <summary>A lock no game takes, which a trigger of the tests waits on while a test holds it.</summary>
    private const long Held = 4242;

    /// <summary>Thần Tài's grid of five Aces on its middle row, as a spin's <c>sbs</c>: line 1 pays.</summary>
    private static readonly short[] FiveAces = [7, 6, 8, 8, 8, 5, 5, 5, 5, 5, 7, 6, 8, 8, 8];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Trên Dưới's batch fails (a trigger of the tests refuses its delete): its kind stops alone — the slots before it went, the X2
    /// gambles after it go — the run ends partly naming it, not finished, and the books reconcile. The next run, the kind still broken,
    /// is done partly again — not refused; mended, the run after it takes the kind and finishes. No balance moves.
    /// </summary>
    [Fact]
    public async Task A_kind_that_fails_after_the_slots_stops_alone_and_the_run_ends_partly()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PlayAsync(db);
        await world.AsOwnerAsync("""
            CREATE FUNCTION game.tests_break_trenduoi() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'the tests break trenduoi' USING ERRCODE = 'P0001'; END $$;
            CREATE TRIGGER tests_break_trenduoi BEFORE DELETE ON game.trenduoi_session FOR EACH ROW EXECUTE FUNCTION game.tests_break_trenduoi();
            """);
        var balances = await world.BalancesAsync();

        var first = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(first.Verdict == CompactionVerdict.DonePartly, $"{first.Verdict}: {first.Refusal} {string.Join("; ", first.After?.FirstBooksViolations ?? [])}");
        var slots = Kind(first, LedgerReferenceKind.SlotSpin);
        Assert.Equal((4L, (string?)null), (slots.Rounds, slots.Failed));
        var trenduoi = Kind(first, LedgerReferenceKind.TrenDuoiSession);
        Assert.Equal((0, 0L), (trenduoi.Batches, trenduoi.Rounds));
        Assert.Equal("P0001 the tests break trenduoi", trenduoi.Failed);
        var x2 = Kind(first, LedgerReferenceKind.SlotGamble);
        Assert.Equal((1L, (string?)null), (x2.Rounds, x2.Failed));
        Assert.Equal(["trenduoi"], first.FailedKinds.Select(k => k.Game));
        Assert.NotNull(first.RunId);
        Assert.Null(first.CompactedUntil);
        Assert.True(first.After!.BooksClean);
        Assert.Empty(first.Abandoned);
        Assert.Equal("ended 1 {trenduoi} finished False until False", await RunOfAsync(db, first.RunId!.Value));
        Assert.Equal(
            $"4 {first.RunId} trenduoi rounds stopped after 0 batches — P0001 the tests break trenduoi",
            await AttemptAsync(db));
        Assert.Equal(balances, await world.BalancesAsync());

        // Still broken: done partly again, never refused over books that do not reconcile — said by the command, exit 2.
        var output = new StringWriter(CultureInfo.InvariantCulture);
        var errors = new StringWriter(CultureInfo.InvariantCulture);
        Assert.Equal(CompactionCommand.DonePartly, await CompactionCommand.RunAsync(world.Compactor(), ["--by", "the tests"], output, errors, Ct));
        var line = JsonNode.Parse(output.ToString())!;
        Assert.Equal("done PARTLY", (string?)line["outcome"]);
        var said = line["compacted"]!.AsArray().Single(kind => (string?)kind!["game"] == "trenduoi")!;
        Assert.Equal("P0001 the tests break trenduoi", (string?)said["failed"]);
        Assert.Null(line["compacted"]!.AsArray().Single(kind => (string?)kind!["game"] == "slots")!["failed"]);
        Assert.Null(line["compacted_until"]);
        Assert.Contains("done PARTLY — the trenduoi rounds stopped after 0 batches, and no more of them: P0001 the tests break trenduoi", errors.ToString(), StringComparison.Ordinal);
        var second = (long)line["run"]!;
        Assert.Equal("ended 1 {trenduoi} finished False until False", await RunOfAsync(db, second));

        // Mended: the kind goes, the run finishes.
        await world.AsOwnerAsync("DROP TRIGGER tests_break_trenduoi ON game.trenduoi_session");
        var third = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(third.Verdict == CompactionVerdict.Done, $"{third.Verdict}: {third.Refusal} {string.Join("; ", third.Before?.FirstBooksViolations ?? [])}");
        Assert.Equal((1L, (string?)null), (Kind(third, LedgerReferenceKind.TrenDuoiSession).Rounds, Kind(third, LedgerReferenceKind.TrenDuoiSession).Failed));
        Assert.NotNull(third.CompactedUntil);
        Assert.Equal("ended   finished True until True", await RunOfAsync(db, third.RunId!.Value));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.compaction_run WHERE finished_at IS NULL AND ended_at IS NULL"));
        Assert.Equal(balances, await world.BalancesAsync());
    }

    /// <summary>
    /// A run stopped (cancelled) while Trên Dưới's batch waits — after the slots went: it stops at once, its run left open, its attempt
    /// failed. The next run marks it abandoned before anything, finds the books clean — the slot days its batches reached are no longer
    /// called raw — and goes to its end.
    /// </summary>
    [Fact]
    public async Task A_run_stopped_after_the_slots_is_abandoned_by_the_next_which_goes_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PlayAsync(db);
        await world.AsOwnerAsync($"""
            CREATE FUNCTION game.tests_hold_trenduoi() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN PERFORM pg_advisory_xact_lock({Held}); RETURN OLD; END $$;
            CREATE TRIGGER tests_hold_trenduoi BEFORE DELETE ON game.trenduoi_session FOR EACH ROW EXECUTE FUNCTION game.tests_hold_trenduoi();
            """);
        var balances = await world.BalancesAsync();

        await using var holder = await db.Admin.OpenConnectionAsync(Ct);
        await using (var hold = new NpgsqlCommand($"SELECT pg_advisory_lock({Held})", holder))
        {
            await hold.ExecuteNonQueryAsync(Ct);
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var running = world.Compactor().RunAsync("the tests", dryRun: false, stop.Token);
        await LockWaits.UntilOneAsync(db, Ct);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        await using (var free = new NpgsqlCommand($"SELECT pg_advisory_unlock({Held})", holder))
        {
            await free.ExecuteNonQueryAsync(Ct);
        }

        var stopped = await db.ScalarAsync<long>("SELECT max(id) FROM ledger.compaction_run");
        Assert.Equal("ended   finished False until False", await RunOfAsync(db, stopped));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.compaction_batch WHERE run_id = {stopped} AND reference_kind = 15"));
        Assert.Equal($"6 {stopped} OperationCanceledException", await AttemptAsync(db));

        var next = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(next.Verdict == CompactionVerdict.Done, $"{next.Verdict}: {next.Refusal} {string.Join("; ", next.Before?.FirstBooksViolations ?? [])}");
        Assert.Equal([stopped], next.Abandoned);
        Assert.Equal("ended 2  finished False until False", await RunOfAsync(db, stopped));
        Assert.Equal((1L, (string?)null), (Kind(next, LedgerReferenceKind.TrenDuoiSession).Rounds, Kind(next, LedgerReferenceKind.TrenDuoiSession).Failed));
        Assert.Equal("ended   finished True until True", await RunOfAsync(db, next.RunId!.Value));
        Assert.Equal(balances, await world.BalancesAsync());
    }

    /// <summary>
    /// The database's side (V557): a run ends partly naming 1 to 30 distinct kinds, once, and only while open; a run ended so never
    /// finishes; only the session that holds the compaction's lock marks the open runs abandoned — every open one, none other.
    /// </summary>
    [Fact]
    public async Task A_run_ends_partly_once_while_open_and_only_the_locks_holder_marks_runs_abandoned()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var cutoff = DateTimeOffset.UtcNow.AddDays(-40);
        var partly = await StartAsync(db, cutoff);
        var open = await StartAsync(db, cutoff);
        var finished = await StartAsync(db, cutoff);
        await ExecuteAsync(db.App, $"SELECT ledger.finish_compaction({finished})");

        foreach (var names in new[] { "'{}'::text[]", "NULL::text[]", "'{Slots}'", "'{slots,slots}'", "'{\"\"}'", "'{\"a b\"}'", $"'{{{new string('a', 31)}}}'", "'{{a},{b}}'::text[]" })
        {
            Assert.Equal("LDG07", (await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db.App, $"SELECT ledger.end_compaction({partly}, {names})"))).SqlState);
        }

        await ExecuteAsync(db.App, $"SELECT ledger.end_compaction({partly}, '{{slots,x2}}')");
        Assert.Equal("ended 1 {slots,x2} finished False until False", await RunOfAsync(db, partly));
        Assert.Equal("LDG07", (await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db.App, $"SELECT ledger.end_compaction({partly}, '{{slots}}')"))).SqlState);
        Assert.Equal("LDG07", (await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db.App, $"SELECT ledger.end_compaction({finished}, '{{slots}}')"))).SqlState);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db.App, $"SELECT ledger.finish_compaction({partly})"));
        Assert.Equal(("23514", "ck_compaction_run_ended"), (refused.SqlState, refused.ConstraintName));

        // Without the lock: refused, nothing marked. With it, on the same connection: every open run, once.
        await using var connection = await db.App.OpenConnectionAsync(Ct);
        Assert.Equal("LDG07", (await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync<long[]>(connection, "SELECT ledger.abandon_compactions()"))).SqlState);
        Assert.Equal("ended   finished False until False", await RunOfAsync(db, open));
        Assert.True(await ScalarAsync<bool>(connection, $"SELECT pg_try_advisory_lock({LedgerCompactor.LockKey})"));
        Assert.Equal([open], await ScalarAsync<long[]>(connection, "SELECT ledger.abandon_compactions()"));
        Assert.Empty(await ScalarAsync<long[]>(connection, "SELECT ledger.abandon_compactions()"));
        Assert.Equal("ended 2  finished False until False", await RunOfAsync(db, open));
        Assert.Equal("ended 1 {slots,x2} finished False until False", await RunOfAsync(db, partly));
        Assert.Equal("ended   finished True until True", await RunOfAsync(db, finished));
    }

    /// <summary>
    /// V557's report.build_slot_day is V472's but for its block — the slots' own batches refuse a day they reached — read from what the
    /// migrations send. V557 is never edited once production has it: a later change goes in a migration after it, and this test learns it.
    /// </summary>
    [Fact]
    public void The_slot_day_builder_is_the_one_before_it_but_for_the_slots_batches()
    {
        var defining = new Regex(@"CREATE\s+(?:OR\s+REPLACE\s+)?FUNCTION\s+report\.build_slot_day\(", RegexOptions.CultureInvariant);
        var definitions = DefinitionsOf(defining);
        Assert.Equal(["20261122002000_SlotDay", "20261211110000_CompactionPartialRuns"], definitions.Select(d => d.Id));

        var block = new Regex(@"    -- slots' batches \(V557\): begin\n.*?    -- slots' batches \(V557\): end\n\n", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        var function = BodyOf(KeptJackpotPopTests.FunctionOf(definitions[1].Sql, defining));
        Assert.Single(block.Matches(function));
        var expected = BodyOf(KeptJackpotPopTests.FunctionOf(definitions[0].Sql, defining));
        var actual = block.Replace(function, string.Empty);
        var from = Enumerable.Range(0, Math.Min(expected.Length, actual.Length)).FirstOrDefault(i => expected[i] != actual[i], Math.Min(expected.Length, actual.Length));
        Assert.True(
            expected == actual,
            $"V557's report.build_slot_day differs from V472's outside the slots' batches block, from character {from}: " +
            $"\"{actual.Substring(from, Math.Min(80, actual.Length - from))}\" where V472 has \"{expected.Substring(from, Math.Min(80, expected.Length - from))}\".");

        // From its name on: V472 creates the function, V557 replaces it.
        static string BodyOf(string definition) => definition[definition.IndexOf("report.build_slot_day(", StringComparison.Ordinal)..];
    }

    /// <summary>
    /// V557's game.slot_admin_stats is V473's but for the two places that say where a day with no build is read from: the horizon reads the
    /// slots' own batches too, and a day is read raw only short of them — the same horizon as the builder's. Nothing else of it changed.
    /// </summary>
    [Fact]
    public void The_slot_statistics_are_the_ones_before_them_but_for_the_slots_batches()
    {
        var defining = new Regex(@"CREATE\s+(?:OR\s+REPLACE\s+)?FUNCTION\s+game\.slot_admin_stats\(", RegexOptions.CultureInvariant);
        var definitions = DefinitionsOf(defining);
        Assert.Equal(["20261122003000_SlotAdminStats", "20261211110000_CompactionPartialRuns"], definitions.Select(d => d.Id));

        var expected = BodyOf(KeptJackpotPopTests.FunctionOf(definitions[0].Sql, defining));
        foreach (var (before, after) in new[]
        {
            (
                "        SELECT coalesce(max(r.compacted_until), '-infinity'::timestamptz) AS compacted FROM ledger.compaction_run AS r\n",
                "        SELECT coalesce(max(r.compacted_until), '-infinity'::timestamptz) AS compacted,\n" +
                "               coalesce((SELECT max(x.ended_until) FROM ledger.compaction_batch AS x WHERE x.reference_kind IN (15, 19, 25)),\n" +
                "                        '-infinity'::timestamptz) AS reached\n" +
                "          FROM ledger.compaction_run AS r\n"
            ),
            ("WHEN u.since >= h.compacted THEN 'raw'", "WHEN u.since >= h.compacted AND u.since > h.reached THEN 'raw'"),
        })
        {
            Assert.Single(Regex.Matches(expected, Regex.Escape(before)));
            expected = expected.Replace(before, after, StringComparison.Ordinal);
        }

        var actual = BodyOf(KeptJackpotPopTests.FunctionOf(definitions[1].Sql, defining));
        var from = Enumerable.Range(0, Math.Min(expected.Length, actual.Length)).FirstOrDefault(i => expected[i] != actual[i], Math.Min(expected.Length, actual.Length));
        Assert.True(
            expected == actual,
            $"V557's game.slot_admin_stats differs from V473's outside its horizon, from character {from}: " +
            $"\"{actual.Substring(from, Math.Min(80, actual.Length - from))}\" where V473 has \"{expected.Substring(from, Math.Min(80, expected.Length - from))}\".");

        // From its name on: V473 creates the function, V557 replaces it.
        static string BodyOf(string definition) => definition[definition.IndexOf("game.slot_admin_stats(", StringComparison.Ordinal)..];
    }

    /// <summary>The migrations that define a function — its <paramref name="defining"/> statement — in their order, with what they send.</summary>
    private static List<(string Id, string Sql)> DefinitionsOf(Regex defining) =>
    [
        .. typeof(EmbeddedSql).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(Migration)) && !type.IsAbstract)
            .Select(type => (Id: type.GetCustomAttribute<MigrationAttribute>()?.Id, Type: type))
            .Where(migration => migration.Id is not null)
            .Select(migration => (Id: migration.Id!, Sql: KeptJackpotPopTests.SqlOf(migration.Type)))
            .Where(migration => defining.IsMatch(migration.Sql))
            .OrderBy(migration => migration.Id, StringComparer.Ordinal),
    ];

    /// <summary>
    /// The compaction world, four Kim Cương spins (the slots), two lost Trên Dưới sessions and two Thần Tài wins gambled and lost (two
    /// more spins, and the X2 gambles, after Trên Dưới; each game's newest spin and gamble stay), 40 days old; every slot day of the spins
    /// built, the books clean.
    /// </summary>
    private static async Task<CompactionWorld> PlayAsync(TestDatabase db)
    {
        var world = await CompactionWorld.PlayAsync(db);
        var slots = await SlotWorld.CreateAsync(db, Ct);
        var spinner = await slots.Players.PlayerAsync(Funds, Ct);
        for (var i = 0; i < 4; i++)
        {
            Assert.NotNull((await slots.SpinAsync(spinner, SlotMachines.KimCuongAnyTwoGid, 100, SlotWorld.OneLine, Ct)).Taken);
        }

        var trenduoi = await TrenDuoiWorld.CreateAsync(db, Ct);
        for (var i = 0; i < 2; i++)
        {
            var (loser, watch, session) = await trenduoi.OpenAsync(1_000_000, 1_000, 32, 28, Ct);
            await trenduoi.GuessAsync(session.SessionId, loser.Id, watch, Direction.Up, Ct);
        }

        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(SlotMachines.ThanTaiWildPopsGid, open: true, "the tests", "open for the tests", Ct));
        var gambles = new SlotGambleStore(db.App, db.Ledger, TimeProvider.System, new Losses(), SlotWorld.SignUpClosed, TimeSpan.Zero);
        for (var i = 0; i < 2; i++)
        {
            var player = await slots.Players.PlayerAsync(Funds, Ct);
            await slots.OrderAsync(player, SlotMachines.ThanTaiWildPopsGid, FiveAces, Ct);
            Assert.True((await slots.SpinAsync(player, SlotMachines.ThanTaiWildPopsGid, 100, [.. Enumerable.Range(0, 25)], Ct)).Taken!.Paid > 0);
            var order = new SlotGambleOrder(await gambles.NextGambleIdAsync(Ct), player.Id, player.LoginId, SlotMachines.ThanTaiWildPopsGid);
            Assert.False((await gambles.PickAsync(order, Ct)).Picked!.Won);
        }

        await world.AgeAsync(TimeSpan.FromDays(40));
        var calendar = CompactionWorld.Calendar;
        var builder = new SlotDayBuilder(db.App, calendar, TimeProvider.System, NullLogger<SlotDayBuilder>.Instance);
        var first = calendar.BusinessDayOf(await db.ScalarAsync<DateTime>("SELECT min(created_at) FROM game.slot_spin"));
        var last = calendar.BusinessDayOf(await db.ScalarAsync<DateTime>("SELECT max(created_at) FROM game.slot_spin"));
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            Assert.NotNull(await builder.BuildAsync(day, calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), Ct));
        }

        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
        return world;
    }

    private static CompactedRounds Kind(CompactionSummary summary, short kind) => summary.Compacted.Single(k => k.ReferenceKind == kind);

    /// <summary>A run as "ended [1|2] [its failed kinds] finished [bool] until [bool]".</summary>
    private static Task<string> RunOfAsync(TestDatabase db, long run) => db.ScalarAsync<string>(
        $"""
        SELECT format('ended %s %s finished %s until %s', coalesce(r.ended_as::text, ''), coalesce(r.failed_kinds::text, ''),
                      CASE WHEN r.finished_at IS NULL THEN 'False' ELSE 'True' END, CASE WHEN r.compacted_until IS NULL THEN 'False' ELSE 'True' END)
               || CASE WHEN (r.ended_at IS NULL) <> (r.ended_as IS NULL) THEN ' ended_at disagrees' ELSE '' END
          FROM ledger.compaction_run AS r WHERE r.id = {run}
        """);

    /// <summary>The newest attempt as "verdict run why".</summary>
    private static Task<string> AttemptAsync(TestDatabase db) => db.ScalarAsync<string>(
        "SELECT format('%s %s %s', a.verdict, a.run_id, a.why) FROM report.compaction_attempt AS a ORDER BY a.id DESC LIMIT 1");

    private static async Task<long> StartAsync(TestDatabase db, DateTimeOffset cutoff)
    {
        await using var command = db.App.CreateCommand("SELECT ledger.start_compaction('the tests', $1)");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = cutoff });
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task ExecuteAsync(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>X2's picks, every one lost.</summary>
    private sealed class Losses : global::Games.Slots.IRandomSource
    {
        public int NextBelow(int exclusiveMax) => 1 % exclusiveMax;
    }
}
