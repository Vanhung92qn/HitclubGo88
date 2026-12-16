using System.Globalization;
using Games.BanCa;
using Games.BanCa.ThiemThu;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.BanCa;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Bắn Cá's sessions in the ledger compaction and the statistics (V341, docs/THIET-KE-BAN-CA.md §13): over 30 days a closed session
/// goes whole — its batches, its bullets, its catches, its escrow and every ledger transaction that names it; the game's newest
/// session is kept, and an open one is never touched. Not one balance moves and not one player's lifetime changes by a coin. A request sent again
/// after its session was compacted is refused and moves no money.
/// </summary>
public sealed class BanCaCompactionTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    /// <summary>A fish of ×10 (FishKinds: kind 8).</summary>
    private const int Ten = 8;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Closed_sessions_over_thirty_days_go_whole_the_newest_and_the_open_stay_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var game = await BanCaWorld.CreateAsync(db, Ct);
        var desk = await game.DeskAsync(Ct);

        // A session that caught one fish and missed with another bullet; its third bullet still flies when it closes. The compacted
        // sessions' opens and batches are kept as sent, to be sent again once compacted.
        var (shooterPlayer, shooterIn, shooter) = await OpenKeptAsync(game, desk.Id, 0);
        var shot = BanCaWorld.Batch(shooter, desk, 1, shots: [new(1, 100), new(2, 100), new(3, 100)]);
        var caught = BanCaWorld.Batch(shooter, desk, 2, hits: [new(1, 11, Ten, 10), new(2, 12, Ten, 0)]);
        await game.WriteAsync(shot, Ct);
        await game.WriteAsync(caught, Ct);
        Assert.Single((await game.Store.CloseAsync(shooter.SessionId, Ct)).Refunded);

        // A session topped up from its main account between two batches; one that closed without firing.
        var (topper, topperIn, topped) = await OpenKeptAsync(game, desk.Id, 1);
        var toppedShot = BanCaWorld.Batch(topped, desk, 1, shots: [new(1, 1_000)]);
        var toppedCaught = BanCaWorld.Batch(topped, desk, 2, hits: [new(1, 21, Ten, 10)]);
        await game.WriteAsync(toppedShot, Ct);
        await game.FundAsync(topper, 5_000, Ct);
        Assert.Equal(5_000, (await game.Store.TopUpAsync(topped.SessionId, Ct))!.Amount);
        await game.WriteAsync(toppedCaught, Ct);
        await game.Store.CloseAsync(topped.SessionId, Ct);
        var (idlePlayer, idleIn, idle) = await OpenKeptAsync(game, desk.Id, 2);
        await game.Store.CloseAsync(idle.SessionId, Ct);

        // Open, a bullet in flight: never compacted. The newest, closed: kept.
        var (waiter, open) = await game.OpenAsync(Funds, desk.Id, 3, Ct);
        await game.WriteAsync(BanCaWorld.Batch(open, desk, 1, shots: [new(1, 100)]), Ct);
        var other = await game.DeskAsync(Ct);
        var (_, newest) = await game.OpenAsync(Funds, other.Id, 0, Ct);
        await game.Store.CloseAsync(newest.SessionId, Ct);

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        Assert.Contains(lifetimes, line => line.Contains(string.Create(CultureInfo.InvariantCulture, $" {BanCaThiemThuRules.GameId} 1 0 "), StringComparison.Ordinal));
        await world.AgeAsync(TimeSpan.FromDays(40));

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.BanCaSession);
        Assert.Equal("banca", compacted.Game);
        Assert.Equal(3L, compacted.Rounds);
        Assert.Equal(3L, compacted.RowsDeleted["game.banca_session"]);
        Assert.Equal(5L, compacted.RowsDeleted["game.banca_batch"]);   // the shooter's two and its close's refund; the topper's two
        Assert.Equal(4L, compacted.RowsDeleted["game.banca_bullet"]);
        Assert.Equal(2L, compacted.RowsDeleted["game.banca_kill"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"{open.SessionId},{newest.SessionId}"),
            await db.ScalarAsync<string>("SELECT string_agg(id::text, ',' ORDER BY id) FROM game.banca_session"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction
             WHERE reference_kind = {LedgerReferenceKind.BanCaSession} AND reference_id NOT IN ({open.SessionId}, {newest.SessionId})
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account
             WHERE kind = {(short)AccountKind.BanCaSessionEscrow} AND owner_id IN ({shooter.SessionId}, {topped.SessionId}, {idle.SessionId})
            """)));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // Every request the store took for the three compacted sessions, sent again exactly. The batches (banca:b:{session}:{seq}), the
        // top-up (banca:up:{session}:{n}) and the closes (banca:out:{session}) find no session: a batch and a close throw, the top-up
        // answers none.
        var transactions = await world.TransactionsAsync();
        var written = await world.WrittenAccountsAsync();
        foreach (var batch in new[] { shot, caught, toppedShot, toppedCaught })
        {
            var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => game.Store.WriteAsync(batch, Ct));
            Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"No session {batch.SessionId}."), thrown.Message);
        }

        Assert.Null(await game.Store.TopUpAsync(topped.SessionId, Ct));
        foreach (var session in new[] { shooter, topped, idle })
        {
            var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => game.Store.CloseAsync(session.SessionId, Ct));
            Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"No session {session.SessionId}."), thrown.Message);
        }

        // An open draws its session's id inside the call (banca:in:{session}): the same open again is a new session by its key, and its
        // ticket — unique while the session's row lived — went with the row. What refuses it is the login it carries: a login ends
        // LoginPolicy.LoginLifetime (30 days) after its sign-in, before the session it opened is 30 days closed and can be compacted —
        // a login that lived longer would open a second session with it, taking the whole main balance in. The world keeps logins in
        // the present; these three are aged with their sessions, as they would be.
        Assert.True(LoginPolicy.LoginLifetime <= TimeSpan.FromDays(LedgerCompactor.DetailDays));
        await world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture, $"""
            UPDATE identity.login SET created_at = created_at - interval '40 days', last_used_at = last_used_at - interval '40 days',
                                      expires_at = expires_at - interval '40 days'
             WHERE id IN ({shooterPlayer.LoginId}, {topper.LoginId}, {idlePlayer.LoginId})
            """));
        foreach (var request in new[] { shooterIn, topperIn, idleIn })
        {
            var again = await game.Store.OpenAsync(request, Ct);
            Assert.Null(again.Session);
            Assert.Equal(BanCaOpenRefusal.SessionEnded, again.Refusal);
        }

        Assert.Equal(transactions, await world.TransactionsAsync());
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(written, await world.WrittenAccountsAsync());
        // The only trace: the empty escrow each refused open opened for the id it drew, before its transaction — told, not a fault of
        // the books (the next run sweeps it).
        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        Assert.Equal(3, report.Notices.Count(n => n.Detail.Contains("whose buy-in was refused", StringComparison.Ordinal)));

        // The open session plays on after it: its bullet catches, its close pays the escrow back.
        await game.WriteAsync(BanCaWorld.Batch(open, desk, 2, hits: [new(1, 41, Ten, 10)]), Ct);
        var closed = await game.Store.CloseAsync(open.SessionId, Ct);
        Assert.Equal(Funds - 100 + 1_000, closed.CashedOut);
        Assert.Equal(Funds - 100 + 1_000, await game.MainAsync(waiter, Ct));
    }

    /// <summary>
    /// A boss room's session (V343, V344) goes whole with its awards, its pop and its roar's fish; its room's jackpot — no escrow —
    /// stays, its balance not moved by a coin.
    /// </summary>
    [Fact]
    public async Task A_boss_room_session_goes_whole_with_its_awards_and_pop_and_the_jackpot_keeps_its_balance()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var game = await BanCaWorld.CreateAsync(db, Ct);
        var pond = await game.DeskAsync(Games.BanCa.RoomKind.Frog, Ct);

        var (_, tamer) = await game.OpenAsync(Funds, pond.Id, 0, Ct);
        await game.WriteAsync(BanCaWorld.Batch(tamer, pond, 1, shots: [new(1, 1_000), new(2, 1_000), new(3, 1_000)]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(tamer, pond, 2, hits: [
            new BanCaHit(1, BanCaGame.FrogFishId(1), Games.BanCa.FishKinds.GoldenFrog, 0)
            {
                Award = new BanCaAward(BanCaAwardKind.FrogStage, 1, null, null, 60) { FromStage = 0 },
                Along = [new Games.BanCa.Victim(101, 3, 5)],
            },
            new BanCaHit(2, BanCaGame.FrogFishId(1), Games.BanCa.FishKinds.GoldenFrog, 0) { Award = new BanCaAward(BanCaAwardKind.Coin, 1, null, null, 3) }]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(tamer, pond, 3, hits: [
            new BanCaHit(3, BanCaGame.FrogFishId(1), Games.BanCa.FishKinds.GoldenFrog, 0) { Pop = new BanCaPopAsk(4, BanCaPopCause.FrogCritical, 1) }]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(tamer, pond, 4) with { CannonShots = [11, 12] }, Ct);
        await game.WriteAsync(BanCaWorld.Batch(tamer, pond, 5, hits: [new BanCaHit(11, 201, Ten, 10) { Cannon = true, Boost = 2 }]), Ct);
        await game.Store.CloseAsync(tamer.SessionId, Ct);

        // The game's newest session is kept: one after it.
        var (_, newest) = await game.OpenAsync(Funds, pond.Id, 1, Ct);
        await game.Store.CloseAsync(newest.SessionId, Ct);

        var balances = await world.BalancesAsync();
        var jackpot = await game.JackpotAsync(Games.BanCa.RoomKind.Frog, Ct);
        Assert.True(jackpot >= Games.BanCa.BossJackpots.Seed);
        await world.AgeAsync(TimeSpan.FromDays(40));

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.BanCaSession);
        Assert.Equal(1L, compacted.Rounds);
        Assert.Equal(2L, compacted.RowsDeleted["game.banca_award"]);
        Assert.Equal(1L, compacted.RowsDeleted["game.banca_pop"]);
        Assert.Equal(2L, compacted.RowsDeleted["game.banca_kill"]);       // the roar's fish and the free bullet's catch
        Assert.Equal(3L, compacted.RowsDeleted["game.banca_bullet"]);
        Assert.Equal(1L, compacted.RowsDeleted["game.banca_cannon"]);
        Assert.Equal(2L, compacted.RowsDeleted["game.banca_cannon_shot"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(jackpot, await game.JackpotAsync(Games.BanCa.RoomKind.Frog, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_award") + await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_pop"));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    /// <summary>A new player sat at the desk, with its open request as sent — kept, to be sent again.</summary>
    private static async Task<(TestPlayer Player, BanCaOpenRequest Request, BanCaOpened Session)> OpenKeptAsync(BanCaWorld game, long deskId, short seat)
    {
        var player = await game.Players.PlayerAsync(Funds, Ct);
        var request = BanCaWorld.Request(player, deskId, seat);
        var open = await game.Store.OpenAsync(request, Ct);
        return (player, request, open.Session ?? throw new InvalidOperationException($"The session did not open: {open.Refusal}."));
    }

    /// <summary>The roles that read a session for the statistics and the compaction read its money, not its ticket.</summary>
    [Fact]
    public async Task The_roles_that_read_a_session_for_the_statistics_read_its_money_only()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        foreach (var role in new[] { "ledger_compactor", "admin_board_reader" })
        {
            Assert.True(await db.ScalarAsync<bool>($"SELECT has_column_privilege('{role}', 'game.banca_session', 'cashed_out', 'SELECT')"), role);
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_column_privilege('{role}', 'game.banca_session', 'ticket_hash', 'SELECT')"), role);
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_table_privilege('{role}', 'game.banca_desk', 'SELECT')"), role);
        }
    }
}
