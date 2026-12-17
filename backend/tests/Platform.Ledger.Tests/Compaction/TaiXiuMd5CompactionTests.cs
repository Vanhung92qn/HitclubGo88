using Games.BanCa;
using Games.BanCa.HaiThan;
using Games.BanCa.ThiemThu;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BanCa;
using Platform.Ledger.Tests.BanCa;
using System.Globalization;
using Games.TaiXiu;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Tài Xỉu MD5's rounds (2100, V581) in P7b. They are the family's rounds — game.round, reference kind 2 — so a batch of kind 2 takes them
/// with game 100's, each with its commitment (game.taixiu_md5_round): V581's ledger.compact_rounds counts the commitments among kind 2's
/// rows and deletes them, by round_id, before the rounds their key names. The house's capital (kind 31) is no escrow: it stays, and what
/// its MD5 rounds moved on it is recorded under 2100, as a player's main account's is (the lane's plan, condition (k), the lead
/// 2026-12-14 — of the fund then: the house pays out of its capital since V770, and a fund has no record).
/// </summary>
public sealed class TaiXiuMd5CompactionTests(PostgresFixture fixture)
{
    /// <summary>The migration before V581, as EF names it (V588, Live gen-B's validation: V581's stamp sorts after it): what production holds until V581 is deployed.</summary>
    private const string BeforeV581 = "20261214041000_LiveGenBGamesValidate";

    private const string V555 = "20261209100000_CompactionLoDeSetResults";
    private const string V581 = "20261214053000_TaiXiuMd5";

    /// <summary>The count V581 adds to kind 2's rows: the batch's commitments, by their round.</summary>
    private const string CommitmentsCounted =
        "'game.taixiu_md5_round', (SELECT count(*) FROM game.taixiu_md5_round AS x WHERE x.round_id = ANY (p_round_ids)),";

