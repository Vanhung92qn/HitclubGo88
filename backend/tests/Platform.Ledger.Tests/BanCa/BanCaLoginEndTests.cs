using Platform.Infrastructure.Games.BanCa;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.BanCa.BanCaWorld;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// A session's batches ask whether its login lives (V541; docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3.5 — the lead's (b), 2026-11-27): a
/// batch after the login ended (a lock, a forced logout) writes nothing, by either path, and the session's close pays its escrow back as
/// any close does; a batch written before is read back, whatever came since; a lock committed while the batch waits for the session's
/// row refuses it — whole or nothing, never half. The ledger's invariants hold throughout.
/// </summary>
public sealed class BanCaLoginEndTests(PostgresFixture fixture)
{
    private const int Ten = 8;
    private const int Small = 0;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_batch_after_the_login_ended_writes_nothing_by_either_path_and_the_close_pays_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (player, session) = await world.OpenAsync(10_000, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 100)]), Ct);
        var transactions = await world.TransactionsAsync(session.SessionId);

        await EndLoginAsync(db, player.LoginId);

        // A fire (through the ledger) and a miss (no money): both refused, nothing of either written.
        var fire = await world.Store.WriteAsync(Batch(session, desk, 2, shots: [new(2, 100)]), Ct);
        var miss = await world.Store.WriteAsync(Batch(session, desk, 2, hits: [new(1, 41, Small, 0)]), Ct);
        Assert.Equal((null, BanCaWriteFailure.LoginEnded), (fire.Written, fire.Failure));
        Assert.Equal((null, BanCaWriteFailure.LoginEnded), (miss.Written, miss.Failure));
        Assert.Equal(1, await world.SessionAsync<int>(session.SessionId, "batch_seq"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_batch WHERE session_id = {session.SessionId} AND seq = 2"));
        Assert.Equal(transactions, await world.TransactionsAsync(session.SessionId));

        // The close: the bullet in flight refunded, the escrow back in the main account — with no login check of its own.
        var closed = await world.Store.CloseAsync(session.SessionId, Ct);
        Assert.Equal(10_000, closed.CashedOut);
        Assert.Equal(10_000, await world.MainAsync(player, Ct));
        Assert.Equal(0, await world.EscrowAsync(session.SessionId, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_batch_written_before_the_login_ended_is_read_back_not_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (player, session) = await world.OpenAsync(10_000, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 100)]), Ct);
        // A miss: written without a ledger transaction, so no idempotency key answers it again — the session's own row does (step 1).
        var missed = Batch(session, desk, 2, hits: [new(1, 41, Small, 0)]);
        var first = await world.WriteAsync(missed, Ct);
        Assert.Single(first.Missed);

        await EndLoginAsync(db, player.LoginId);

        // Its answer was lost, the seat sends it again: it was written, and it is told so — never refused for what came after.
        var again = await world.Store.WriteAsync(missed, Ct);
        Assert.Equal(BanCaWriteFailure.None, again.Failure);
        Assert.Single(again.Written!.Missed);
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_login_ended_while_the_batch_waits_for_the_session_refuses_it_whole()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (player, session) = await world.OpenAsync(10_000, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 100)]), Ct);

        // The session's row held; the batch waits for it; the login ends meanwhile; the row let go.
        await using var holder = await db.Admin.OpenConnectionAsync(Ct);
        await using var hold = await holder.BeginTransactionAsync(Ct);
        await using (var take = new Npgsql.NpgsqlCommand($"SELECT 1 FROM game.banca_session WHERE id = {session.SessionId} FOR UPDATE", holder, hold))
        {
            await take.ExecuteNonQueryAsync(Ct);
        }

        var write = Task.Run(() => world.Store.WriteAsync(Batch(session, desk, 2, shots: [new(2, 100)], hits: [new(1, 31, Ten, 10)]), Ct), Ct);
        await LockWaits.UntilOneAsync(db, Ct);
        await EndLoginAsync(db, player.LoginId);
        await hold.CommitAsync(Ct);
        var written = await write;

        Assert.Equal((null, BanCaWriteFailure.LoginEnded), (written.Written, written.Failure));
        Assert.Equal(1, await world.SessionAsync<int>(session.SessionId, "batch_seq"));
        var closed = await world.Store.CloseAsync(session.SessionId, Ct);
        Assert.Equal(10_000, closed.CashedOut);
        Assert.Equal(10_000, await world.MainAsync(player, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>The login ended by an admin (V541's revocation 8), as the admin's page does it.</summary>
    private static async Task EndLoginAsync(TestDatabase db, long loginId)
    {
        await using var end = db.Admin.CreateCommand($"UPDATE identity.login SET revoked_at = now(), revoke_reason = 8 WHERE id = {loginId}");
        Assert.Equal(1, await end.ExecuteNonQueryAsync(Ct));
    }

    private static async Task AssertLedgerHoldsAsync(TestDatabase db)
    {
        var report = await LedgerInvariants.CheckAsync(db, Ct);
        Assert.True(report.Accounts > 0);
        Assert.Empty(report.Violations);
    }
}
