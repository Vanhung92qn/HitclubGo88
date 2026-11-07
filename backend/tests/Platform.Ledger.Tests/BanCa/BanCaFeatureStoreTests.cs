using Games.BanCa;
using Npgsql;
using Platform.Infrastructure.Games.BanCa;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.BanCa.BanCaWorld;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// The special fish's money (V342, docs/THIET-KE-BAN-CA.md §9.1) on real PostgreSQL through the runtime role: what a catch takes
/// along is paid once, the fish another player killed first skipped; a squid grants one laser at a time, held 24 hours; a laser
/// fires once, within its budget, at its own bet, and not once expired; a batch with all of it sent again is read back whole.
/// After every test the ledger's own invariants hold.
/// </summary>
public sealed class BanCaFeatureStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    // Kinds of the catalogue (FishKinds.cs): 0 pays 2, 3 pays 5, 8 pays 10, 19 pays 100.
    private const int Two = 0;
    private const int Five = 3;
    private const int Ten = 8;
    private const int Hundred = 19;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_catch_pays_what_it_takes_along_once_and_skips_what_another_killed_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (_, bomber) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        var (_, rival) = await world.OpenAsync(Funds, desk.Id, 1, Ct);
        await world.WriteAsync(Batch(rival, desk, 1, shots: [new(1, 100)]), Ct);
        await world.WriteAsync(Batch(rival, desk, 2, hits: [new(1, 102, Ten, 10)]), Ct);

        // The bomb (×30) takes ×5 and ×10 along; the ×10 is the rival's already.
        await world.WriteAsync(Batch(bomber, desk, 1, shots: [new(1, 200)]), Ct);
        var bomb = new BanCaHit(1, 100, FishKinds.BombFish, SpecialFish.BombMultiplier) { Along = [new Victim(101, Five, 5), new Victim(102, Ten, 10)] };
        var written = await world.WriteAsync(Batch(bomber, desk, 2, hits: [bomb]), Ct);

        Assert.Equal(100, Assert.Single(written.Caught).FishId);
        Assert.Equal(new BanCaAlong(100, 101, Five, 200, 5, 1_000), Assert.Single(written.Along));
        Assert.Equal((200L * 30) + 1_000, written.Won);
        Assert.Equal(Funds - 200 + (200 * 30) + 1_000, await world.EscrowAsync(bomber.SessionId, Ct));
        Assert.Equal($"100:{bomber.SessionId}:|101:{bomber.SessionId}:100|102:{rival.SessionId}:", await db.ScalarAsync<string>(
            $"SELECT string_agg(fish_id || ':' || session_id || ':' || coalesce(cause_fish_id::text, ''), '|' ORDER BY fish_id) FROM game.banca_kill WHERE desk_id = {desk.Id}"));
        Assert.Equal((200L * 30) + 1_000, await world.SessionAsync<long>(bomber.SessionId, "won"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_squid_grants_one_laser_held_a_day_and_a_second_squid_none_while_one_is_held()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (player, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 500), new(2, 1_000)]), Ct);

        var first = await world.WriteAsync(Batch(session, desk, 2, hits: [Squid(1, 300)]), Ct);
        var laser = Assert.Single(first.Granted);
        Assert.Equal((300L, 500L, SpecialFish.LaserBudget), (laser.SquidFishId, laser.Bet, laser.Budget));
        Assert.InRange(laser.ExpiresAt - DateTimeOffset.UtcNow, TimeSpan.FromHours(23.9), TimeSpan.FromHours(24.1));
        Assert.Equal(laser, await world.Store.ReadHeldLaserAsync(player.Id, Ct));

        // Another squid while the laser is held: its catch pays its ×50 and grants nothing.
        var second = await world.WriteAsync(Batch(session, desk, 3, hits: [Squid(2, 301)]), Ct);
        Assert.Empty(second.Granted);
        Assert.Equal(1_000L * SpecialFish.SquidMultiplier, second.Won);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_laser WHERE player_id = {player.Id}"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_laser_fires_once_within_its_budget_at_its_own_bet_and_its_beam_skips_what_another_killed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (player, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        var (_, rival) = await world.OpenAsync(Funds, desk.Id, 1, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 300)]), Ct);
        var laser = Assert.Single((await world.WriteAsync(Batch(session, desk, 2, hits: [Squid(1, 300)]), Ct)).Granted);
        await world.WriteAsync(Batch(rival, desk, 1, shots: [new(1, 100)]), Ct);
        await world.WriteAsync(Batch(rival, desk, 2, hits: [new(1, 203, Five, 5)]), Ct);

        // ×100 fills the budget: the ×2 after it no longer fits; the ×5 is the rival's already.
        var beam = new BanCaLaserShot(laser.LaserId, [new Victim(203, Five, 5), new Victim(201, Hundred, 100), new Victim(202, Two, 2)]);
        var escrow = await world.EscrowAsync(session.SessionId, Ct);
        var fired = await world.WriteAsync(Batch(session, desk, 3) with { Lasers = [beam] }, Ct);

        var shot = Assert.Single(fired.Lasers);
        Assert.True(shot.Fired);
        Assert.Equal([new BanCaAlong(null, 201, Hundred, 300, 100, 30_000)], shot.Killed);
        Assert.Equal(escrow + 30_000, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal("2|100", await db.ScalarAsync<string>($"SELECT status || '|' || spent FROM game.banca_laser WHERE id = {laser.LaserId}"));
        Assert.Null(await world.Store.ReadHeldLaserAsync(player.Id, Ct));

        // Fired again: nothing — it fires once.
        var again = await world.WriteAsync(Batch(session, desk, 4) with { Lasers = [beam with { Beam = [new Victim(202, Two, 2)] }] }, Ct);
        Assert.False(Assert.Single(again.Lasers).Fired);
        Assert.Equal(0, again.Won);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_kill WHERE desk_id = {desk.Id} AND fish_id = 202"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task An_expired_laser_fires_nothing_and_the_next_squid_grants_a_new_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (player, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 100), new(2, 100)]), Ct);
        var laser = Assert.Single((await world.WriteAsync(Batch(session, desk, 2, hits: [Squid(1, 300)]), Ct)).Granted);
        await AsOwnerAsync(db, $"UPDATE game.banca_laser SET granted_at = granted_at - interval '25 hours', expires_at = expires_at - interval '25 hours' WHERE id = {laser.LaserId}");

        Assert.Null(await world.Store.ReadHeldLaserAsync(player.Id, Ct));
        var late = await world.WriteAsync(Batch(session, desk, 3) with { Lasers = [new BanCaLaserShot(laser.LaserId, [new Victim(201, Ten, 10)])] }, Ct);
        Assert.False(Assert.Single(late.Lasers).Fired);
        Assert.Equal(0, late.Won);

        var next = Assert.Single((await world.WriteAsync(Batch(session, desk, 4, hits: [Squid(2, 301)]), Ct)).Granted);
        Assert.NotEqual(laser.LaserId, next.LaserId);
        Assert.Equal($"{laser.LaserId}:3,{next.LaserId}:1", await db.ScalarAsync<string>(
            $"SELECT string_agg(id || ':' || status, ',' ORDER BY id) FROM game.banca_laser WHERE player_id = {player.Id}"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_batch_with_features_sent_again_is_read_back_whole_and_written_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 100), new(2, 100)]), Ct);
        var held = Assert.Single((await world.WriteAsync(Batch(session, desk, 2, hits: [Squid(1, 300)]), Ct)).Granted);
        var king = new BanCaHit(2, 400, FishKinds.KingFish, 61) { Along = [new Victim(401, SpecialFish.SoldierKind, 18), new Victim(402, SpecialFish.SoldierKind, 18)] };
        var batch = Batch(session, desk, 3, hits: [king]) with { Lasers = [new BanCaLaserShot(held.LaserId, [new Victim(501, Ten, 10)])] };

        var first = await world.WriteAsync(batch, Ct);
        var again = await world.WriteAsync(batch, Ct);

        Assert.Equal((100L * (61 + 18 + 18)) + (100L * 10), first.Won);
        Assert.Equal(first.Won, again.Won);
        Assert.Equal(first.Escrow, again.Escrow);
        Assert.Equal(first.Caught, again.Caught);
        Assert.Equal(first.Along, again.Along);
        Assert.Equal(first.Lasers.Select(laser => (laser.LaserId, laser.Fired, laser.Bet)), again.Lasers.Select(laser => (laser.LaserId, laser.Fired, laser.Bet)));
        Assert.Equal(first.Lasers[0].Killed, again.Lasers[0].Killed);
        // The buy-in, the charges, the squid, this batch: once.
        Assert.Equal(4L, await world.TransactionsAsync(session.SessionId));
        Assert.Equal(5L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_kill WHERE session_id = {session.SessionId}"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task The_rows_refuse_a_fish_with_no_source_or_one_taken_along_with_no_catch()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 100)]), Ct);
        await world.WriteAsync(Batch(session, desk, 2, hits: [new(1, 11, Ten, 10)]), Ct);

        string[] broken =
        [
            // Neither a bullet nor a laser.
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won) VALUES ({desk.Id}, 12, {session.SessionId}, NULL, 2, {Ten}, 100, 10, 1000)",
            // Taken along with a catch that is not there.
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won, cause_fish_id, via) VALUES ({desk.Id}, 13, {session.SessionId}, 1, 2, {Ten}, 100, 10, 1000, 99, 1)",
            // A second fish of the bullet's own.
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won) VALUES ({desk.Id}, 14, {session.SessionId}, 1, 2, {Ten}, 100, 10, 1000)",
        ];
        foreach (var sql in broken)
        {
            await Assert.ThrowsAsync<PostgresException>(async () => await world.ExecuteAsAppAsync(sql));
        }

        // Taken along with the bullet's catch: accepted.
        await world.ExecuteAsAppAsync(
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won, cause_fish_id, via) VALUES ({desk.Id}, 15, {session.SessionId}, 1, 2, {Ten}, 100, 10, 1000, 11, 1)");
    }

    private static BanCaHit Squid(long bulletId, long fishId) =>
        new(bulletId, fishId, FishKinds.LaserSquid, SpecialFish.SquidMultiplier) { GrantsLaser = SpecialFish.LaserBudget };

    private static async Task AssertLedgerHoldsAsync(TestDatabase db)
    {
        var report = await LedgerInvariants.CheckAsync(db, Ct);
        Assert.True(report.Accounts > 0);
        Assert.Empty(report.Violations);
    }

    /// <summary>A write no role of the game may make, as the owner with the triggers off.</summary>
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