    private static readonly Dice Fifteen = new(4, 5, 6);
    private static readonly Dice Six = new(1, 2, 3);
    private static readonly Dice Eighteen = new(6, 6, 6);
    private static readonly Dice Thirteen = new(2, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// One run, one batch of kind 2 with both games' rounds — game 100's settled and refunded, and MD5's settled after three bet batches,
    /// settled on a result set over its drawn dice and refunded — compacted whole: every commitment with its round, the newest of each
    /// game kept with its own. Not one balance moves and not one player's lifetime changes by a coin. What the rounds moved on the house's
    /// capital is ONE record under 2100, exactly its entries in those rounds' transactions; the capital's balance is its records and the
    /// entries it has left. The game's fund has no record: no round moves it since V770.
    /// </summary>
    [Fact]
    public async Task A_batch_takes_both_versions_rounds_md5_s_with_their_commitments_and_records_what_they_moved_on_the_capital_under_2100()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var md5 = await PlayMd5Async(db);

        // The batched round moved the capital at each of its bet batches (the reserve out, then back as the other side caught up) and
        // at its settlement; the round settled on a result set moved it too: the capital's part is in more than one transaction of each.
        Assert.Equal("-49000,20000,15300,29700", await EntriesOnAsync(db, md5.Capital, md5.Batched));
        var moved = await MovedOnAsync(db, md5.Capital, md5.Compacted);
        Assert.True(moved.Entries >= 7, moved.ToString());
        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{md5.Players[0]} {TaiXiuMd5World.GameId} "), StringComparison.Ordinal));
        await world.AgeAsync(TimeSpan.FromDays(40));

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var taiXiu = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.GameRound);
        Assert.Equal((1, 5L), (taiXiu.Batches, taiXiu.Rounds));
        Assert.Equal(5L, taiXiu.RowsDeleted["game.round"]);
        Assert.Equal(3L, taiXiu.RowsDeleted["game.taixiu_md5_round"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"{world.TaiXiuNewest},{md5.Newest}"),
            await db.ScalarAsync<string>("SELECT string_agg(id::text, ',' ORDER BY id) FROM game.round"));
        Assert.Equal(md5.Newest, await db.ScalarAsync<long>("SELECT string_agg(round_id::text, ',')::bigint FROM game.taixiu_md5_round"));
        Assert.Equal("100,2100", await db.ScalarAsync<string>(
            "SELECT string_agg(DISTINCT game_id::text, ',') FROM ledger.compaction_account WHERE batch_id = (SELECT id FROM ledger.compaction_batch WHERE reference_kind = 2)"));
        Assert.Equal($"{TaiXiuMd5World.GameId}:{moved}", await RecordAsync(db, md5.Capital, TaiXiuMd5World.GameId));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT (a.balance - coalesce((SELECT sum(c.credited - c.debited) FROM ledger.compaction_account AS c WHERE c.account_id = a.id), 0)
                              - coalesce((SELECT sum(e.amount) FROM ledger.entry AS e WHERE e.account_id = a.id), 0))::bigint
              FROM ledger.account AS a WHERE a.id = {md5.Capital}
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"SELECT count(*) FROM ledger.compaction_account WHERE account_id = {md5.Fund}")));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // (d)6: a record of the fund — under its own game even — is a round that moved the fund, which since V770 none may: told.
        await world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture, $"""
            INSERT INTO ledger.compaction_account (batch_id, account_id, game_id, debited, credited, entries, first_seq, last_seq)
            SELECT id, {md5.Fund}, {TaiXiuMd5World.GameId}, 1, 0, 1, 1, 1 FROM ledger.compaction_batch WHERE reference_kind = 2
            """));
        Assert.Contains((await world.Reconciler().RunAsync(Ct)).Violations, v => v.Check == ReconciliationCheck.HouseFundCompactedUnderItsGame);
    }

    /// <summary>
    /// On a database as production holds it before V581 (CLAUDE.md §4: a migration tried on an empty template proves nothing): Tài Xỉu
    /// (100) rounds of every end, one of them compacted already by V555's definition. V581 replaces the function and keeps what it was —
    /// its owner, SECURITY DEFINER, search_path, who may execute it, its one signature — and the batch V555's made stays as it was. Then
    /// MD5's rounds: the next run takes game 100's rounds left from before V581 and MD5's in one batch, and the books are clean.
    /// </summary>
    [Fact]
    public async Task On_a_database_compacted_before_V581_its_definition_keeps_the_function_s_rights_and_takes_both_games_rounds()
    {
        FunctionRights? rightsBefore = null;
        string? oldBatch = null;
        long[] left = [];
        long newestClassic = 0;
        (long Round, long Transaction) watermark = default;
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV581,
            async db =>
            {
                Assert.DoesNotContain("taixiu_md5_round", await LiveDefinitionAsync(db));
                rightsBefore = await RightsAsync(db);

                // A settled round, moved back 40 days, rolled up and compacted by the definition production runs (V555).
                var tx = new TaiXiuWorld(db);
                var lease = await tx.LeaseAsync(cancellationToken: Ct);
                var a = await tx.PlayerAsync(1_000_000, Ct);
                var b = await tx.PlayerAsync(1_000_000, Ct);
                var first = await SettleClassicAsync(tx, lease, a, b);
                await AgeAsync(db, TimeSpan.FromDays(40), roundsAbove: 0, transactionsAbove: 0);
                watermark = (await db.ScalarAsync<long>("SELECT max(id) FROM game.round"), await db.ScalarAsync<long>("SELECT max(id) FROM ledger.transaction"));

                // Then, now: a settled round, a refunded one and the newest — left for a run after V581.
                var second = await SettleClassicAsync(tx, lease, a, b);
                var refunded = await tx.OpenAsync(lease, Ct);
                await tx.Store.PostBetBatchAsync(TaiXiuWorld.Batch(refunded.Id, TaiXiuWorld.Bet(a, Side.Xiu, 3_000)), Ct);
                Assert.True(await tx.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
                Assert.True(await tx.Store.VoidAsync(lease, refunded.Id, Ct));
                newestClassic = await SettleClassicAsync(tx, lease, a, b);
                left = [second, refunded.Id];

                oldBatch = await CompactBySqlAsync(db, first);
                Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"SELECT count(*) FROM game.round WHERE id = {first}")));
            },
            async db =>
            {
                // V581's definition is the one the database runs, with the rights V555's had, under one signature.
                Assert.Contains(CommitmentsCounted, await LiveDefinitionAsync(db));
                Assert.Equal(rightsBefore, await RightsAsync(db));
                Assert.Equal(oldBatch, await BatchAsync(db, "reference_kind = 2"));

                var md5 = await PlayMd5Async(db);
                var moved = await MovedOnAsync(db, md5.Capital, md5.Compacted);
                await AgeAsync(db, TimeSpan.FromDays(35), watermark.Round, watermark.Transaction);
                var summary = await CompactorOf(db).RunAsync("the tests", dryRun: false, Ct);

                Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
                var taiXiu = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.GameRound);
                Assert.Equal((1, 5L, 3L), (taiXiu.Batches, taiXiu.Rounds, taiXiu.RowsDeleted["game.taixiu_md5_round"]));
                Assert.Equal(
                    string.Join(',', new[] { newestClassic, md5.Newest }.Order()),
                    await db.ScalarAsync<string>("SELECT string_agg(id::text, ',' ORDER BY id) FROM game.round"));
                Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture,
                    $"SELECT count(*) FROM game.round WHERE id IN ({string.Join(',', left)})")));
                Assert.Equal($"{TaiXiuMd5World.GameId}:{moved}", await RecordAsync(db, md5.Capital, TaiXiuMd5World.GameId));
                Assert.Equal(oldBatch, await BatchAsync(db, string.Create(CultureInfo.InvariantCulture, $"id = {oldBatch!.Split(':')[0]}")));
                Assert.Empty(CompactionWorld.BooksViolations(await ReconcilerOf(db).RunAsync(Ct)));
            });
    }

    /// <summary>
    /// On a database as production holds it before V590 (CLAUDE.md §4: a migration tried on an empty template proves nothing): a batch
    /// V581's definition compacted, and a Bắn Cá pop it kept with no version — production keeps its pops from 2026-12-09 on. V590
    /// replaces the function and keeps its rights; the pop kept before it is Thiềm Thừ's (400). Then a pop of each version: the next
    /// run takes both sessions, keeps each pop under its own version, each version's history reads the same before and after, and the
    /// books are clean. Here for the helpers of this class (a compaction by SQL, the ages above a watermark).
    /// </summary>
    [Fact]
    public async Task On_a_database_compacted_before_V590_a_kept_pop_is_400_s_and_the_next_run_keeps_each_pop_s_version()
    {
        FunctionRights? rightsBefore = null;
        (long Round, long Transaction) watermark = default;
        await fixture.MigrateThroughWithStoresAsync(
            "20261214055000_PhomRisingEats",
            async db =>
            {
                Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM information_schema.columns WHERE table_schema = 'game' AND table_name = 'banca_pop_kept' AND column_name = 'game_id'"));
                Assert.DoesNotContain("pop_id, game_id,", await LiveDefinitionAsync(db));
                rightsBefore = await RightsAsync(db);
                var tx = new TaiXiuWorld(db);
                var lease = await tx.LeaseAsync(cancellationToken: Ct);
                var a = await tx.PlayerAsync(1_000_000, Ct);
                var b = await tx.PlayerAsync(1_000_000, Ct);
                var first = await SettleClassicAsync(tx, lease, a, b);
                await AgeAsync(db, TimeSpan.FromDays(40), roundsAbove: 0, transactionsAbove: 0);
                watermark = (await db.ScalarAsync<long>("SELECT max(id) FROM game.round"), await db.ScalarAsync<long>("SELECT max(id) FROM ledger.transaction"));
                await SettleClassicAsync(tx, lease, a, b);
                var batch = long.Parse((await CompactBySqlAsync(db, first)).Split(':')[0], CultureInfo.InvariantCulture);

                // A pop V581's definition kept, as production holds those of its runs: no version. Its session is gone, as a kept pop's is.
                await using var connection = await db.Admin.OpenConnectionAsync(Ct);
                await using var insert = new NpgsqlCommand(string.Create(CultureInfo.InvariantCulture,
                    $"INSERT INTO game.banca_pop_kept (pop_id, room_kind, session_id, player_id, bet, cause, amount, popped_at, batch_id) VALUES (880001, 3, 880001, {a.Id}, 1000, 1, 60000000, clock_timestamp() - interval '40 days', {batch})"), connection);
                Assert.Equal(1, await insert.ExecuteNonQueryAsync(Ct));
            },
            async db =>
            {
                Assert.Equal(rightsBefore, await RightsAsync(db));
                Assert.Contains("INSERT INTO game.banca_pop_kept (pop_id, game_id, room_kind", await LiveDefinitionAsync(db));
                Assert.Equal("880001:400", await db.ScalarAsync<string>("SELECT string_agg(pop_id || ':' || game_id, ',') FROM game.banca_pop_kept"));
                var atMigration = CompactionWorld.BooksViolations(await ReconcilerOf(db).RunAsync(Ct));
                Assert.True(atMigration.Count == 0, "after V590, before play:\n" + string.Join("\n", atMigration));

                var game = await BanCaWorld.CreateAsync(db, Ct);
                Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(BanCaHaiThanRules.GameId, open: true, "the tests", "open for the tests", Ct));
                var haiThan = await DragonPopAsync(game, BanCaHaiThanRules.GameId);
                var thiemThu = await DragonPopAsync(game, BanCaThiemThuRules.GameId);
                await game.Store.CloseAsync(haiThan.SessionId, Ct);
                await game.Store.CloseAsync(thiemThu.SessionId, Ct);
                foreach (var gameId in BanCaVersions.All)
                {
                    var desk = await game.Store.OpenDeskAsync(gameId, RoomKind.Normal, seed: 7, preRoll: TimeSpan.Zero, Ct);
                    var (_, newest) = await game.OpenAsync(1_000_000, desk.Id, 0, Ct);
                    await game.Store.CloseAsync(newest.SessionId, Ct);
                }

                var played = CompactionWorld.BooksViolations(await ReconcilerOf(db).RunAsync(Ct));
                Assert.True(played.Count == 0, "after play, before aging:\n" + string.Join("\n", played));
                var before = await BanCaHistoriesAsync(game);
                Assert.StartsWith("400:2 ", before, StringComparison.Ordinal);
                Assert.Contains(" | 2400:1 ", before, StringComparison.Ordinal);

                await AgeAsync(db, TimeSpan.FromDays(35), watermark.Round, watermark.Transaction);
                await AgeWholeAsync(db, TimeSpan.FromDays(35), "game.banca_session", "game.banca_batch", "game.banca_kill");
                var aged = CompactionWorld.BooksViolations(await ReconcilerOf(db).RunAsync(Ct));
                Assert.True(aged.Count == 0, "after aging:\n" + string.Join("\n", aged));
                var summary = await CompactorOf(db).RunAsync("the tests", dryRun: false, Ct);

                Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
                var banCa = summary.Compacted.Single(kind => kind.ReferenceKind == 30);
                Assert.Equal(2L, banCa.Rounds);
                Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_pop"));
                Assert.Equal(
                    string.Create(CultureInfo.InvariantCulture, $"{haiThan.SessionId}:2400,{thiemThu.SessionId}:400,880001:400"),
                    await db.ScalarAsync<string>("SELECT string_agg(session_id || ':' || game_id, ',' ORDER BY pop_id) FROM game.banca_pop_kept"));
                Assert.Equal(before, await BanCaHistoriesAsync(game));
                Assert.Empty(CompactionWorld.BooksViolations(await ReconcilerOf(db).RunAsync(Ct)));
            });
    }

    /// <summary>A new player's session at a new room-3 desk of <paramref name="gameId"/>: six balls, then the seventh pops its jackpot (as BanCaHaiThanTests).</summary>
    private static async Task<BanCaOpened> DragonPopAsync(BanCaWorld game, short gameId)
    {
        var desk = await game.Store.OpenDeskAsync(gameId, RoomKind.Dragon, seed: 1_993, preRoll: TimeSpan.FromSeconds(30), Ct);
        var (_, hunter) = await game.OpenAsync(1_000_000, desk.Id, 0, Ct);
        await game.WriteAsync(BanCaWorld.Batch(hunter, desk, 1, shots: [.. Enumerable.Range(1, 7).Select(id => new BanCaShot(id, 1_000))]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(hunter, desk, 2, hits: [.. Enumerable.Range(1, 6).Select(n =>
            new BanCaHit(n, 900, FishKinds.Dragon, 0) { Award = new BanCaAward(BanCaAwardKind.Ball, n, 200, 9_600, null) })]), Ct);
        Assert.Single((await game.WriteAsync(BanCaWorld.Batch(hunter, desk, 3, hits:
            [new BanCaHit(7, 900, FishKinds.Dragon, 0) { Pop = new BanCaPopAsk((short)RoomKind.Dragon, BanCaPopCause.DragonBall, null) }]), Ct)).Pops);
        return hunter;
    }

    /// <summary>Each Bắn Cá version's room-3 jackpot history, whole: total, then each line's player, bet and amount.</summary>
    private static async Task<string> BanCaHistoriesAsync(BanCaWorld game)
    {
        var lines = new List<string>();
        foreach (var version in BanCaVersions.All)
        {
            var page = await game.Store.ReadPopPageAsync(version, (short)RoomKind.Dragon, [], 0, 50, Ct);
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"{version}:{page.Total}") + string.Concat(page.Lines.Select(line =>
                string.Create(CultureInfo.InvariantCulture, $" {line.DisplayName} {line.Bet} {line.Amount}"))));
        }

        return string.Join(" | ", lines);
    }

    /// <summary>Every row of <paramref name="tables"/> moved back by <paramref name="back"/>, as CompactionWorld.AgeAsync moves them.</summary>
    private static async Task AgeWholeAsync(TestDatabase db, TimeSpan back, params string[] tables)
    {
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
                "SELECT column_name FROM information_schema.columns WHERE table_schema || '.' || table_name = $1 AND data_type = 'timestamp with time zone' ORDER BY ordinal_position",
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
            await using var update = new NpgsqlCommand($"UPDATE {table} SET {string.Join(", ", columns.Select(c => $"{c} = {c} - $1 * interval '1 second'"))}", connection, transaction);
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalSeconds });
            await update.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>
    /// V581 redefines ledger.compact_rounds as V555 does but for ONE edit: the commitments' count among kind 2's rows (the loop deletes
    /// them by round_id, its default, before the rounds go). Every migration is read in the order EF applies them. The definition after
    /// it (V590's) carries this edit on: its own test (BanCaVersionMigrationTests) compares it with this one.
    /// </summary>
    [Fact]
    public void The_compaction_function_is_V555_s_but_for_the_md5_commitments()
    {
        var definitions = KeptJackpotPopTests.CompactRoundsDefinitions();
        var at = definitions.FindIndex(d => d.Id == V581);
        Assert.True(at > 0);
        var newest = definitions[at];
        var before = definitions[at - 1];
        Assert.Equal(V555, before.Id);

        var expected = KeptJackpotPopTests.FunctionOf(before.Sql, KeptJackpotPopTests.CompactRoundsDefinition);
        const string Old =
            "                   'game.crowd_chunk',  (SELECT count(*) FROM game.crowd_chunk AS x WHERE x.round_id = ANY (p_round_ids)),\n" +
            "                   'game.round',        asked)\n";
        const string New =
            "                   'game.crowd_chunk',  (SELECT count(*) FROM game.crowd_chunk AS x WHERE x.round_id = ANY (p_round_ids)),\n" +
            "                   " + CommitmentsCounted + "\n" +
            "                   'game.round',        asked)\n";
        Assert.Equal(1, CountOf(expected, Old));
        expected = expected.Replace(Old, New, StringComparison.Ordinal);

        var actual = KeptJackpotPopTests.FunctionOf(newest.Sql, KeptJackpotPopTests.CompactRoundsDefinition);
        var from = Enumerable.Range(0, Math.Min(expected.Length, actual.Length)).FirstOrDefault(i => expected[i] != actual[i], Math.Min(expected.Length, actual.Length));
        Assert.True(
            expected == actual,
            $"V581's ledger.compact_rounds differs from V555's but for the commitments, from character {from}: " +
            $"\"{actual.Substring(from, Math.Min(80, actual.Length - from))}\" where V555 and the edit have \"{expected.Substring(from, Math.Min(80, expected.Length - from))}\". " +
            "Never edit V581 once production has it: a change to the function goes in a migration after it, and this test learns it.");
    }

    /// <summary>
    /// The compactor's role reads of a commitment only its round: never the dice, the key or the md5 of a round still taking bets
    /// (condition (j)); it deletes commitments, and writes none.
    /// </summary>
    [Fact]
    public async Task The_compactor_reads_of_a_commitment_only_its_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var md5 = new TaiXiuMd5World(db, new StackedDraws(Fifteen));
        var lease = await md5.StartAsync(Ct);
        var round = await md5.OpenAsync(lease, Ct);

        Assert.Equal(round.Id, await AsCompactorAsync<long>(db, "SELECT round_id FROM game.taixiu_md5_round"));
        foreach (var read in new[]
                 {
                     "SELECT die1 FROM game.taixiu_md5_round", "SELECT key FROM game.taixiu_md5_round", "SELECT md5 FROM game.taixiu_md5_round",
                     "SELECT sid FROM game.taixiu_md5_round", "UPDATE game.taixiu_md5_round SET reserve = 0",
                     "INSERT INTO game.taixiu_md5_round (round_id) VALUES (1)",
                 })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => AsCompactorAsync<object>(db, read));
            Assert.True(refused.SqlState == PostgresErrorCodes.InsufficientPrivilege, $"{read}: {refused.SqlState}");
        }
    }

    // -----------------------------------------------------------------------------------------------------------------------------
    // MD5's rounds
    // -----------------------------------------------------------------------------------------------------------------------------

    /// <summary>MD5's rounds of every end, the newest last; the house's capital, which pays them, and the fund that no longer does; the players.</summary>
    private sealed record Md5Rounds(long Batched, long Steered, long Refunded, long Newest, long Capital, long Fund, long[] Players)
    {
        public long[] Compacted => [Batched, Steered, Refunded];
    }

    /// <summary>
    /// Every end a batch meets: settled after three bet batches, each of which moved the house's capital (the reserve out for Tài's 50,000, back by
    /// 20,000 and 15,300 as Xỉu caught up — 49,000, 29,000, 13,700 held), then 29,700 back at the settlement (Tài's 99,000 paid of 128,700
    /// held); settled on a result set (Xỉu's 1-2-3 shown over the drawn 6-6-6); refunded whole; and the newest, settled.
    /// </summary>
    private static async Task<Md5Rounds> PlayMd5Async(TestDatabase db)
    {
        var md5 = new TaiXiuMd5World(db, new StackedDraws(Eighteen, Eighteen, Fifteen, Fifteen));
        var lease = await md5.StartAsync(Ct);
        var a = await md5.Family.PlayerAsync(1_000_000, Ct);
        var b = await md5.Family.PlayerAsync(1_000_000, Ct);
        var c = await md5.Family.PlayerAsync(1_000_000, Ct);

        var batched = await md5.OpenAsync(lease, Ct);
        await md5.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(batched.Id, TaiXiuMd5World.Bet(a, Side.Tai, 50_000)), Ct);
        await md5.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(batched.Id, TaiXiuMd5World.Bet(b, Side.Xiu, 20_000)), Ct);
        await md5.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(batched.Id, TaiXiuMd5World.Bet(c, Side.Xiu, 45_000)), Ct);
        Assert.Equal(13_700, (await md5.BookAsync(batched.Id, Ct)).Reserve);
        await md5.CloseAsync(lease, batched.Id, Ct);
        Assert.True(await md5.Store.SettleAsync(lease, batched.Id, Ct));

        var steered = await md5.OpenAsync(lease, Ct);
        await md5.AdminAsync($"INSERT INTO game.taixiu_result_override (game_id, die1, die2, die3, created_by) VALUES ({TaiXiuMd5World.GameId}, {Six.First}, {Six.Second}, {Six.Third}, 'admin:tester')", Ct);
        await md5.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(steered.Id, TaiXiuMd5World.Bet(a, Side.Tai, 30_000), TaiXiuMd5World.Bet(b, Side.Xiu, 10_000)), Ct);
        await md5.CloseAsync(lease, steered.Id, Ct);
        var reveal = await md5.Store.ReadRevealAsync(steered.Id, Ct);
        Assert.True(reveal is { Steered: true } && reveal.Drawn == Eighteen && reveal.Shown == Six);
        Assert.True(await md5.Store.SettleAsync(lease, steered.Id, Ct));

        var refunded = await md5.OpenAsync(lease, Ct);
        await md5.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(refunded.Id, TaiXiuMd5World.Bet(a, Side.Tai, 7_000)), Ct);
        Assert.True(await md5.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await md5.Store.VoidAsync(lease, refunded.Id, Ct));

        var newest = await md5.OpenAsync(lease, Ct);
        await md5.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(newest.Id, TaiXiuMd5World.Bet(a, Side.Tai, 1_000), TaiXiuMd5World.Bet(b, Side.Xiu, 1_000)), Ct);
        await md5.CloseAsync(lease, newest.Id, Ct);
        Assert.True(await md5.Store.SettleAsync(lease, newest.Id, Ct));

        return new Md5Rounds(
            batched.Id, steered.Id, refunded.Id, newest.Id, (await md5.CapitalAccountAsync(Ct)).Value, (await md5.FundAccountAsync(Ct)).Value, [a.Id, b.Id, c.Id]);
    }

    /// <summary>A Tài Xỉu (100) round, a's 5,000 on Tài against b's 3,000 on Xỉu, settled on 13.</summary>
    private static async Task<long> SettleClassicAsync(TaiXiuWorld tx, TaiXiuLease lease, TestPlayer a, TestPlayer b)
    {
        var round = await tx.OpenAsync(lease, Ct);
        await tx.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000), TaiXiuWorld.Bet(b, Side.Xiu, 3_000)), Ct);
        await tx.MakeDueAsync(round.Id, Ct);
        Assert.True(await tx.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.True(await tx.Store.SettleAsync(lease, round.Id, Ct));
        return round.Id;
    }

    // -----------------------------------------------------------------------------------------------------------------------------
    // What the database holds
    // -----------------------------------------------------------------------------------------------------------------------------

    /// <summary>An account's entries in a round's transactions, in the order they were written.</summary>
    private static Task<string> EntriesOnAsync(TestDatabase db, long account, long round) => db.ScalarAsync<string>(string.Create(CultureInfo.InvariantCulture, $"""
        SELECT string_agg(e.amount::text, ',' ORDER BY e.account_seq)
          FROM ledger.entry AS e JOIN ledger.transaction AS t ON t.id = e.transaction_id
         WHERE e.account_id = {account} AND t.reference_kind = {LedgerReferenceKind.GameRound} AND t.reference_id = {round}
        """));

    /// <summary>What the rounds' transactions moved on an account: debited, credited, entries.</summary>
    private static async Task<Moved> MovedOnAsync(TestDatabase db, long account, long[] rounds)
    {
        var line = await db.ScalarAsync<string>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT coalesce(sum(-e.amount) FILTER (WHERE e.amount < 0), 0) || ':' || coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0) || ':' || count(*)
              FROM ledger.entry AS e JOIN ledger.transaction AS t ON t.id = e.transaction_id
             WHERE e.account_id = {account} AND t.reference_kind = {LedgerReferenceKind.GameRound} AND t.reference_id IN ({string.Join(',', rounds)})
            """));
        var parts = line.Split(':');
        return new Moved(long.Parse(parts[0], CultureInfo.InvariantCulture), long.Parse(parts[1], CultureInfo.InvariantCulture), long.Parse(parts[2], CultureInfo.InvariantCulture));
    }

    private sealed record Moved(long Debited, long Credited, long Entries)
    {
        public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Debited}:{Credited}:{Entries}");
    }

    /// <summary>What P7b recorded of an account under a game: game:debited:credited:entries, one line per record.</summary>
    private static Task<string> RecordAsync(TestDatabase db, long account, short game) => db.ScalarAsync<string>(string.Create(CultureInfo.InvariantCulture,
        $"SELECT string_agg(game_id || ':' || debited || ':' || credited || ':' || entries, ' ' ORDER BY batch_id) FROM ledger.compaction_account WHERE account_id = {account} AND game_id = {game}"));

    /// <summary>A compaction batch as recorded: id, kind, rounds, transactions, entries, escrows, rows.</summary>
    private static Task<string> BatchAsync(TestDatabase db, string where) => db.ScalarAsync<string>(
        $"SELECT string_agg(id || ':' || reference_kind || ':' || rounds || ':' || transactions || ':' || entries || ':' || escrows || ':' || rows_deleted::text, ' ' ORDER BY id) FROM ledger.compaction_batch WHERE {where}");

    private static Task<string> LiveDefinitionAsync(TestDatabase db) =>
        db.ScalarAsync<string>("SELECT pg_get_functiondef('ledger.compact_rounds(bigint, smallint, bigint[])'::regprocedure)");

    /// <summary>What CREATE OR REPLACE keeps only under the same signature: owner, definer, settings, who may execute — and how many there are.</summary>
    private sealed record FunctionRights(string Line);

    private static async Task<FunctionRights> RightsAsync(TestDatabase db) => new(await db.ScalarAsync<string>(
        """
        SELECT string_agg(concat_ws(' | ', p.oid::regprocedure::text, pg_get_userbyid(p.proowner), p.prosecdef::text, p.provolatile::text,
                                    array_to_string(p.proconfig, ','), pg_get_function_result(p.oid),
                                    (SELECT string_agg(CASE WHEN x.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(x.grantee) END || ':' || x.privilege_type, ',' ORDER BY 1)
                                       FROM aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) AS x)),
                          ' ; ')
          FROM pg_catalog.pg_proc AS p
         WHERE p.proname = 'compact_rounds' AND p.pronamespace = 'ledger'::regnamespace
        """));

    /// <summary>Runs <paramref name="sql"/> as ledger_compactor, the compaction functions' owner, in a transaction rolled back.</summary>
    private static async Task<T> AsCompactorAsync<T>(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var become = new NpgsqlCommand("SET LOCAL ROLE ledger_compactor", connection, transaction))
        {
            await become.ExecuteNonQueryAsync(Ct);
        }

        await using var command = new NpgsqlCommand(sql, connection, transaction);
        var value = (T)(await command.ExecuteScalarAsync(Ct))!;
        await transaction.RollbackAsync(Ct);
        return value;
    }

    /// <summary>
    /// Moves Tài Xỉu's rounds made after <paramref name="roundsAbove"/>, their rows, the ledger's transactions after
    /// <paramref name="transactionsAbove"/> with their entries, and every fund move and result set, <paramref name="back"/> in time —
    /// as the OWNER with the triggers off, every instant of a row at once, as CompactionWorld.AgeAsync does for all of them. What was
    /// rolled up before stays in its day.
    /// </summary>
    private static async Task AgeAsync(TestDatabase db, TimeSpan back, long roundsAbove, long transactionsAbove)
    {
        (string Table, string Where)[] tables =
        [
            ("game.round", $"id > {roundsAbove}"),
            ("game.round_player", $"round_id > {roundsAbove}"),
            ("game.bet", $"round_id > {roundsAbove}"),
            ("ledger.transaction", $"id > {transactionsAbove}"),
            ("ledger.entry", $"transaction_id > {transactionsAbove}"),
        ];
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        var also = new List<(string, string)>();
        foreach (var optional in new[] { "game.house_fund_move", "game.taixiu_result_override" })
        {
            await using var exists = new NpgsqlCommand($"SELECT to_regclass('{optional}') IS NOT NULL", connection, transaction);
            if ((bool)(await exists.ExecuteScalarAsync(Ct))!)
            {
                also.Add((optional, "true"));
            }
        }

        foreach (var (table, where) in tables.Concat(also))
        {
            var columns = new List<string>();
            await using (var read = new NpgsqlCommand(
                "SELECT column_name FROM information_schema.columns WHERE table_schema || '.' || table_name = $1 AND data_type = 'timestamp with time zone' ORDER BY ordinal_position",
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
            await using var update = new NpgsqlCommand($"UPDATE {table} SET {set} WHERE {where}", connection, transaction);
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalSeconds });
            await update.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>
    /// A compaction of <paramref name="round"/> as V555's definition does it, step by step as the compactor takes them — the day it ended
    /// rolled up (with its table-stack rows), a run started at the end of that day, the batch, the run finished — with no reconciliation
    /// around it: the compactor's reads the house funds, which V581 brings. The batch as recorded (<see cref="BatchAsync"/>).
    /// </summary>
    private static async Task<string> CompactBySqlAsync(TestDatabase db, long round)
    {
        var calendar = CompactionWorld.Calendar;
        var ended = await db.ScalarAsync<DateTime>(string.Create(CultureInfo.InvariantCulture, $"SELECT coalesce(settled_at, voided_at) FROM game.round WHERE id = {round}"));
        var day = calendar.BusinessDayOf(new DateTimeOffset(ended, TimeSpan.Zero));
        await using (var connection = await db.App.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            await using (var rollUp = new NpgsqlCommand("SELECT report.roll_up_day($1, $2, $3, 'the tests')", connection, transaction))
            {
                rollUp.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day });
                rollUp.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = calendar.StartOf(day) });
                rollUp.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = calendar.StartOf(day.AddDays(1)) });
                await rollUp.ExecuteNonQueryAsync(Ct);
            }

            await StatisticsSupplement.SupplementAsync(connection, transaction, day, "the tests", Ct);
            await transaction.CommitAsync(Ct);
        }

        long run;
        await using (var start = db.App.CreateCommand("SELECT ledger.start_compaction('the tests', $1)"))
        {
            start.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = calendar.StartOf(day.AddDays(1)) });
            run = (long)(await start.ExecuteScalarAsync(Ct))!;
        }

        long batch;
        await using (var compact = db.App.CreateCommand("SELECT ledger.compact_rounds($1, 2::smallint, $2)"))
        {
            compact.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = run });
            compact.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = new[] { round } });
            batch = (long)(await compact.ExecuteScalarAsync(Ct))!;
        }

        await using (var finish = db.App.CreateCommand("SELECT ledger.finish_compaction($1)"))
        {
            finish.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = run });
            await finish.ExecuteScalarAsync(Ct);
        }

        return await BatchAsync(db, string.Create(CultureInfo.InvariantCulture, $"id = {batch}"));
    }

    /// <summary>The reconciliation and the compactor of a database with no world around it, as CompactionWorld makes them.</summary>
    private static LedgerReconciler ReconcilerOf(TestDatabase db) =>
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance);

    private static LedgerCompactor CompactorOf(TestDatabase db) =>
        new(db.App, ReconcilerOf(db), CompactionWorld.Calendar, Options.Create(new CompactionOptions { PauseBetweenBatches = TimeSpan.Zero }),
            NullLogger<LedgerCompactor>.Instance);

    private static int CountOf(string text, string part)
    {
        var count = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
