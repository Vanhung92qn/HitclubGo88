using Games.BanCa.ThiemThu;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Games.BanCa;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Compaction;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// Bắn Cá's checks (LedgerReconciler.BanCa.cs, docs/THIET-KE-BAN-CA.md §13): silent on sessions played as they are played — open
/// with a catch and a miss, closed with a refund at the close, topped up, a batch that nets to nothing — and each loud on the one
/// thing it is about, broken on a scratch copy: an escrow against the session's sums, a batch against its transaction, the main
/// account against the buy-in and the close, a transaction no part of the session owns, a bullet gone two ways, batches that do
/// not sum to their session. A session nobody serves and the empty escrow of a refused buy-in are told as notices, which leave a
/// run clean.
/// </summary>
public sealed class BanCaReconciliationTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    /// <summary>A fish of ×10 (FishKinds: kind 8).</summary>
    private const int Ten = 8;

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

    [Fact]
    public async Task Sessions_as_played_reconcile_and_each_check_names_the_session_broken_under_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await BanCaWorld.CreateAsync(db, Ct);
        var desk = await game.DeskAsync(Ct);
        var other = await game.DeskAsync(Ct);

        // Open: one bullet caught, one missed.
        var (_, open) = await game.OpenAsync(Funds, desk.Id, 0, Ct);
        await game.WriteAsync(BanCaWorld.Batch(open, desk, 1, shots: [new(1, 100), new(2, 100)]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(open, desk, 2, hits: [new(1, 11, Ten, 10), new(2, 12, Ten, 0)]), Ct);

        // Closed: a catch and a refund in one batch, a bullet still flying refunded by the close.
        var (_, refunding) = await game.OpenAsync(Funds, desk.Id, 1, Ct);
        await game.WriteAsync(BanCaWorld.Batch(refunding, desk, 1, shots: [new(1, 100), new(2, 100), new(3, 100)]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(refunding, desk, 2, hits: [new(1, 21, Ten, 10)], refunds: [2]), Ct);
        Assert.Single((await game.Store.CloseAsync(refunding.SessionId, Ct)).Refunded);

        // Open, topped up from its main account.
        var (topper, topped) = await game.OpenAsync(Funds, desk.Id, 2, Ct);
        await game.WriteAsync(BanCaWorld.Batch(topped, desk, 1, shots: [new(1, 100)]), Ct);
        await game.FundAsync(topper, 5_000, Ct);
        Assert.Equal(5_000, (await game.Store.TopUpAsync(topped.SessionId, Ct))!.Amount);

        // Closed: a catch, then a batch that nets to nothing (a fire and a refund of the same bet) — no transaction of its own.
        var (_, caught) = await game.OpenAsync(Funds, desk.Id, 3, Ct);
        await game.WriteAsync(BanCaWorld.Batch(caught, desk, 1, shots: [new(1, 100), new(2, 100)]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(caught, desk, 2, hits: [new(1, 31, Ten, 10)]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(caught, desk, 3, shots: [new(3, 100)], refunds: [2]), Ct);
        await game.Store.CloseAsync(caught.SessionId, Ct);

        // Two more open at another desk: one nobody will serve, one whose top-ups will be said wrong.
        var (_, forgotten) = await game.OpenAsync(Funds, other.Id, 0, Ct);
        var (_, miscounted) = await game.OpenAsync(Funds, other.Id, 1, Ct);
        await game.WriteAsync(BanCaWorld.Batch(miscounted, other, 1, shots: [new(1, 100)]), Ct);

        // A buy-in refused at a taken seat: its escrow was opened before its transaction, and stays empty.
        var latecomer = await game.Players.PlayerAsync(Funds, Ct);
        Assert.Equal(BanCaOpenRefusal.SeatTaken, (await game.Store.OpenAsync(BanCaWorld.Request(latecomer, desk.Id, 0), Ct)).Refusal);
        var orphan = await db.ScalarAsync<long>($"SELECT max(owner_id) FROM ledger.account WHERE kind = {(short)AccountKind.BanCaSessionEscrow}");
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_session WHERE id = {orphan}"));

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(clean));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.banca_batch WHERE session_id = {caught.SessionId} AND seq = 3 AND won + refunded - staked = 0"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'banca:b:{caught.SessionId}:3'"));
        Assert.Contains(clean.Notices, n => n.Subject == orphan && n.Detail.Contains("whose buy-in was refused", StringComparison.Ordinal));
        Assert.DoesNotContain(clean.Notices, n => n.Subject == forgotten.SessionId);

        // The open session says it won a coin it was never paid.
        await AsOwnerAsync(db, $"UPDATE game.banca_session SET won = won + 1 WHERE id = {open.SessionId}");
        // A batch of the closed one says it paid a coin more than its transaction moved.
        await AsOwnerAsync(db, $"UPDATE game.banca_batch SET won = won + 1 WHERE session_id = {refunding.SessionId} AND seq = 2");
        // A transaction in the topped-up session's name, under no key of its own.
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.BanCaSessionEscrow, topped.SessionId, Ct);
        Assert.Equal(PostingStatus.Applied, (await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("test:banca-stranger:1"),
                TransactionKind.Transfer,
                [new Posting(house, -1), new Posting(escrow, 1)],
                new LedgerReference(LedgerReferenceKind.BanCaSession, topped.SessionId)),
            Ct)).Status);
        // And one under a batch's key the session has no batch of: a batch is found by its number, and this one is none.
        Assert.Equal(PostingStatus.Applied, (await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From($"banca:b:{topped.SessionId}:999"),
                TransactionKind.Transfer,
                [new Posting(house, -1), new Posting(escrow, 1)],
                new LedgerReference(LedgerReferenceKind.BanCaSession, topped.SessionId)),
            Ct)).Status);
        // A caught bullet said missed, its catch still there: one bullet gone two ways.
        await AsOwnerAsync(db, $"UPDATE game.banca_bullet SET outcome = 1 WHERE session_id = {caught.SessionId} AND bullet_id = 1");
        // Top-ups said that never left a main account.
        await AsOwnerAsync(db, $"UPDATE game.banca_session SET top_ups = top_ups + 5 WHERE id = {miscounted.SessionId}");
        // Half an hour without a batch, nobody serving it.
        await AsOwnerAsync(db, $"UPDATE game.banca_session SET opened_at = opened_at - interval '31 minutes' WHERE id = {forgotten.SessionId}");

        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Equal(Sorted(open.SessionId, topped.SessionId, miscounted.SessionId), Subjects(broken, ReconciliationCheck.BanCaEscrowHoldsWhatTheSessionSays));
        Assert.Equal([refunding.SessionId], Subjects(broken, ReconciliationCheck.BanCaBatchMovedAsItSays));
        Assert.Equal([miscounted.SessionId], Subjects(broken, ReconciliationCheck.BanCaMainMovedAsTheSessionSays));
        Assert.Equal([topped.SessionId], Subjects(broken, ReconciliationCheck.BanCaSessionHasOnlyItsTransactions));
        Assert.Equal(2, broken.Violations.Count(v => v.Check == ReconciliationCheck.BanCaSessionHasOnlyItsTransactions));
        Assert.Equal([caught.SessionId], Subjects(broken, ReconciliationCheck.BanCaBulletGoesOneWay));
        Assert.Equal(Sorted(open.SessionId, refunding.SessionId), Subjects(broken, ReconciliationCheck.BanCaBatchesLeadToTheSession));
        Assert.Contains(broken.Notices, n => n.Subject == forgotten.SessionId && n.Detail.StartsWith($"Bắn Cá session {forgotten.SessionId} ", StringComparison.Ordinal));
    }

    /// <summary>
    /// The special fish (V342): a bomb's blast, the king's soldiers, a squid's laser granted and fired reconcile; a fired laser said to
    /// have spent other than its beam paid, and a plain catch said to have taken a fish along, are each named.
    /// </summary>
    [Fact]
    public async Task Lasers_and_what_catches_take_along_reconcile_and_each_check_names_its_session()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await BanCaWorld.CreateAsync(db, Ct);
        var desk = await game.DeskAsync(Ct);

        // A bomb's blast and the king's soldiers; a squid's laser, fired.
        var (_, featured) = await game.OpenAsync(Funds, desk.Id, 0, Ct);
        await game.WriteAsync(BanCaWorld.Batch(featured, desk, 1, shots: [new(1, 100), new(2, 100), new(3, 100)]), Ct);
        var bomb = new BanCaHit(1, 100, Games.BanCa.FishKinds.BombFish, Games.BanCa.SpecialFish.BombMultiplier) { Along = [new Games.BanCa.Victim(101, 3, 5)] };
        var king = new BanCaHit(2, 200, Games.BanCa.FishKinds.KingFish, 50) { Along = [new Games.BanCa.Victim(201, Games.BanCa.SpecialFish.SoldierKind, 18)] };
        var squid = new BanCaHit(3, 300, Games.BanCa.FishKinds.LaserSquid, Games.BanCa.SpecialFish.SquidMultiplier) { GrantsLaser = Games.BanCa.SpecialFish.LaserBudget };
        var laser = Assert.Single((await game.WriteAsync(BanCaWorld.Batch(featured, desk, 2, hits: [bomb, king, squid]), Ct)).Granted);
        await game.WriteAsync(BanCaWorld.Batch(featured, desk, 3) with { Lasers = [new BanCaLaserShot(laser.LaserId, [new Games.BanCa.Victim(301, Ten, 10)])] }, Ct);

        // A plain catch, to be said to have taken a fish along.
        var (_, plain) = await game.OpenAsync(Funds, desk.Id, 1, Ct);
        await game.WriteAsync(BanCaWorld.Batch(plain, desk, 1, shots: [new(1, 100)]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(plain, desk, 2, hits: [new(1, 400, Ten, 10)]), Ct);

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(clean));
        Assert.Equal(3L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_kill WHERE session_id = {featured.SessionId} AND (cause_fish_id IS NOT NULL OR laser_id IS NOT NULL)"));

        await AsOwnerAsync(db, $"UPDATE game.banca_laser SET spent = spent - 1 WHERE id = {laser.LaserId}");
        await AsOwnerAsync(db,
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won, cause_fish_id, via) VALUES ({desk.Id}, 401, {plain.SessionId}, 1, 2, 0, 100, 2, 200, 400, 1)");

        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Equal([featured.SessionId], Subjects(broken, ReconciliationCheck.BanCaLaserPaidWithinItsBudget));
        Assert.Equal([plain.SessionId], Subjects(broken, ReconciliationCheck.BanCaAlongComesWithItsFeature));
        Assert.Equal([plain.SessionId], Subjects(broken, ReconciliationCheck.BanCaBatchesLeadToTheSession));
        Assert.Empty(Subjects(broken, ReconciliationCheck.BanCaBulletGoesOneWay));
    }

    /// <summary>
    /// Rooms 3 and 4 (V343): a dragon's balls and its pop, a frog's roar, a coin and a critical pop reconcile with their jackpots; a pop
    /// said to have paid other than its jackpot held, a coin into a room's jackpot from no batch of its room, a seed raised over what
    /// its jackpot holds and a roar said to have killed a fish it does not take are each named.
    /// </summary>
    [Fact]
    public async Task The_bosses_and_their_jackpots_reconcile_and_each_check_names_what_breaks_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await BanCaWorld.CreateAsync(db, Ct);
        var lair = await game.DeskAsync(Games.BanCa.RoomKind.Dragon, Ct);
        var pond = await game.DeskAsync(Games.BanCa.RoomKind.Frog, Ct);

        // The dragon: six balls, then its pop.
        var (_, hunter) = await game.OpenAsync(1_000_000, lair.Id, 0, Ct);
        await game.WriteAsync(BanCaWorld.Batch(hunter, lair, 1, shots: [.. Enumerable.Range(1, 7).Select(id => new BanCaShot(id, 1_000))]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(hunter, lair, 2, hits: [.. Enumerable.Range(1, 6).Select(n =>
            new BanCaHit(n, 900, Games.BanCa.FishKinds.Dragon, 0) { Award = new BanCaAward(BanCaAwardKind.Ball, n, 200, 9_600, null) })]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(hunter, lair, 3, hits: [
            new BanCaHit(7, 900, Games.BanCa.FishKinds.Dragon, 0) { Pop = new BanCaPopAsk(3, BanCaPopCause.DragonBall, null) }]), Ct);

        // The frog: its roar and a coin, then a critical shot; the tamer leaves.
        var (_, tamer) = await game.OpenAsync(1_000_000, pond.Id, 0, Ct);
        await game.WriteAsync(BanCaWorld.Batch(tamer, pond, 1, shots: [new(1, 1_000), new(2, 1_000), new(3, 1_000)]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(tamer, pond, 2, hits: [
            new BanCaHit(1, BanCaGame.FrogFishId(1), Games.BanCa.FishKinds.GoldenFrog, 0)
            {
                Award = new BanCaAward(BanCaAwardKind.FrogStage, 1, null, null, 60) { FromStage = 0 },
                Along = [new Games.BanCa.Victim(101, 3, 5)],
            },
            new BanCaHit(2, BanCaGame.FrogFishId(1), Games.BanCa.FishKinds.GoldenFrog, 0) { Award = new BanCaAward(BanCaAwardKind.Coin, 1, null, null, 5) }]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(tamer, pond, 3, hits: [
            new BanCaHit(3, BanCaGame.FrogFishId(1), Games.BanCa.FishKinds.GoldenFrog, 0) { Pop = new BanCaPopAsk(4, BanCaPopCause.FrogCritical, 1) }]), Ct);

        // Its gun: three free bullets, one catching at ×5, one missing, one in flight at the close.
        await game.WriteAsync(BanCaWorld.Batch(tamer, pond, 4) with { CannonShots = [11, 12, 13] }, Ct);
        await game.WriteAsync(BanCaWorld.Batch(tamer, pond, 5, hits: [
            new BanCaHit(11, 201, Ten, 10) { Cannon = true, Boost = 5 }, new BanCaHit(12, 202, Ten, 0) { Cannon = true }]), Ct);
        await game.Store.CloseAsync(tamer.SessionId, Ct);

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(clean));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_pop"));
        Assert.Equal(8L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_award"));
        Assert.Equal("1:1,2:1,3:1", await db.ScalarAsync<string>("SELECT string_agg(outcome || ':' || count, ',' ORDER BY outcome) FROM (SELECT outcome, count(*) FROM game.banca_cannon_shot GROUP BY outcome) AS x"));

        // The jackpot a batch and a pop are reconciled against is their desk's version's (step B1): on Thiềm Thừ's desks, the owner
        // reconciled when 400 was written in the code — 400 000 000 000 plus the room —, and the only jackpots any money moved.
        Assert.Equal(2L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.banca_desk AS d WHERE {BanCaGame.JackpotOwnerSql("d.game_id", "d.room_kind")} = 400000000000 + d.room_kind"));
        Assert.Equal("400000000003,400000000004", await db.ScalarAsync<string>(
            $"SELECT string_agg(DISTINCT a.owner_id::text, ',' ORDER BY a.owner_id::text) FROM ledger.account AS a JOIN ledger.entry AS e ON e.account_id = a.id WHERE a.kind = {(short)AccountKind.JackpotReal}"));

        // The dragon's pop said to have paid a coin more than its jackpot held.
        await AsOwnerAsync(db, $"UPDATE game.banca_pop SET amount = amount + 1 WHERE session_id = {hunter.SessionId}");
        // A coin into room 4's jackpot from the house, in no batch of its room.
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var pondJackpot = await db.Ledger.EnsureAccountAsync(AccountKind.JackpotReal, BanCaGame.JackpotOwnerOf(BanCaThiemThuRules.GameId, RoomKind.Frog), Ct);
        Assert.Equal(PostingStatus.Applied, (await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:banca-jackpot:1"), TransactionKind.Transfer, [new Posting(house, -1), new Posting(pondJackpot, 1)]),
            Ct)).Status);
        // Room 3's seed raised over what its jackpot holds.
        await AsOwnerAsync(db, "UPDATE game.banca_jackpot SET seed = seed * 2 WHERE game_id = 400 AND room_kind = 3");
        // The gun said to have fired one more than its shots; the missed free bullet said caught, with no catch.
        await AsOwnerAsync(db, $"UPDATE game.banca_cannon SET fired = fired + 1 WHERE session_id = {tamer.SessionId}");
        await AsOwnerAsync(db, $"UPDATE game.banca_cannon_shot SET outcome = 2 WHERE session_id = {tamer.SessionId} AND bullet_id = 12");
        // The roar said to have killed a bomb.
        await AsOwnerAsync(db, $"UPDATE game.banca_kill SET fish_kind = {Games.BanCa.FishKinds.BombFish} WHERE session_id = {tamer.SessionId} AND via = 3");

        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Equal([hunter.SessionId], Subjects(broken, ReconciliationCheck.BanCaPopPaidWhatItsJackpotHeld));
        Assert.Equal([400_000_000_004L], Subjects(broken, ReconciliationCheck.BanCaJackpotMovesOnlyWithItsRoom));
        Assert.Equal([400_000_000_003L], Subjects(broken, ReconciliationCheck.BanCaJackpotHoldsItsSeed));
        Assert.Equal([tamer.SessionId], Subjects(broken, ReconciliationCheck.BanCaRoarKilledWithinItsWorth));
        Assert.Equal([tamer.SessionId], Subjects(broken, ReconciliationCheck.BanCaCannonFiresWhatItWasGranted));
        Assert.Equal([tamer.SessionId], Subjects(broken, ReconciliationCheck.BanCaCannonShotGoesOneWay));
        Assert.Equal([hunter.SessionId], Subjects(broken, ReconciliationCheck.BanCaBatchMovedAsItSays));
        Assert.Equal([hunter.SessionId], Subjects(broken, ReconciliationCheck.BanCaBatchesLeadToTheSession));
        Assert.Empty(Subjects(broken, ReconciliationCheck.BanCaBulletGoesOneWay));
    }

    private static long[] Sorted(params long[] sessions) => [.. sessions.Order()];

    private static LedgerReconciler Reconciler(TestDatabase db) =>
        // A threshold no test reaches: no relay runs here (CompactionWorld.Reconciler).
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
