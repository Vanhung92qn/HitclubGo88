using Games.BanCa;
using Games.BanCa.HaiThan;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// Hải Thần's Trấn Hải Thần and lucky fish on the database (step B3b-2: V601, V602; docs/THIET-KE-BAN-CA.md §2.8). A hit on the boss
/// wins a fin, or its next piece of armour only from the pieces broken it was decided at — two seats at once, one wins it —, or its gem,
/// which catches it with its guards alive; once caught, nothing of it stands. A lucky fish is paid its times by a bullet or a beam, and
/// the batch's intent carries them. The database refuses what no rule writes; the reconciliation names what breaks the boss's order,
/// a lucky fish where none is, and what a catch takes along by its desk's version's own rules; a compaction takes a boss's sessions
/// and keeps its row, the books clean.
/// </summary>
public sealed class BanCaMiniBossStoreTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

    /// <summary>Room 1's smallest bullet, in both versions.</summary>
    private const long Bullet = BanCaWorld.LeastBet;

    /// <summary>Trấn Hải Thần's fish id here: the store takes the host's word for it.</summary>
    private const long Boss = 500;

    private const string CheckViolation = "23514";

    /// <summary>Its four guards (34–37: ×80, ×20, ×5, ×40), the fish ids after it.</summary>
    private static readonly Victim[] Guards = [new(501, 34, 80), new(502, 35, 20), new(503, 36, 5), new(504, 37, 40)];

    private static readonly ReconciliationCheck[] Family =
    [
        ReconciliationCheck.BanCaEscrowHoldsWhatTheSessionSays, ReconciliationCheck.BanCaBatchMovedAsItSays,
        ReconciliationCheck.BanCaMainMovedAsTheSessionSays, ReconciliationCheck.BanCaSessionHasOnlyItsTransactions,
        ReconciliationCheck.BanCaBulletGoesOneWay, ReconciliationCheck.BanCaBatchesLeadToTheSession,
        ReconciliationCheck.BanCaLaserPaidWithinItsBudget, ReconciliationCheck.BanCaAlongComesWithItsFeature,
        ReconciliationCheck.BanCaPopPaidWhatItsJackpotHeld, ReconciliationCheck.BanCaJackpotMovesOnlyWithItsRoom,
        ReconciliationCheck.BanCaJackpotHoldsItsSeed, ReconciliationCheck.BanCaRoarKilledWithinItsWorth,
        ReconciliationCheck.BanCaCannonFiresWhatItWasGranted, ReconciliationCheck.BanCaCannonShotGoesOneWay,
        ReconciliationCheck.BanCaMiniBossBrokeInOrder, ReconciliationCheck.BanCaLuckyFishOfItsVersion,
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Its four pieces in their order — shield ×120, trident ×90, bracer ×60, helmet ×30 — and a fin ×7 between them, then its gem with
    /// two guards alive: ×150 for it, ×80 and ×5 along. Its row steps with each piece and ends at 5; the books are clean. A seat after
    /// the catch wins nothing of it: its piece and its gem are misses.
    /// </summary>
    [Fact]
    public async Task Its_pieces_break_in_order_and_its_gem_catches_it_with_its_guards_alive()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (game, desk) = await HaiThanDeskAsync(db);

        var (_, hunter) = await PlayBossAsync(game, desk, seat: 0);

        Assert.Equal("1:5:120:12000,2:1:7:700,3:4:90:9000,4:2:60:6000,5:3:30:3000", await PiecesAsync(db, desk.Id, Boss));
        Assert.Equal("500:0:150:1:15000,501:1:80:1:8000,503:1:5:1:500", await KillsAsync(db, hunter.SessionId));
        Assert.Equal("5:5", await RowAsync(db, desk.Id, Boss));
        Assert.Equal(54_200L, await game.SessionAsync<long>(hunter.SessionId, "won"));
        Assert.Equal(5, await game.Store.ReadMiniBossAsync(desk.Id, Boss, Ct));
        Assert.Null(await game.Store.ReadMiniBossAsync(desk.Id, Boss + 1_000, Ct));

        // Caught: a later seat's piece and gem stand for nothing.
        var (_, late) = await game.OpenAsync(Funds, desk.Id, 1, Ct);
        await game.WriteAsync(BanCaWorld.Batch(late, desk, 1, shots: Shots(1, 2)), Ct);
        var after = await game.WriteAsync(BanCaWorld.Batch(late, desk, 2, hits: [Piece(1, 0), Gem(2)]), Ct);
        Assert.Empty(after.Awards);
        Assert.Empty(after.Caught);
        Assert.Equal([1L, 2], after.Missed.Order());
        Assert.Equal("1:2", await game.BulletAsync(late.SessionId, 1));
        Assert.Equal("1:2", await game.BulletAsync(late.SessionId, 2));
        Assert.Equal("5:5", await RowAsync(db, desk.Id, Boss));

        var report = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(report));
    }

    /// <summary>
    /// Rule 18: two seats, on two hosts, that broke the same piece of the same boss write at once — one wins it, the other's bullet only
    /// missed, five bosses over. A piece decided at a stage the boss is not at does not stand either.
    /// </summary>
    [Fact]
    public async Task Two_seats_that_break_the_same_piece_at_once_one_wins_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (game, desk) = await HaiThanDeskAsync(db);
        var (_, one) = await game.OpenAsync(Funds, desk.Id, 0, Ct);
        var (_, two) = await game.OpenAsync(Funds, desk.Id, 1, Ct);
        var other = game.AnotherStore();
        for (var round = 0; round < 5; round++)
        {
            var boss = Boss + (1_000 * round);
            var seq = (2 * round) + 1;
            var bullet = round + 1;
            await game.WriteAsync(BanCaWorld.Batch(one, desk, seq, shots: [new(bullet, Bullet)]), Ct);
            await game.WriteAsync(BanCaWorld.Batch(two, desk, seq, shots: [new(bullet, Bullet)]), Ct);

            var writes = await Task.WhenAll(
                game.Store.WriteAsync(BanCaWorld.Batch(one, desk, seq + 1, hits: [Piece(bullet, 0, boss)]), Ct),
                other.WriteAsync(BanCaWorld.Batch(two, desk, seq + 1, hits: [Piece(bullet, 0, boss)]), Ct));

            Assert.All(writes, write => Assert.NotNull(write.Written));
            Assert.Equal(1, writes.Sum(write => write.Written!.Awards.Count));
            Assert.Equal(1, writes.Sum(write => write.Written!.Missed.Count));
            Assert.Equal("1:1", await RowAsync(db, desk.Id, boss));
            Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_award WHERE desk_id = {desk.Id} AND boss_fish_id = {boss}"));
        }

        // The shield is broken: a helmet decided at two pieces broken does not stand.
        await game.WriteAsync(BanCaWorld.Batch(one, desk, 11, shots: [new(9, Bullet)]), Ct);
        var stale = await game.WriteAsync(BanCaWorld.Batch(one, desk, 12, hits: [Piece(9, 3)]), Ct);
        Assert.Empty(stale.Awards);
        Assert.Equal([9L], stale.Missed);
        Assert.Equal("1:1", await RowAsync(db, desk.Id, Boss));

        var report = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => Family.Contains(v.Check));
    }

    /// <summary>
    /// A lucky fish ×7 × 3 caught by a bullet, a lucky ×20 × 2 and a plain ×2 in a laser's beam: each paid its multiplier, its row
    /// carrying its times. The batch's intent carries them — the same batch said without its luck is another batch, refused as stale.
    /// The store refuses luck on a miss, beyond 5, outside the multiplier, with anything along, and on a fish taken along.
    /// </summary>
    [Fact]
    public async Task A_lucky_fish_pays_its_times_by_a_bullet_or_a_beam_and_the_batch_carries_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (game, desk) = await HaiThanDeskAsync(db);
        var (_, lucky) = await game.OpenAsync(Funds, desk.Id, 0, Ct);
        await game.WriteAsync(BanCaWorld.Batch(lucky, desk, 1, shots: Shots(1, 3)), Ct);
        var catches = BanCaWorld.Batch(lucky, desk, 2, hits: [
            new BanCaHit(1, 10, 5, 21) { Lucky = 3 },
            new BanCaHit(2, 20, FishKinds.LaserSquid, SpecialFish.SquidMultiplier) { GrantsLaser = SpecialFish.LaserBudget }]);
        var laser = Assert.Single((await game.WriteAsync(catches, Ct)).Granted);
        await game.WriteAsync(BanCaWorld.Batch(lucky, desk, 3) with
        {
            Lasers = [new BanCaLaserShot(laser.LaserId, [new Victim(30, 15, 40) { Lucky = 2 }, new Victim(31, 0, 2)])],
        }, Ct);

        Assert.Equal("10:0:21:3:2100,20:0:50:1:5000,30:2:40:2:4000,31:2:2:1:200", await KillsAsync(db, lucky.SessionId));

        // The same batch again: applied before. Without its luck: another batch under the same number.
        Assert.NotNull((await game.Store.WriteAsync(catches, Ct)).Written);
        var unlucky = catches with { Hits = [catches.Hits[0] with { Lucky = LuckyFish.None }, catches.Hits[1]] };
        Assert.Equal(BanCaWriteFailure.Stale, (await game.Store.WriteAsync(unlucky, Ct)).Failure);

        BanCaHit[][] refused =
        [
            [new BanCaHit(4, 11, 5, 0) { Lucky = 2 }],
            [new BanCaHit(4, 11, 5, 42) { Lucky = 6 }],
            [new BanCaHit(4, 11, 5, 22) { Lucky = 3 }],
            [new BanCaHit(4, 12, FishKinds.BombFish, SpecialFish.BombMultiplier) { Lucky = 2, Along = [new Victim(13, 5, 7)] }],
            [new BanCaHit(4, 12, FishKinds.BombFish, SpecialFish.BombMultiplier) { Along = [new Victim(13, 5, 14) { Lucky = 2 }] }],
        ];
        foreach (var hits in refused)
        {
            await Assert.ThrowsAsync<ArgumentException>(() => game.Store.WriteAsync(BanCaWorld.Batch(lucky, desk, 4, hits: hits), Ct));
        }

        await Assert.ThrowsAsync<ArgumentException>(() => game.Store.WriteAsync(BanCaWorld.Batch(lucky, desk, 4) with
        {
            Lasers = [new BanCaLaserShot(laser.LaserId, [new Victim(32, 15, 41) { Lucky = 2 }])],
        }, Ct));

        var report = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(report));
    }

    /// <summary>
    /// What the store refuses of a hit on the boss (a piece off its order or its price, a gem not ×150, a gem taking a fish no guard), and
    /// what the database refuses whatever writes it: a lucky fish taken along or its times outside its multiplier (ck_banca_kill_lucky), a
    /// piece at another's price (ck_banca_award_kind), a piece twice (uq_banca_award_piece), a boss's row stepping down
    /// (trg_banca_miniboss_guard), a boss's row at a desk of Thiềm Thừ (fk_banca_miniboss_desk).
    /// </summary>
    [Fact]
    public async Task The_store_and_the_database_refuse_what_no_rule_writes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (game, desk) = await HaiThanDeskAsync(db);
        var (_, hunter) = await PlayBossAsync(game, desk, seat: 0);

        BanCaHit[] wrong =
        [
            Piece(7, 1) with { Award = Piece(7, 1).Award! with { FromStage = 0 } },
            Piece(7, 0) with { Award = Piece(7, 0).Award! with { Multiplier = 90 } },
            new BanCaHit(7, Boss, MiniBoss.Kind, 0) { Award = new BanCaAward(BanCaAwardKind.BossItem, (int)MiniBossItem.Fin, null, null, 11) },
            new BanCaHit(7, Boss, MiniBoss.Kind, 0) { Award = new BanCaAward(BanCaAwardKind.BossItem, (int)MiniBossItem.Gem, null, null, 150) { FromStage = 4 } },
            new BanCaHit(7, Boss + 1, 5, 0) { Award = new BanCaAward(BanCaAwardKind.BossItem, (int)MiniBossItem.Fin, null, null, 5) },
            Gem(7) with { Multiplier = 149 },
            Gem(7, new Victim(505, 5, 7)),
        ];
        foreach (var hit in wrong)
        {
            await Assert.ThrowsAsync<ArgumentException>(() => game.Store.WriteAsync(BanCaWorld.Batch(hunter, desk, 5, hits: [hit]), Ct));
        }

        await AssertRefusedAsync(game,
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won, cause_fish_id, via, lucky) VALUES ({desk.Id}, 900, {hunter.SessionId}, 6, 4, 5, 100, 14, 1400, {Boss}, 1, 2)",
            CheckViolation, "ck_banca_kill_lucky");
        await AssertRefusedAsync(game,
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won, via, lucky) VALUES ({desk.Id}, 900, {hunter.SessionId}, 1, 1, 5, 100, 7, 700, 0, 2)",
            CheckViolation, "ck_banca_kill_lucky");
        await AssertRefusedAsync(game,
            $"INSERT INTO game.banca_award (session_id, bullet_id, desk_id, seq, boss_fish_id, kind, ordinal, bet, multiplier, won) VALUES ({hunter.SessionId}, 6, {desk.Id}, 4, {Boss + 1}, 4, 5, 100, 90, 9000)",
            CheckViolation, "ck_banca_award_kind");
        await AssertRefusedAsync(game,
            $"UPDATE game.banca_miniboss SET stage = 3, version = version + 1 WHERE desk_id = {desk.Id} AND boss_fish_id = {Boss}",
            CheckViolation, "trg_banca_miniboss_guard");
        var thiemThu = await game.DeskAsync(Ct);
        await AssertRefusedAsync(game, $"INSERT INTO game.banca_miniboss (desk_id, boss_fish_id) VALUES ({thiemThu.Id}, {Boss})", "23503", "fk_banca_miniboss_desk");

        // A piece twice: the index refuses it even to the owner with every trigger off.
        var twice = await Assert.ThrowsAsync<PostgresException>(() => AsOwnerAsync(db,
            $"INSERT INTO game.banca_award (session_id, bullet_id, desk_id, seq, boss_fish_id, kind, ordinal, bet, multiplier, won) VALUES ({hunter.SessionId}, 7, {desk.Id}, 4, {Boss}, 4, 5, 100, 120, 12000)"));
        Assert.Equal(("23505", "uq_banca_award_piece"), (twice.SqlState, twice.ConstraintName));
        Assert.Equal("5:5", await RowAsync(db, desk.Id, Boss));
    }

    /// <summary>
    /// Only its gem catches Trấn Hải Thần: a bomb that takes it along and a laser whose beam takes it are refused before anything is
    /// written — no batch, no kill of it, no award, the bomb's bullet still flying, its row where its shield left it — and the same
    /// batches with a plain fish in its place are written under the same numbers.
    /// </summary>
    [Fact]
    public async Task No_catch_takes_the_boss_along_and_no_laser_beam_takes_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (game, desk) = await HaiThanDeskAsync(db);
        var (_, hunter) = await game.OpenAsync(Funds, desk.Id, 0, Ct);
        await game.WriteAsync(BanCaWorld.Batch(hunter, desk, 1, shots: Shots(1, 3)), Ct);
        var laser = Assert.Single((await game.WriteAsync(BanCaWorld.Batch(hunter, desk, 2, hits: [
            Piece(1, 0),
            new BanCaHit(2, 20, FishKinds.LaserSquid, SpecialFish.SquidMultiplier) { GrantsLaser = SpecialFish.LaserBudget }]), Ct)).Granted);
        var won = await game.SessionAsync<long>(hunter.SessionId, "won");

        BanCaHit Bomb(Victim along) => new(3, 30, FishKinds.BombFish, SpecialFish.BombMultiplier) { Along = [along] };
        BanCaBatch Beam(int seq, Victim victim) => BanCaWorld.Batch(hunter, desk, seq) with { Lasers = [new BanCaLaserShot(laser.LaserId, [victim])] };
        var boss = new Victim(Boss, MiniBoss.Kind, MiniBoss.GemMultiplier);
        BanCaBatch[] refused = [BanCaWorld.Batch(hunter, desk, 3, hits: [Bomb(boss)]), Beam(3, boss with { Multiplier = SpecialFish.LaserBudget })];
        foreach (var batch in refused)
        {
            await Assert.ThrowsAsync<ArgumentException>(() => game.Store.WriteAsync(batch, Ct));
        }

        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_batch WHERE session_id = {hunter.SessionId} AND seq >= 3"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_kill WHERE desk_id = {desk.Id} AND fish_id = {Boss}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_award WHERE desk_id = {desk.Id} AND boss_fish_id = {Boss}"));
        Assert.Equal("flying", await game.BulletAsync(hunter.SessionId, 3));
        Assert.Equal("1:1", await RowAsync(db, desk.Id, Boss));
        Assert.Equal(won, await game.SessionAsync<long>(hunter.SessionId, "won"));

        // A plain fish in its place: the same numbers are free, and taken.
        var bombed = await game.WriteAsync(BanCaWorld.Batch(hunter, desk, 3, hits: [Bomb(new Victim(31, 5, 7))]), Ct);
        Assert.Equal([31L], bombed.Along.Select(along => along.FishId));
        await game.WriteAsync(Beam(4, new Victim(32, 5, 7)), Ct);
        Assert.Equal("20:0:50:1:5000,30:0:30:1:3000,31:1:7:1:700,32:2:7:1:700", await KillsAsync(db, hunter.SessionId));
        Assert.Equal("1:1", await RowAsync(db, desk.Id, Boss));

        var report = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(report));
    }

    /// <summary>
    /// The reconciliation's new checks and the per-version along. Silent on a boss played as it is played; then each names what breaks it:
    /// a fin at a desk of Thiềm Thừ and two pieces written out of their order (the desks), a lucky catch at Thiềm Thừ (its session), a
    /// bomb of Thiềm Thừ taking a kind only Hải Thần has (plain in the union of the versions, not in its own) and the boss's catch taking
    /// a fish no guard (their sessions).
    /// </summary>
    [Fact]
    public async Task Each_check_names_what_breaks_the_boss_or_a_lucky_fish_and_a_catch_takes_along_by_its_versions_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (game, haiThan) = await HaiThanDeskAsync(db);
        var (_, hunter) = await PlayBossAsync(game, haiThan, seat: 0);

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));

        // Thiềm Thừ's desk: what a host of it never decides, written as a host would.
        var thiemThu = await game.DeskAsync(Ct);
        var (_, bomber) = await game.OpenAsync(Funds, thiemThu.Id, 0, Ct);
        await game.WriteAsync(BanCaWorld.Batch(bomber, thiemThu, 1, shots: Shots(1, 1)), Ct);
        await game.WriteAsync(BanCaWorld.Batch(bomber, thiemThu, 2, hits: [
            new BanCaHit(1, 100, FishKinds.BombFish, SpecialFish.BombMultiplier) { Along = [new Victim(101, 34, 80)] }]), Ct);
        var (_, stray) = await game.OpenAsync(Funds, thiemThu.Id, 1, Ct);
        await game.WriteAsync(BanCaWorld.Batch(stray, thiemThu, 1, shots: Shots(1, 2)), Ct);
        await game.WriteAsync(BanCaWorld.Batch(stray, thiemThu, 2, hits: [
            new BanCaHit(1, 200, 8, 30) { Lucky = 3 },
            new BanCaHit(2, Boss, MiniBoss.Kind, 0) { Award = new BanCaAward(BanCaAwardKind.BossItem, (int)MiniBossItem.Fin, null, null, 4) }]), Ct);

        // Hải Thần's boss: its trident written before its shield; a guard taken along said to be a plain fish of kind 5.
        await AsOwnerAsync(db, $"UPDATE game.banca_award SET won_at = won_at - interval '1 hour' WHERE desk_id = {haiThan.Id} AND boss_fish_id = {Boss} AND ordinal = 4");
        await AsOwnerAsync(db, $"UPDATE game.banca_kill SET fish_kind = 5 WHERE desk_id = {haiThan.Id} AND fish_id = 503");

        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Equal(Sorted(haiThan.Id, thiemThu.Id), Subjects(broken, ReconciliationCheck.BanCaMiniBossBrokeInOrder));
        Assert.Equal([stray.SessionId], Subjects(broken, ReconciliationCheck.BanCaLuckyFishOfItsVersion));
        Assert.Equal(Sorted(hunter.SessionId, bomber.SessionId), Subjects(broken, ReconciliationCheck.BanCaAlongComesWithItsFeature));
    }

    /// <summary>
    /// ledger.compact_rounds takes a boss's sessions (V590's, unchanged: game.banca_miniboss is the desk's, as game.banca_frog): one that
    /// broke its first two pieces, aged and compacted, while the newest session of Hải Thần — its last two pieces and its catch, lucky fish
    /// beside — is kept (P7b keeps the newest of each game). The boss's row stays at 5 and every check is silent: the pieces left are
    /// within its stage.
    /// </summary>
    [Fact]
    public async Task A_compaction_takes_a_bosss_session_and_keeps_its_row_and_the_books_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var (game, desk) = await HaiThanDeskAsync(db);

        var (_, early) = await game.OpenAsync(Funds, desk.Id, 0, Ct);
        await game.WriteAsync(BanCaWorld.Batch(early, desk, 1, shots: Shots(1, 3)), Ct);
        await game.WriteAsync(BanCaWorld.Batch(early, desk, 2, hits: [Piece(1, 0), Piece(2, 1), new BanCaHit(3, 10, 5, 14) { Lucky = 2 }]), Ct);
        await game.Store.CloseAsync(early.SessionId, Ct);

        var (_, newest) = await game.OpenAsync(Funds, desk.Id, 1, Ct);
        await game.WriteAsync(BanCaWorld.Batch(newest, desk, 1, shots: Shots(1, 4)), Ct);
        await game.WriteAsync(BanCaWorld.Batch(newest, desk, 2, hits: [Piece(1, 2), Piece(2, 3), Gem(3, Guards), new BanCaHit(4, 11, 5, 35) { Lucky = 5 }]), Ct);
        await game.Store.CloseAsync(newest.SessionId, Ct);

        await world.AgeAsync(TimeSpan.FromDays(40));
        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_session WHERE id = {early.SessionId}"));
        Assert.Equal("1:2:60:6000,2:3:30:3000", await PiecesAsync(db, desk.Id, Boss));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_kill WHERE session_id = {early.SessionId}"));
        Assert.Equal("11:0:35:5:3500", await db.ScalarAsync<string>(
            $"SELECT string_agg(fish_id || ':' || via || ':' || multiplier || ':' || lucky || ':' || won, ',' ORDER BY fish_id) FROM game.banca_kill WHERE lucky > 1"));
        Assert.Equal("5:5", await RowAsync(db, desk.Id, Boss));

        var report = await world.Reconciler().RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(report));
    }

    // -----------------------------------------------------------------------------------------------------------------------------

    /// <summary>A room-1 desk of Hải Thần, its switch (closed by V590) opened as an operator would, beside Thiềm Thừ's (open).</summary>
    private static async Task<(BanCaWorld Game, BanCaDeskRow Desk)> HaiThanDeskAsync(TestDatabase db)
    {
        var game = await BanCaWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(BanCaHaiThanRules.GameId, open: true, "the tests", "open for the tests", Ct));
        var desk = await game.Store.OpenDeskAsync(BanCaHaiThanRules.GameId, RoomKind.Normal, seed: 1_999, preRoll: TimeSpan.FromSeconds(30), Ct);
        Assert.Equal(BanCaHaiThanRules.GameId, desk.GameId);
        return (game, desk);
    }

    /// <summary>
    /// A new player at <paramref name="seat"/> plays the boss through: its shield, a fin ×7 and its trident; its bracer and its helmet; its
    /// gem with its first and third guards alive. Batches 1–4.
    /// </summary>
    private static async Task<(TestPlayer Player, BanCaOpened Session)> PlayBossAsync(BanCaWorld game, BanCaDeskRow desk, short seat)
    {
        var (player, hunter) = await game.OpenAsync(Funds, desk.Id, seat, Ct);
        await game.WriteAsync(BanCaWorld.Batch(hunter, desk, 1, shots: Shots(1, 6)), Ct);
        var first = await game.WriteAsync(BanCaWorld.Batch(hunter, desk, 2, hits: [Piece(1, 0), Fin(2, 7), Piece(3, 1)]), Ct);
        Assert.Equal([1L, 2, 3], first.Awards.Select(award => award.BulletId));
        await game.WriteAsync(BanCaWorld.Batch(hunter, desk, 3, hits: [Piece(4, 2), Piece(5, 3)]), Ct);
        var gem = await game.WriteAsync(BanCaWorld.Batch(hunter, desk, 4, hits: [Gem(6, Guards[0], Guards[2])]), Ct);
        var caught = Assert.Single(gem.Caught);
        Assert.Equal((Boss, MiniBoss.Kind, MiniBoss.GemMultiplier, 15_000L), (caught.FishId, caught.FishKind, caught.Multiplier, caught.Won));
        Assert.Equal([501L, 503], gem.Along.Select(along => along.FishId).Order());
        return (player, hunter);
    }

    private static BanCaShot[] Shots(long first, long last) => [.. Enumerable.Range((int)first, (int)(last - first + 1)).Select(id => new BanCaShot(id, Bullet))];

    /// <summary>The boss's next piece decided at <paramref name="broken"/> pieces broken, at its price.</summary>
    private static BanCaHit Piece(long bulletId, int broken, long boss = Boss) =>
        new(bulletId, boss, MiniBoss.Kind, 0)
        {
            Award = new BanCaAward(BanCaAwardKind.BossItem, (int)MiniBoss.BreakOrder[broken], null, null, MiniBoss.MultiplierOf(MiniBoss.BreakOrder[broken])) { FromStage = broken },
        };

    private static BanCaHit Fin(long bulletId, int multiplier) =>
        new(bulletId, Boss, MiniBoss.Kind, 0) { Award = new BanCaAward(BanCaAwardKind.BossItem, (int)MiniBossItem.Fin, null, null, multiplier) };

    private static BanCaHit Gem(long bulletId, params Victim[] guards) => new(bulletId, Boss, MiniBoss.Kind, MiniBoss.GemMultiplier) { Along = guards };

    /// <summary>The boss's awards: bullet, ItemID, multiplier, pay — in the order they were written.</summary>
    private static Task<string> PiecesAsync(TestDatabase db, long deskId, long boss) => db.ScalarAsync<string>(
        $"SELECT string_agg(bullet_id || ':' || ordinal || ':' || multiplier || ':' || won, ',' ORDER BY won_at, bullet_id) FROM game.banca_award WHERE desk_id = {deskId} AND boss_fish_id = {boss} AND kind = 4");

    /// <summary>A session's kills: fish, via, multiplier, times, pay.</summary>
    private static Task<string> KillsAsync(TestDatabase db, long sessionId) => db.ScalarAsync<string>(
        $"SELECT string_agg(fish_id || ':' || via || ':' || multiplier || ':' || lucky || ':' || won, ',' ORDER BY fish_id) FROM game.banca_kill WHERE session_id = {sessionId}");

    /// <summary>The boss's row: stage, version.</summary>
    private static Task<string> RowAsync(TestDatabase db, long deskId, long boss) =>
        db.ScalarAsync<string>($"SELECT stage || ':' || version FROM game.banca_miniboss WHERE desk_id = {deskId} AND boss_fish_id = {boss}");

    /// <summary>A statement of the RUNTIME role the database refuses, by the constraint named.</summary>
    private static async Task AssertRefusedAsync(BanCaWorld game, string sql, string state, string constraint)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() => game.ExecuteAsAppAsync(sql));
        Assert.Equal((state, constraint), (refused.SqlState, refused.ConstraintName));
    }

    private static long[] Sorted(params long[] subjects) => [.. subjects.Order()];

    private static LedgerReconciler Reconciler(TestDatabase db) =>
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance);

    private static long[] Subjects(ReconciliationReport report, ReconciliationCheck check) =>
        [.. report.Violations.Where(v => v.Check == check && v.Subject is not null).Select(v => v.Subject!.Value).Distinct().Order()];

    /// <summary>A write no role of the game may make, as the owner with the triggers off: what a broken row looks like.</summary>
    private static async Task AsOwnerAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var write = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await write.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }
}
