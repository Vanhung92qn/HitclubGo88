using System.Globalization;
using Games.BanCa;
using Games.BanCa.HaiThan;
using Games.BanCa.ThiemThu;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Compaction;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// Hải Thần (2400) beside Thiềm Thừ (400) on one database (step B2a, V590): a session of each plays to a pop and its close and the books
/// are clean — each jackpot moved only by its own version's seed and batches; a stray coin on any version's jackpot or on any account of
/// a version's range of jackpot owners, and a seed over what any version's jackpot holds, are named by that jackpot's owner; the database holds a session and a pop to their desk's version and a
/// desk to its own; a popping batch that names a desk of another version writes nothing; and a compaction keeps a pop's version.
/// </summary>
public sealed class BanCaHaiThanTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

    /// <summary>A bullet of 1 000: room 3's lowest, in both versions (V590 copies 400's levels).</summary>
    private const long Bullet = 1_000;

    /// <summary>The dragon's fish id in these desks' worlds: the store takes the host's word for it.</summary>
    private const long Dragon = 900;

    private static readonly ReconciliationCheck[] Family =
    [
        ReconciliationCheck.BanCaEscrowHoldsWhatTheSessionSays, ReconciliationCheck.BanCaBatchMovedAsItSays,
        ReconciliationCheck.BanCaMainMovedAsTheSessionSays, ReconciliationCheck.BanCaSessionHasOnlyItsTransactions,
        ReconciliationCheck.BanCaBulletGoesOneWay, ReconciliationCheck.BanCaBatchesLeadToTheSession,
        ReconciliationCheck.BanCaLaserPaidWithinItsBudget, ReconciliationCheck.BanCaAlongComesWithItsFeature,
        ReconciliationCheck.BanCaPopPaidWhatItsJackpotHeld, ReconciliationCheck.BanCaJackpotMovesOnlyWithItsRoom,
        ReconciliationCheck.BanCaJackpotHoldsItsSeed, ReconciliationCheck.BanCaRoarKilledWithinItsWorth,
        ReconciliationCheck.BanCaCannonFiresWhatItWasGranted, ReconciliationCheck.BanCaCannonShotGoesOneWay,
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The lead's condition 3: version 2400 comes in CLOSED (V590) and this test opens it by hand, as an operator would; a session of it
    /// buys in, fires, collects the six balls, pops room 3's jackpot and closes — beside a session of 400 that does the same. The ledger
    /// sums to nothing, every check of the family is silent, and each version's jackpot, pop and pop notices are its own.
    /// </summary>
    [Fact]
    public async Task A_Hai_Than_session_pops_room_3_beside_a_Thiem_Thu_one_and_the_books_are_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 2400"));
        var game = await BanCaWorld.CreateAsync(db, Ct);
        await OpenHaiThanAsync(db);

        var (haiThanPlayer, haiThan) = await DragonPopAsync(game, BanCaHaiThanRules.GameId);
        var (thiemThuPlayer, thiemThu) = await DragonPopAsync(game, BanCaThiemThuRules.GameId);
        var haiThanOut = await game.Store.CloseAsync(haiThan.SessionId, Ct);
        await game.Store.CloseAsync(thiemThu.SessionId, Ct);

        // The money: the player got back what the session paid, the ledger sums to nothing, no check of the family speaks.
        Assert.Equal(haiThanOut.CashedOut, await game.MainAsync(haiThanPlayer, Ct));
        Assert.True(haiThanOut.CashedOut > Funds, $"the pop paid: {haiThanOut.CashedOut}");
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account"));
        var report = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(report));

        // Each version's pop is of its jackpot, refilled by its own seed under its own key.
        Assert.Equal(
            $"{haiThan.SessionId}:2400:3,{thiemThu.SessionId}:400:3",
            await db.ScalarAsync<string>("SELECT string_agg(session_id || ':' || game_id || ':' || room_kind, ',' ORDER BY id) FROM game.banca_pop"));
        Assert.Equal(
            "2400000000003:banca:seed:2400:3:2,400000000003:banca:seed:3:2",
            await db.ScalarAsync<string>(
                $"""
                SELECT string_agg(j.owner_id || ':' || j.seed_key || ':' || j.batches, ',' ORDER BY j.owner_id DESC)
                  FROM (SELECT a.owner_id, min(x.idempotency_key) FILTER (WHERE x.idempotency_key LIKE 'banca:seed:%') AS seed_key,
                               count(*) FILTER (WHERE x.idempotency_key LIKE 'banca:b:%') AS batches
                          FROM ledger.account AS a
                          JOIN ledger.entry AS e ON e.account_id = a.id
                          JOIN ledger.transaction AS x ON x.id = e.transaction_id
                         WHERE a.kind = {(short)AccountKind.JackpotReal}
                         GROUP BY a.owner_id) AS j
                """));
        Assert.Equal(await game.Db.Ledger.FindBalanceAsync(AccountKind.JackpotReal, BanCaGame.JackpotOwnerOf(BanCaHaiThanRules.GameId, RoomKind.Dragon), Ct),
            (await game.Store.ReadJackpotsAsync(BanCaHaiThanRules.GameId, Ct))[RoomKind.Dragon]);

        // What the lobbies and the jackpot history read: a version's own pops, never the other's.
        Assert.Equal([haiThanPlayer.Id], await PopNoticesOfAsync(game, BanCaHaiThanRules.GameId, db));
        Assert.Equal([thiemThuPlayer.Id], await PopNoticesOfAsync(game, BanCaThiemThuRules.GameId, db));
        Assert.Equal(1L, (await game.Store.ReadPopPageAsync(BanCaHaiThanRules.GameId, (short)RoomKind.Dragon, [], 0, 5, Ct)).Total);
        Assert.Equal(1L, (await game.Store.ReadPopPageAsync(BanCaThiemThuRules.GameId, (short)RoomKind.Dragon, [], 0, 5, Ct)).Total);
    }

    /// <summary>
    /// The lead's condition (for the reconciliation of B2a): the jackpot checks read every version's jackpots, each by its own owner. A
    /// coin moved into each version's room-3 jackpot outside its seed and its batches is named by that jackpot's owner; so is each
    /// version's jackpot left under a seed raised over it. And the moves are read from the ledger by each version's whole RANGE of owners
    /// (the review of V590's first round): a coin on an account of the range that no jackpot row names — Thiềm Thừ's room 1, Hải Thần's
    /// room 4 — is named too, even under a key shaped like that room's seed. Seen clean first, with every version's jackpot seeded.
    /// </summary>
    [Fact]
    public async Task A_stray_coin_on_any_versions_jackpot_and_a_seed_over_any_versions_jackpot_are_named_by_its_owner()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await BanCaWorld.CreateAsync(db, Ct);
        foreach (var version in BanCaVersions.All)
        {
            Assert.Equal(BanCaHaiThanLevelsMigrationTests.SeedOf(version), await game.Store.SeedJackpotAsync(version, RoomKind.Dragon, Ct));
        }

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.Empty(Subjects(clean, ReconciliationCheck.BanCaJackpotMovesOnlyWithItsRoom));
        Assert.Empty(Subjects(clean, ReconciliationCheck.BanCaJackpotHoldsItsSeed));

        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        foreach (var version in BanCaVersions.All)
        {
            var jackpot = await db.Ledger.EnsureAccountAsync(AccountKind.JackpotReal, BanCaGame.JackpotOwnerOf(version, RoomKind.Dragon), Ct);
            Assert.Equal(PostingStatus.Applied, (await db.Ledger.PostAsync(
                LedgerCommand.Create(IdempotencyKey.From($"test:banca-stray:{version}"), TransactionKind.Transfer, [new Posting(house, -1), new Posting(jackpot, 1)]),
                Ct)).Status);
        }

        // Accounts of a version's range with no jackpot row: no seed and no batch makes them, so even a seed's key is named — the
        // room's own, and the one the seed's key reads as with no jackpot row to read it from (BanCaSessionStore.SeedKeySql of NULLs).
        // Hải Thần's room 4 has the gods' two jackpots (V605), pots 79 and 39: its room's own, pot 0, still has no row.
        (short Game, RoomKind Room, string Key)[] roomless =
        [
            (BanCaThiemThuRules.GameId, RoomKind.Normal, "banca:seed:1"),
            (BanCaHaiThanRules.GameId, RoomKind.Frog, "banca:seed:2400:4"),
            (BanCaHaiThanRules.GameId, RoomKind.Normal, "banca:seed::"),
        ];
        foreach (var (version, room, key) in roomless)
        {
            Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture,
                $"SELECT count(*) FROM game.banca_jackpot WHERE game_id = {version} AND room_kind = {(short)room} AND pot_kind = 0")));
            var account = await db.Ledger.EnsureAccountAsync(AccountKind.JackpotReal, BanCaGame.JackpotOwnerOf(version, room), Ct);
            Assert.Equal(PostingStatus.Applied, (await db.Ledger.PostAsync(
                LedgerCommand.Create(IdempotencyKey.From(key), TransactionKind.Transfer, [new Posting(house, -1), new Posting(account, 1)]),
                Ct)).Status);
        }

        await using (var raise = db.Admin.CreateCommand("UPDATE game.banca_jackpot SET seed = seed * 2 WHERE room_kind = 3"))
        {
            Assert.Equal(BanCaVersions.All.Length, await raise.ExecuteNonQueryAsync(Ct));
        }

        var broken = await Reconciler(db).RunAsync(Ct);
        long[] owners = [.. BanCaVersions.All.Select(version => BanCaGame.JackpotOwnerOf(version, RoomKind.Dragon)).Order()];
        Assert.Equal(2, owners.Length);
        Assert.Equal(
            [400_000_000_001L, 400_000_000_003L, 2_400_000_000_001L, 2_400_000_000_003L, 2_400_000_000_004L],
            Subjects(broken, ReconciliationCheck.BanCaJackpotMovesOnlyWithItsRoom));
        Assert.Equal(owners, Subjects(broken, ReconciliationCheck.BanCaJackpotHoldsItsSeed));
    }

    /// <summary>
    /// Each version's range of jackpot owners — [game × 10^9, (game + 1) × 10^9), the range the reconciliation reads a version's jackpot
    /// moves by — holds every room's jackpot of that version and meets no other version's range: an account is read as one version's
    /// at most.
    /// </summary>
    [Fact]
    public void The_versions_ranges_of_jackpot_owners_never_meet_and_hold_each_rooms_jackpot()
    {
        Assert.Equal(BanCaVersions.All.Length, BanCaVersions.All.Distinct().Count());
        foreach (var version in BanCaVersions.All)
        {
            var (first, next) = (BanCaGame.JackpotOwnerBaseOf(version), BanCaGame.JackpotOwnerBaseOf((short)(version + 1)));
            Assert.True(first > 0 && next > first, $"game {version}: [{first}, {next})");
            foreach (var room in Enum.GetValues<RoomKind>())
            {
                Assert.InRange(BanCaGame.JackpotOwnerOf(version, room), first, next - 1);
            }

            foreach (var other in BanCaVersions.All.Where(other => other != version))
            {
                var (otherFirst, otherNext) = (BanCaGame.JackpotOwnerBaseOf(other), BanCaGame.JackpotOwnerBaseOf((short)(other + 1)));
                Assert.True(next <= otherFirst || otherNext <= first, $"game {version} [{first}, {next}) meets game {other} [{otherFirst}, {otherNext})");
            }
        }
    }

    /// <summary>
    /// The lead's condition 3 of B2a: a session is of its desk's version, and a pop too, by the database's keys (V590) — not only by the
    /// store's INSERT. Each row moved to the other version is refused by its key, even by the owner with the session's guard off.
    /// </summary>
    [Fact]
    public async Task A_session_and_its_pop_are_of_their_desks_version_by_the_databases_keys()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await BanCaWorld.CreateAsync(db, Ct);
        var (_, hunter) = await DragonPopAsync(game, BanCaThiemThuRules.GameId);

        var session = await Assert.ThrowsAsync<PostgresException>(() => AsOwnerWithoutAsync(
            db, "game.banca_session", "trg_banca_session_guard", $"UPDATE game.banca_session SET game_id = 2400 WHERE id = {hunter.SessionId}"));
        Assert.Equal((PostgresErrorCodes.ForeignKeyViolation, "fk_banca_session_desk"), (session.SqlState, session.ConstraintName));

        var pop = await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<object>(
            $"UPDATE game.banca_pop SET game_id = 2400 WHERE session_id = {hunter.SessionId}"));
        Assert.Equal((PostgresErrorCodes.ForeignKeyViolation, "fk_banca_pop_desk_game"), (pop.SqlState, pop.ConstraintName));

        Assert.Equal("400:400", await db.ScalarAsync<string>(
            $"SELECT s.game_id || ':' || p.game_id FROM game.banca_session AS s JOIN game.banca_pop AS p ON p.session_id = s.id WHERE s.id = {hunter.SessionId}"));
    }

    /// <summary>
    /// What makes the popping batch's jackpot its session's own version's (BanCaSessionStore.WritePoppingAsync reads the desk's game id
    /// before its transaction): a desk never changes its version — trg_banca_desk_guard refuses it, even to the owner, on a desk no
    /// session holds to it (V340). The runtime may only close a desk.
    /// </summary>
    [Fact]
    public async Task A_desk_never_changes_its_version()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await BanCaWorld.CreateAsync(db, Ct);
        var desk = await game.DeskAsync(RoomKind.Normal, Ct);

        var owner = await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<object>($"UPDATE game.banca_desk SET game_id = 2400 WHERE id = {desk.Id}"));
        Assert.Equal((PostgresErrorCodes.CheckViolation, "trg_banca_desk_guard"), (owner.SqlState, owner.ConstraintName));
        var runtime = await Assert.ThrowsAsync<PostgresException>(() => game.ExecuteAsAppAsync($"UPDATE game.banca_desk SET game_id = 2400 WHERE id = {desk.Id}"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, runtime.SqlState);
        Assert.Equal(400, await db.ScalarAsync<short>($"SELECT game_id FROM game.banca_desk WHERE id = {desk.Id}"));
    }

    /// <summary>
    /// Option B of the lead (step B2a): a popping batch of a session at a 400 desk that names a 2400 desk is refused by the desk check of
    /// the batch's transaction (BanCaSessionStore.ApplyAsync), under the session's lock — before a row or a coin: neither jackpot moves,
    /// the session stays at its batch. The same batch at its own desk pops.
    /// </summary>
    [Fact]
    public async Task A_popping_batch_that_names_a_desk_of_another_version_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await BanCaWorld.CreateAsync(db, Ct);
        await OpenHaiThanAsync(db);
        var lair = await game.DeskAsync(RoomKind.Dragon, Ct);
        var haiThanLair = await game.Store.OpenDeskAsync(BanCaHaiThanRules.GameId, RoomKind.Dragon, seed: 1_993, preRoll: TimeSpan.FromSeconds(30), Ct);
        var (_, hunter) = await game.OpenAsync(Funds, lair.Id, 0, Ct);
        await game.WriteAsync(BanCaWorld.Batch(hunter, lair, 1, shots: [.. Enumerable.Range(1, 7).Select(id => new BanCaShot(id, Bullet))]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(hunter, lair, 2, hits: [.. Enumerable.Range(1, 6).Select(n => Ball(n, n))]), Ct);
        var before = await StateAsync(db, hunter.SessionId);

        var popping = BanCaWorld.Batch(hunter, lair, 3, hits: [DragonPop(7)]);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => game.Store.WriteAsync(popping with { DeskId = haiThanLair.Id }, Ct));
        Assert.Contains($"sits at desk {lair.Id}, not {haiThanLair.Id}", refused.Message, StringComparison.Ordinal);
        Assert.Equal(before, await StateAsync(db, hunter.SessionId));

        Assert.Single((await game.WriteAsync(popping, Ct)).Pops);
        Assert.Equal("400", await db.ScalarAsync<string>("SELECT string_agg(game_id::text, ',') FROM game.banca_pop"));
    }

    /// <summary>
    /// A compaction keeps a pop's version (V590's ledger.compact_rounds): the jackpot history of each version reads its own pop, kept or
    /// not, before and after its session goes.
    /// </summary>
    [Fact]
    public async Task A_compaction_keeps_each_pops_version()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var game = await BanCaWorld.CreateAsync(db, Ct);
        await OpenHaiThanAsync(db);
        var (_, haiThan) = await DragonPopAsync(game, BanCaHaiThanRules.GameId);
        var (_, thiemThu) = await DragonPopAsync(game, BanCaThiemThuRules.GameId);
        await game.Store.CloseAsync(haiThan.SessionId, Ct);
        await game.Store.CloseAsync(thiemThu.SessionId, Ct);

        // The newest session of each version, which P7b keeps (V357: the newest per game id).
        foreach (var gameId in BanCaVersions.All)
        {
            var desk = await game.Store.OpenDeskAsync(gameId, RoomKind.Normal, seed: 7, preRoll: TimeSpan.Zero, Ct);
            var (_, newest) = await game.OpenAsync(Funds, desk.Id, 0, Ct);
            await game.Store.CloseAsync(newest.SessionId, Ct);
        }

        await world.AgeAsync(TimeSpan.FromDays(40));
        var before = await HistoriesAsync(game);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_pop"));
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"{haiThan.SessionId}:2400,{thiemThu.SessionId}:400"),
            await db.ScalarAsync<string>("SELECT string_agg(session_id || ':' || game_id, ',' ORDER BY pop_id) FROM game.banca_pop_kept"));
        Assert.Equal(before, await HistoriesAsync(game));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    // -----------------------------------------------------------------------------------------------------------------------------

    /// <summary>Version 2400's switch opened, as an operator opens it.</summary>
    private static async Task OpenHaiThanAsync(TestDatabase db) =>
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(BanCaHaiThanRules.GameId, open: true, "the tests", "open for the tests", Ct));

    /// <summary>A new player's session at a new room-3 desk of <paramref name="gameId"/>: six balls, then the seventh pops its jackpot.</summary>
    internal static async Task<(TestPlayer Player, BanCaOpened Session)> DragonPopAsync(BanCaWorld game, short gameId)
    {
        var desk = await game.Store.OpenDeskAsync(gameId, RoomKind.Dragon, seed: 1_993, preRoll: TimeSpan.FromSeconds(30), Ct);
        Assert.Equal(gameId, desk.GameId);
        var (player, hunter) = await game.OpenAsync(Funds, desk.Id, 0, Ct);
        await game.WriteAsync(BanCaWorld.Batch(hunter, desk, 1, shots: [.. Enumerable.Range(1, 7).Select(id => new BanCaShot(id, Bullet))]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(hunter, desk, 2, hits: [.. Enumerable.Range(1, 6).Select(n => Ball(n, n))]), Ct);
        Assert.Single((await game.WriteAsync(BanCaWorld.Batch(hunter, desk, 3, hits: [DragonPop(7)]), Ct)).Pops);
        return (player, hunter);
    }

    /// <summary>A ball at the room's lowest level (2%) at a return of 96%, as BanCaBossStoreTests.</summary>
    private static BanCaHit Ball(long bulletId, int ordinal) =>
        new(bulletId, Dragon, FishKinds.Dragon, 0) { Award = new BanCaAward(BanCaAwardKind.Ball, ordinal, 200, 9_600, null) };

    private static BanCaHit DragonPop(long bulletId) =>
        new(bulletId, Dragon, FishKinds.Dragon, 0) { Pop = new BanCaPopAsk((short)RoomKind.Dragon, BanCaPopCause.DragonBall, null) };

    /// <summary>The players of a version's pop notices from the first pop on (the lobbies' 1008), by their display names.</summary>
    private static async Task<long[]> PopNoticesOfAsync(BanCaWorld game, short gameId, TestDatabase db)
    {
        var pops = await game.Store.ReadPopsAfterAsync(gameId, 0, 10, Ct);
        var players = new List<long>();
        foreach (var pop in pops)
        {
            players.Add(await db.ScalarAsync<long>($"SELECT s.player_id FROM game.banca_pop AS p JOIN game.banca_session AS s ON s.id = p.session_id WHERE p.id = {pop.Id}"));
        }

        return [.. players];
    }

    /// <summary>What a refused batch must leave as it was: the session's batch and sums, every jackpot's balance, the pops.</summary>
    private static Task<string> StateAsync(TestDatabase db, long sessionId) => db.ScalarAsync<string>(
        $"""
        SELECT (SELECT batch_seq || ':' || staked || ':' || won FROM game.banca_session WHERE id = {sessionId})
               || '|' || (SELECT coalesce(string_agg(owner_id || ':' || balance, ',' ORDER BY owner_id), '') FROM ledger.account WHERE kind = {(short)AccountKind.JackpotReal})
               || '|' || (SELECT count(*) FROM game.banca_pop)
               || '|' || (SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'banca:b:{sessionId}:3')
        """);

    /// <summary>Each version's room-3 history, whole: total, then each line's player, bet and amount.</summary>
    private static async Task<string> HistoriesAsync(BanCaWorld game)
    {
        var lines = new List<string>();
        foreach (var version in BanCaVersions.All)
        {
            var page = await game.Store.ReadPopPageAsync(version, (short)RoomKind.Dragon, [], 0, 50, Ct);
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"{version}:{page.Total}") + string.Concat(page.Lines.Select(line =>
                string.Create(CultureInfo.InvariantCulture, $" {line.DisplayName} {line.Bet} {line.Amount}"))));
        }

        Assert.All(lines, line => Assert.Contains(":1 ", line, StringComparison.Ordinal));
        return string.Join(" | ", lines);
    }

    /// <summary>A write as the owner with one trigger of the table off, in a transaction rolled back: what a guard alone would have stopped.</summary>
    private static async Task AsOwnerWithoutAsync(TestDatabase db, string table, string trigger, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var off = new NpgsqlCommand($"ALTER TABLE {table} DISABLE TRIGGER {trigger}", connection, transaction))
        {
            await off.ExecuteNonQueryAsync(Ct);
        }

        await using var write = new NpgsqlCommand(sql, connection, transaction);
        await write.ExecuteNonQueryAsync(Ct);
    }

    private static LedgerReconciler Reconciler(TestDatabase db) =>
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance);

    private static long[] Subjects(ReconciliationReport report, ReconciliationCheck check) =>
        [.. report.Violations.Where(v => v.Check == check && v.Subject is not null).Select(v => v.Subject!.Value).Distinct().Order()];
}
