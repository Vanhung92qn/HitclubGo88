using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Games.BanCa;
using Games.BanCa.ThiemThu;
using Games.Slots.Cc30;
using Games.Slots.MiniPoker;
using Games.Slots.NaTra;
using Games.Slots.ThanTai.Classic;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.BanCa;
using Platform.Ledger.Tests.Cc30Slot;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Slots;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// The jackpot histories that read rows P7b deletes (V509, docs/THIET-KE-VONG-DOI-DU-LIEU.md §5.5, step 10): the slots'
/// (game.slot_spin), the cc30 slots' (game.cc30_slot_step) and Bắn Cá's (game.banca_pop). A batch keeps its pops in its own
/// transaction, before it deletes them, so each history reads the same, page by page, before and after — every field, the instant
/// of its source row among them, pages that span what went and what stayed, a kept pop between two that stayed and one that stayed
/// between two kept, an operator's pops and drawn ones. A pop kept twice refuses its batch; only the compaction writes what it
/// keeps; and the function that keeps them is the one before it but for that.
/// </summary>
public sealed class KeptJackpotPopTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    /// <summary>2-3-4-5-6 of one suit: a straight flush without a jack, Mini Poker's biggest win that does not pop.</summary>
    private static readonly short[] LowStraightFlush = [6, 10, 14, 18, 22];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_slots_pop_history_reads_the_same_before_and_after_its_spins_go()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var slots = await SlotWorld.CreateAsync(db, Ct);
        await slots.OpenAsync(ThanTaiClassicMachine.Gid, Ct);
        var player = await slots.Players.PlayerAsync(Funds, Ct);
        var bot = await slots.BotAsync(Funds, Ct);

        // The crowd the virtual boards draw their names from (V350 left the boards on): each history read with them as well.
        for (var i = 0; i < 3; i++)
        {
            var name = await slots.Players.PlayerAsync(0, Ct);
            Assert.Equal(1L, await db.ScalarAsync<long>($"WITH marked AS (UPDATE identity.player SET kind = 3 WHERE id = {name.Id} RETURNING 1) SELECT count(*) FROM marked"));
        }

        // Spins older than the limit, then the same again younger: a page spans the spins P7b takes and the ones it leaves.
        await PlayEverySpinAsync(slots, player, bot);
        var agedSpins = await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin");
        Assert.Equal(4L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin WHERE jackpot_won > 0"));
        await world.AgeAsync(Forty);

        // The edge as it can fall (a spin's id is taken before its transaction): of the two aged Mini Poker pops the older id stayed,
        // a kept pop above it and the young ones; the newer was drawn — no operator's order behind it at all: the copy picks pops,
        // not orders.
        var agedPops = (await db.ScalarAsync<string>(
            $"SELECT string_agg(id::text, ',' ORDER BY id) FROM game.slot_spin WHERE game_id = {MiniPokerMachine.Gid} AND jackpot_won > 0")).Split(',');
        Assert.Equal(2, agedPops.Length);
        await world.AsOwnerAsync($"UPDATE game.slot_spin SET created_at = clock_timestamp() WHERE id = {agedPops[0]}");
        await world.AsOwnerAsync($"""
            UPDATE game.slot_spin SET outcome_from = 1 WHERE id = {agedPops[1]};
            DELETE FROM game.slot_force WHERE applied_spin_id = {agedPops[1]};
            """);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_force WHERE applied_spin_id = {agedPops[1]}"));
        await PlayEverySpinAsync(slots, player, bot);

        var clock = new SetClock(TimeProvider.System.GetUtcNow());
        var real = new SlotHistoryStore(db.App);
        var virtualToo = new SlotHistoryStore(db.App, new SlotVirtualBoards(db.App, clock, CompactionWorld.Calendar));
        short[] games = [MiniPokerMachine.Gid, ThanTaiClassicMachine.Gid];
        var before = new List<string>();
        foreach (var game in games)
        {
            before.Add(await SlotHistoryAsync(real, game));
            before.Add(await SlotHistoryAsync(virtualToo, game));
        }

        Assert.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{MiniPokerMachine.Gid} 4 | "), before[0], StringComparison.Ordinal);
        Assert.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{ThanTaiClassicMachine.Gid} 4 | "), before[2], StringComparison.Ordinal);
        Assert.NotEqual(before[2], before[3]);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal(agedSpins - 1, summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.SlotSpin).Rounds);
        // The aged pops went with their spins and stayed as the batches that took them kept them; not one other spin was kept.
        Assert.Equal(5L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin WHERE jackpot_won > 0"));
        Assert.Equal(3L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.slot_pop_kept AS k JOIN ledger.compaction_batch AS b ON b.id = k.batch_id WHERE b.reference_kind = {LedgerReferenceKind.SlotSpin}"));
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_pop_kept"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin AS s JOIN game.slot_pop_kept AS k ON k.spin_id = s.id"));
        Assert.Equal(agedPops[1], await db.ScalarAsync<string>($"SELECT spin_id::text FROM game.slot_pop_kept WHERE game_id = {MiniPokerMachine.Gid}"));
        Assert.True(await db.ScalarAsync<bool>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT (SELECT max(id) FROM game.slot_spin WHERE game_id = {MiniPokerMachine.Gid} AND jackpot_won > 0) > {agedPops[1]}
               AND {agedPops[1]} > (SELECT min(id) FROM game.slot_spin WHERE game_id = {MiniPokerMachine.Gid} AND jackpot_won > 0)
            """)));

        var after = new List<string>();
        foreach (var game in games)
        {
            after.Add(await SlotHistoryAsync(real, game));
            after.Add(await SlotHistoryAsync(virtualToo, game));
        }

        Assert.Equal(before, after);
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    [Fact]
    public async Task A_cc30_slots_pop_history_reads_the_same_before_and_after_its_sessions_go()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var game = await Cc30SlotWorld.CreateAsync(db, Ct);

        // Three pops, one after the other; a session that pays nothing and one that plays Đại Chiến out; the newest, which P7b
        // keeps whatever its age.
        var first = await PickAsync(game, JackpotTier.Mini);
        var middle = await PickAsync(game, JackpotTier.Minor);
        var third = await PickAsync(game, JackpotTier.Mini);
        var loser = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(loser, NaTraOrders.Nothing, null);
        Assert.True((await game.SpinAsync(loser, "55", Ct)).Finished);
        var fighter = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(fighter, NaTraOrders.FreeOption, null);
        await game.SpinAsync(fighter, "55", Ct);
        await game.PlayOutAsync(fighter, 1, Ct);
        var last = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(last, NaTraOrders.Nothing, null);
        await game.SpinAsync(last, "11", Ct);
        await world.AgeAsync(Forty);

        // The middle pop's session finished only now: it stays, between two pops that go — the history has to mix what it kept
        // with what stayed, not lay one after the other.
        await world.AsOwnerAsync($"UPDATE game.cc30_slot_session SET finished_at = clock_timestamp() WHERE id = {middle}");
        // The first pop drawn — no operator's order behind it at all: the copy picks pops, not orders.
        await world.AsOwnerAsync($"""
            UPDATE game.cc30_slot_session SET outcome_from = 1 WHERE id = {first};
            DELETE FROM game.cc30_slot_force WHERE applied_session_id = {first};
            """);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_force WHERE applied_session_id = {first}"));
        var kept = await db.ScalarAsync<string>(
            $"SELECT string_agg(DISTINCT session_id::text, ',') FROM game.cc30_slot_step WHERE jackpot_tier IS NOT NULL AND session_id <> {middle}");
        Assert.Contains(first.ToString(CultureInfo.InvariantCulture), kept.Split(','));
        Assert.Contains(third.ToString(CultureInfo.InvariantCulture), kept.Split(','));

        var history = new Cc30SlotHistoryStore(db.App);
        JackpotTier[][] asked = [[JackpotTier.Mini, JackpotTier.Minor, JackpotTier.Major, JackpotTier.Grand], [JackpotTier.Mini], [JackpotTier.Minor, JackpotTier.Grand], [JackpotTier.Grand]];
        var before = new List<string>();
        foreach (var tiers in asked)
        {
            before.Add(await Cc30HistoryAsync(history, tiers));
        }

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal(kept, await db.ScalarAsync<string>(
            $"SELECT string_agg(DISTINCT k.session_id::text, ',') FROM game.cc30_slot_pop_kept AS k JOIN ledger.compaction_batch AS b ON b.id = k.batch_id WHERE b.reference_kind = {LedgerReferenceKind.Cc30SlotSession}"));
        Assert.Equal(middle.ToString(CultureInfo.InvariantCulture), await db.ScalarAsync<string>("SELECT string_agg(session_id::text, ',') FROM game.cc30_slot_step WHERE jackpot_tier IS NOT NULL"));
        Assert.True(await db.ScalarAsync<bool>(
            """
            SELECT (SELECT max(created_at) FROM game.cc30_slot_pop_kept) > (SELECT created_at FROM game.cc30_slot_step WHERE jackpot_tier IS NOT NULL)
               AND (SELECT created_at FROM game.cc30_slot_step WHERE jackpot_tier IS NOT NULL) > (SELECT min(created_at) FROM game.cc30_slot_pop_kept)
            """));

        var after = new List<string>();
        foreach (var tiers in asked)
        {
            after.Add(await Cc30HistoryAsync(history, tiers));
        }

        Assert.Equal(before, after);
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    [Fact]
    public async Task Ban_cas_pop_history_reads_the_same_before_and_after_its_sessions_go()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var game = await BanCaWorld.CreateAsync(db, Ct);

        // Three dragon pops, one after the other: the middle one's session plays on, the other two close and go; a frog's critical
        // shot in the other room, its session closed. A session that only fished, and the newest, which P7b keeps.
        var first = await DragonPopAsync(game);
        var middle = await DragonPopAsync(game);
        var third = await DragonPopAsync(game);
        var frog = await FrogPopAsync(game);
        await game.Store.CloseAsync(first, Ct);
        await game.Store.CloseAsync(third, Ct);
        await game.Store.CloseAsync(frog, Ct);
        var desk = await game.DeskAsync(Ct);
        var (_, fisher) = await game.OpenAsync(Funds, desk.Id, 0, Ct);
        await game.WriteAsync(BanCaWorld.Batch(fisher, desk, 1, shots: [new(1, 100), new(2, 100)]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(fisher, desk, 2, hits: [new(1, 11, Ten, 10), new(2, 12, Ten, 0)]), Ct);
        await game.Store.CloseAsync(fisher.SessionId, Ct);
        var other = await game.DeskAsync(Ct);
        var (_, newest) = await game.OpenAsync(Funds, other.Id, 0, Ct);
        await game.Store.CloseAsync(newest.SessionId, Ct);
        await world.AgeAsync(Forty);

        long[][] levels = [[], [Bullet], [2_000]];
        RoomKind[] rooms = [RoomKind.Dragon, RoomKind.Frog];
        var before = new List<string>();
        foreach (var room in rooms)
        {
            foreach (var bets in levels)
            {
                before.Add(await BanCaHistoryAsync(game.Store, room, bets));
            }
        }

        Assert.StartsWith(" 3 | ", before[0], StringComparison.Ordinal);
        Assert.StartsWith(" 1 | ", before[3], StringComparison.Ordinal);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"{first},{third},{frog}"),
            await db.ScalarAsync<string>(
                $"SELECT string_agg(k.session_id::text, ',' ORDER BY k.pop_id) FROM game.banca_pop_kept AS k JOIN ledger.compaction_batch AS b ON b.id = k.batch_id WHERE b.reference_kind = {LedgerReferenceKind.BanCaSession}"));
        Assert.Equal(middle.ToString(CultureInfo.InvariantCulture), await db.ScalarAsync<string>("SELECT string_agg(session_id::text, ',') FROM game.banca_pop"));
        Assert.True(await db.ScalarAsync<bool>(
            """
            SELECT (SELECT max(pop_id) FROM game.banca_pop_kept WHERE room_kind = 3) > (SELECT id FROM game.banca_pop)
               AND (SELECT id FROM game.banca_pop) > (SELECT min(pop_id) FROM game.banca_pop_kept WHERE room_kind = 3)
            """));

        var after = new List<string>();
        foreach (var room in rooms)
        {
            foreach (var bets in levels)
            {
                after.Add(await BanCaHistoryAsync(game.Store, room, bets));
            }
        }

        Assert.Equal(before, after);
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    /// <summary>
    /// A pop kept already breaks the primary key the batch's copy runs into: nothing of the batch is done, its spin stays. The slots
    /// stop there, alone: the run ends partly, naming them and the key (B3, V557).
    /// </summary>
    [Fact]
    public async Task A_pop_kept_twice_refuses_its_batch_whole()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var slots = await SlotWorld.CreateAsync(db, Ct);
        var player = await slots.Players.PlayerAsync(Funds, Ct);
        await slots.OrderAsync(player, MiniPokerMachine.Gid, null, Ct);
        var pop = (await slots.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken!;
        Assert.True(pop.Jackpot);
        await slots.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct);
        await world.AgeAsync(Forty);
        await slots.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct);

        // As if it were kept already while its spin stayed: a row no role of the platform can write — no batch named, the owner
        // writing with the foreign keys' triggers off.
        await world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture, $"""
            INSERT INTO game.slot_pop_kept (spin_id, game_id, player_id, stake, jackpot_won, symbols, created_at, batch_id)
            SELECT s.id, s.game_id, s.player_id, s.stake, s.jackpot_won, s.symbols, s.created_at, 0
              FROM game.slot_spin AS s WHERE s.id = {pop.SpinId}
            """));

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.DonePartly, summary.Verdict);
        var stopped = Assert.Single(summary.FailedKinds);
        Assert.Equal(("slots", 0), (stopped.Game, stopped.Batches));
        Assert.Equal($"{PostgresErrorCodes.UniqueViolation} duplicate key value violates unique constraint \"slot_pop_kept_pkey\"", stopped.Failed);
        Assert.Equal(3L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_spin WHERE game_id = {MiniPokerMachine.Gid}"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_pop_kept"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.compaction_batch WHERE reference_kind = {LedgerReferenceKind.SlotSpin}"));
    }

    /// <summary>The histories read what is kept; only the compaction writes it, and the runtime role neither adds, changes nor takes a pop.</summary>
    [Fact]
    public async Task Only_the_compaction_writes_the_kept_pops()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        foreach (var table in new[] { "game.slot_pop_kept", "game.cc30_slot_pop_kept", "game.banca_pop_kept" })
        {
            Assert.True(await db.ScalarAsync<bool>($"SELECT has_table_privilege('platform_app', '{table}', 'SELECT')"), table);
            Assert.True(await db.ScalarAsync<bool>($"SELECT has_table_privilege('ledger_compactor', '{table}', 'INSERT')"), table);
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_table_privilege('platform_app', '{table}', 'INSERT')"), table);
            foreach (var role in new[] { "platform_app", "ledger_compactor" })
            {
                foreach (var privilege in new[] { "UPDATE", "DELETE", "TRUNCATE" })
                {
                    Assert.False(await db.ScalarAsync<bool>($"SELECT has_table_privilege('{role}', '{table}', '{privilege}')"), $"{role} {privilege} {table}");
                }
            }

            foreach (var sql in new[] { $"INSERT INTO {table} DEFAULT VALUES", $"UPDATE {table} SET batch_id = batch_id", $"DELETE FROM {table}" })
            {
                await using var command = db.App.CreateCommand(sql);
                var denied = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
            }
        }
    }

    /// <summary>
    /// V509 redefines ledger.compact_rounds as the definition before it, but for its block of the kept pops. Every migration is read in
    /// the order EF applies them — by its id, which is not the order of the V numbers (V241 and V251 run before V231) — with the SQL it
    /// sends, and the definitions found by their CREATE: the one before V509's is whichever that order puts there. A later definition
    /// carries the block on: its own test (V555's, LoDeCompactionTests) compares it with V509's.
    /// </summary>
    [Fact]
    public void The_compaction_function_is_the_one_before_it_but_for_the_kept_pops()
    {
        var defining = CompactRoundsDefinition;
        var definitions = CompactRoundsDefinitions();

        // The scan sees the migrations: the first definition (V016) and the one this test was written against (V357) are among them.
        Assert.Contains(definitions, d => d.Id == "20261013120000_LedgerCompaction");
        Assert.Contains(definitions, d => d.Id == "20261112172000_LiveCompaction");
        var at = definitions.FindIndex(d => d.Id == "20261125109000_KeptJackpotPops");
        Assert.True(at > 0);
        var newest = definitions[at];
        var before = definitions[at - 1];

        var block = new Regex(@"    -- pops kept \(V509\): begin\n.*?    -- pops kept \(V509\): end\n\n", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        var function = FunctionOf(newest.Sql, defining);
        Assert.Single(block.Matches(function));
        var expected = FunctionOf(before.Sql, defining);
        var actual = block.Replace(function, string.Empty);
        var from = Enumerable.Range(0, Math.Min(expected.Length, actual.Length)).FirstOrDefault(i => expected[i] != actual[i], Math.Min(expected.Length, actual.Length));
        Assert.True(
            expected == actual,
            $"V509's ledger.compact_rounds differs from {before.Id}'s outside the kept pops' block, from character {from}: " +
            $"\"{actual.Substring(from, Math.Min(80, actual.Length - from))}\" where {before.Id} has \"{expected.Substring(from, Math.Min(80, expected.Length - from))}\". " +
            "Never edit V509 once production has it: a change to the function goes in a migration after it, the block with it, and this test learns it.");
    }

    /// <summary>A migration's CREATE of ledger.compact_rounds.</summary>
    internal static readonly Regex CompactRoundsDefinition = new(
        @"CREATE\s+(?:OR\s+REPLACE\s+)?FUNCTION\s+""?ledger""?\s*\.\s*""?compact_rounds""?\s*\(",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>Every migration that defines ledger.compact_rounds, with the SQL it sends, in the order EF applies them (by id).</summary>
    internal static List<(string Id, string Sql)> CompactRoundsDefinitions() =>
        typeof(EmbeddedSql).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(Migration)) && !type.IsAbstract)
            .Select(type => (Id: type.GetCustomAttribute<MigrationAttribute>()?.Id, Type: type))
            .Where(migration => migration.Id is not null)
            .Select(migration => (Id: migration.Id!, Sql: SqlOf(migration.Type)))
            .Where(migration => CompactRoundsDefinition.IsMatch(migration.Sql))
            .OrderBy(migration => migration.Id, StringComparer.Ordinal)
            .ToList();

    /// <summary>What a migration sends, as EF builds it: the SQL of its operations, one after the other.</summary>
    internal static string SqlOf(Type type)
    {
        var migration = (Migration)Activator.CreateInstance(type)!;
        migration.ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL";
        return string.Join('\n', migration.UpOperations.OfType<SqlOperation>().Select(operation => operation.Sql))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    /// <summary>A script's one definition of the function: from its CREATE to the end of its body.</summary>
    internal static string FunctionOf(string script, Regex defining)
    {
        var start = Assert.Single(defining.Matches(script)).Index;
        var end = script.IndexOf("\n$$;\n", start, StringComparison.Ordinal);
        Assert.True(end > start);
        return script[start..(end + "\n$$;\n".Length)];
    }

    // -----------------------------------------------------------------------------------------------------------------------------
    // The slots
    // -----------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Every kind of spin the history has to tell from a pop, on a mini slot and on a big one: a loss, a pair of queens, a straight
    /// flush without a jack (Mini Poker's biggest win that does not pop), a bot's spins (a bot never pops) and an operator's pops
    /// (outcome_from 2, as every pop on production so far) — two of Mini Poker's, two of Thần Tài's, each by a new player there (a
    /// big slot's pop may leave free spins, which an order waits behind).
    /// </summary>
    private static async Task PlayEverySpinAsync(SlotWorld slots, TestPlayer player, TestPlayer bot)
    {
        foreach (var symbols in new[] { SlotWorld.NothingHand, SlotWorld.QueensHand, LowStraightFlush })
        {
            await slots.OrderAsync(player, MiniPokerMachine.Gid, symbols, Ct);
            Assert.False((await slots.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken!.Jackpot);
        }

        for (var i = 0; i < 2; i++)
        {
            var order = await slots.SpinOrderAsync(bot, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct) with { Bot = new SlotBotTerms(100) };
            Assert.False((await slots.Store.SpinAsync(order, Ct)).Taken!.Jackpot);
        }

        int[] lines = [.. Enumerable.Range(0, new ThanTaiClassicMachine().Lines.Count)];
        for (var i = 0; i < 2; i++)
        {
            await slots.OrderAsync(player, MiniPokerMachine.Gid, null, Ct);
            Assert.True((await slots.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken!.Jackpot);

            var popper = await slots.Players.PlayerAsync(Funds, Ct);
            await slots.OrderAsync(popper, ThanTaiClassicMachine.Gid, null, Ct);
            Assert.True((await slots.Store.SpinAsync(await slots.SpinOrderAsync(popper, ThanTaiClassicMachine.Gid, 100, lines, Ct), Ct)).Taken!.Jackpot);
        }
    }

    /// <summary>A slot's pop history read whole: its count, every page of two, one page of all — each line every field it shows.</summary>
    private static async Task<string> SlotHistoryAsync(SlotHistoryStore history, short game)
    {
        var (all, count) = await history.ReadPopsAsync(game, 5_000, 0, Ct);
        Assert.Equal(count, all.Count);
        var paged = new List<SlotRankedSpin>();
        for (var skip = 0; skip <= count; skip += 2)
        {
            var (page, total) = await history.ReadPopsAsync(game, 2, skip, Ct);
            Assert.Equal(count, total);
            paged.AddRange(page);
        }

        Assert.Equal(all, paged);
        return string.Create(CultureInfo.InvariantCulture, $"{game} {count}") + string.Concat(all.Select(pop =>
            string.Create(CultureInfo.InvariantCulture, $" | {pop.DisplayName} {pop.Stake} {pop.Paid} {pop.Description} {pop.At.UtcTicks}")));
    }

    // -----------------------------------------------------------------------------------------------------------------------------
    // The cc30 slots
    // -----------------------------------------------------------------------------------------------------------------------------

    /// <summary>A Thiên Kiếp of a new player that pops <paramref name="tier"/> at its last pick: the session's id.</summary>
    private static async Task<long> PickAsync(Cc30SlotWorld game, JackpotTier tier)
    {
        var picker = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(picker, NaTraOrders.JackpotPick, tier);
        var opened = await game.SpinAsync(picker, "35", Ct);
        var picks = await game.PlayOutAsync(picker, 0, Ct);
        Assert.Equal(tier, picks[^1].JackpotTier);
        Assert.True(picks[^1].Finished);
        return opened.SessionId;
    }

    /// <summary>A cc30 slot's pop history of these tiers read whole: every page of one, one page of all, a page past the end.</summary>
    private static async Task<string> Cc30HistoryAsync(Cc30SlotHistoryStore history, JackpotTier[] tiers)
    {
        var all = await history.PopsAsync(NaTraGame.Gid, tiers, 0, 200, Ct);
        Assert.Equal(all.Total, all.Lines.Count);
        var paged = new List<Cc30PopLine>();
        for (var from = 0; from < all.Total; from++)
        {
            var page = await history.PopsAsync(NaTraGame.Gid, tiers, from, 1, Ct);
            Assert.Equal(all.Total, page.Total);
            paged.AddRange(page.Lines);
        }

        Assert.Equal(all.Lines, paged);
        var past = await history.PopsAsync(NaTraGame.Gid, tiers, (int)all.Total + 3, 2, Ct);
        Assert.Equal((all.Total, 0), (past.Total, past.Lines.Count));
        return string.Join(',', tiers) + " " + all.Total.ToString(CultureInfo.InvariantCulture) + string.Concat(all.Lines.Select(pop =>
            string.Create(CultureInfo.InvariantCulture, $" | {pop.DisplayName} {pop.TotalBet} {pop.Amount} {pop.Tier} {pop.At.UtcTicks}")));
    }

    // -----------------------------------------------------------------------------------------------------------------------------
    // Bắn Cá
    // -----------------------------------------------------------------------------------------------------------------------------

    /// <summary>A bullet of 1 000: what the history shows as the bet.</summary>
    private const long Bullet = 1_000;

    /// <summary>A fish of ×10 (FishKinds: kind 8).</summary>
    private const int Ten = 8;

    /// <summary>A ball at the room's lowest level (2%) at a return of 96%, as BanCaBossStoreTests.</summary>
    private const int Chance = 200;

    private const int Rtp = 9_600;

    /// <summary>A new player's session on a new dragon desk: six balls, then the seventh pops the room's jackpot. The session's id.</summary>
    private static async Task<long> DragonPopAsync(BanCaWorld game)
    {
        var desk = await game.DeskAsync(RoomKind.Dragon, Ct);
        var (_, hunter) = await game.OpenAsync(Funds, desk.Id, 0, Ct);
        await game.WriteAsync(BanCaWorld.Batch(hunter, desk, 1, shots: [.. Enumerable.Range(1, 7).Select(id => new BanCaShot(id, Bullet))]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(hunter, desk, 2, hits: [.. Enumerable.Range(1, 6).Select(n => Ball(n, 900, n))]), Ct);
        Assert.Single((await game.WriteAsync(BanCaWorld.Batch(hunter, desk, 3, hits: [DragonPop(7, 900)]), Ct)).Pops);
        return hunter.SessionId;
    }

    private static BanCaHit Ball(long bulletId, long dragonId, int ordinal) =>
        new(bulletId, dragonId, FishKinds.Dragon, 0) { Award = new BanCaAward(BanCaAwardKind.Ball, ordinal, Chance, Rtp, null) };

    private static BanCaHit DragonPop(long bulletId, long dragonId) =>
        new(bulletId, dragonId, FishKinds.Dragon, 0) { Pop = new BanCaPopAsk((short)RoomKind.Dragon, BanCaPopCause.DragonBall, null) };

    /// <summary>A new player's session on a new frog desk: a critical shot at the frog's first stage pops the room's jackpot. The session's id.</summary>
    private static async Task<long> FrogPopAsync(BanCaWorld game)
    {
        var desk = await game.DeskAsync(RoomKind.Frog, Ct);
        var (_, tamer) = await game.OpenAsync(Funds, desk.Id, 0, Ct);
        await game.WriteAsync(BanCaWorld.Batch(tamer, desk, 1, shots: [new BanCaShot(1, Bullet)]), Ct);
        var critical = new BanCaHit(1, BanCaGame.FrogFishId(1), FishKinds.GoldenFrog, 0)
        {
            Pop = new BanCaPopAsk((short)RoomKind.Frog, BanCaPopCause.FrogCritical, (int)FrogStage.Armored),
        };
        Assert.Single((await game.WriteAsync(BanCaWorld.Batch(tamer, desk, 2, hits: [critical]), Ct)).Pops);
        return tamer.SessionId;
    }

    /// <summary>
    /// A room's history of these levels read whole: every page of one, every page the merge with the virtual pops asks (from 0 to a
    /// page's end: BanCaRest), one page of all, and a page past the end.
    /// </summary>
    private static async Task<string> BanCaHistoryAsync(BanCaSessionStore store, RoomKind kind, long[] bets)
    {
        var room = (short)kind;
        var all = await store.ReadPopPageAsync(BanCaThiemThuRules.GameId, room, bets, 0, 200, Ct);
        Assert.Equal(all.Total, all.Lines.Count);
        var paged = new List<BanCaPopLine>();
        for (var from = 0; from < all.Total; from++)
        {
            var page = await store.ReadPopPageAsync(BanCaThiemThuRules.GameId, room, bets, from, 1, Ct);
            Assert.Equal(all.Total, page.Total);
            paged.AddRange(page.Lines);
            Assert.Equal(all.Lines.Take(from + 1), (await store.ReadPopPageAsync(BanCaThiemThuRules.GameId, room, bets, 0, from + 1, Ct)).Lines);
        }

        Assert.Equal(all.Lines, paged);
        var past = await store.ReadPopPageAsync(BanCaThiemThuRules.GameId, room, bets, (int)all.Total + 3, 2, Ct);
        Assert.Equal((all.Total, 0), (past.Total, past.Lines.Count));
        return string.Join(',', bets) + " " + all.Total.ToString(CultureInfo.InvariantCulture) + string.Concat(all.Lines.Select(pop =>
            string.Create(CultureInfo.InvariantCulture, $" | {pop.DisplayName} {pop.Bet} {pop.Amount} {pop.At.UtcTicks}")));
    }

    private sealed class SetClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
