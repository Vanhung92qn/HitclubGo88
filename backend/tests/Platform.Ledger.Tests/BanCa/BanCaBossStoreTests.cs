using Games.BanCa;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BanCa;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.BanCa.BanCaWorld;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// The bosses' money of rooms 3 and 4 (V343, docs/THIET-KE-BAN-CA.md §10.1) on real PostgreSQL through the runtime role: a room's
/// jackpot is seeded once, before its first desk; every bullet its room resolves feeds it, a batch of misses moving money for that
/// alone; a dragon ball pays once per number of a visit, and the dragon pops once a visit, what its jackpot holds; the frog moves a
/// stage once from the stage it was decided at — the roar paying through its fish — pops once and arms again. After every test the
/// ledger's own invariants hold.
/// </summary>
public sealed class BanCaBossStoreTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

    /// <summary>A bullet of 1 000: 10 into its room's jackpot.</summary>
    private const long Bullet = 1_000;

    // Kinds of the catalogue (FishKinds.cs): 3 pays 5, 8 pays 10.
    private const int Five = 3;
    private const int Ten = 8;

    /// <summary>A ball at the room's lowest level (2%) at a return of 96%: ×48.</summary>
    private const int Chance = 200;

    private const int Rtp = 9_600;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_room_jackpot_is_seeded_once_before_its_first_desk_and_a_normal_desk_seeds_none()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);

        await world.DeskAsync(Ct);
        Assert.Equal(0, await world.JackpotAsync(RoomKind.Dragon, Ct));

        await world.DeskAsync(RoomKind.Dragon, Ct);
        await world.DeskAsync(RoomKind.Dragon, Ct);
        Assert.Equal(BossJackpots.Seed, await world.JackpotAsync(RoomKind.Dragon, Ct));
        Assert.Equal(0, await world.JackpotAsync(RoomKind.Frog, Ct));
        Assert.Equal(BossJackpots.Seed, await world.Store.SeedJackpotAsync(BanCaVersions.ThiemThuGameId, RoomKind.Dragon, Ct));
        Assert.Equal(BossJackpots.Seed, (await world.Store.ReadJackpotsAsync(BanCaVersions.ThiemThuGameId, Ct))[RoomKind.Dragon]);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction WHERE idempotency_key LIKE 'banca:seed:%'"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.SeedJackpotAsync(BanCaVersions.ThiemThuGameId, RoomKind.Normal, Ct));

        // The seed the rules say is the seed the rows hold; so is the share.
        Assert.Equal($"3:{BossJackpots.Seed}:{BossJackpots.ContributionBasisPoints}|4:{BossJackpots.Seed}:{BossJackpots.ContributionBasisPoints}", await db.ScalarAsync<string>(
            "SELECT string_agg(room_kind || ':' || seed || ':' || contribute_bp, '|' ORDER BY room_kind) FROM game.banca_jackpot WHERE game_id = 400"));
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>
    /// The lobby icon's jackpot (owner 2026-11-08: the larger of the two, <c>/api100/gameapi/public/jackpot/all</c>): a pool not seeded
    /// yet shows its seed, a fed one what it holds, and the icon has none while the game is closed.
    /// </summary>
    [Fact]
    public async Task The_lobby_icon_shows_the_larger_jackpot_and_none_while_the_game_is_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var icon = new BanCaJackpotReader(db.App);

        Assert.Equal(BossJackpots.Seed, await icon.ReadIconPoolAsync(BanCaVersions.ThiemThuGameId, Ct));

        // Room 4's jackpot fed by a miss of 1 000; room 3's never seeded.
        var desk = await world.DeskAsync(RoomKind.Frog, Ct);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, Bullet)]), Ct);
        await world.WriteAsync(Batch(session, desk, 2, hits: [new(1, 11, Ten, 0)]), Ct);
        Assert.Equal(0, await world.JackpotAsync(RoomKind.Dragon, Ct));
        Assert.Equal(BossJackpots.Seed + 10, await world.JackpotAsync(RoomKind.Frog, Ct));
        Assert.Equal(BossJackpots.Seed + 10, await icon.ReadIconPoolAsync(BanCaVersions.ThiemThuGameId, Ct));

        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(BanCaVersions.ThiemThuGameId, open: false, "the tests", "closed", Ct));
        Assert.Null(await icon.ReadIconPoolAsync(BanCaVersions.ThiemThuGameId, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task Every_bullet_its_room_resolves_feeds_the_jackpot_and_a_batch_of_misses_moves_that_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(RoomKind.Dragon, Ct);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        var house = await world.HouseAsync(Ct);

        // Fired: nothing resolved, nothing into the jackpot.
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, Bullet), new(2, Bullet), new(3, Bullet)]), Ct);
        Assert.Equal(BossJackpots.Seed, await world.JackpotAsync(RoomKind.Dragon, Ct));

        // A miss and a catch feed it; a refund does not.
        var written = await world.WriteAsync(Batch(session, desk, 2, hits: [new(1, 11, Ten, 0), new(2, 12, Ten, 10)], refunds: [3]), Ct);
        Assert.Equal(20, written.Contribution);
        Assert.Equal((short)RoomKind.Dragon, written.Room);
        Assert.Equal(BossJackpots.Seed + 20, await world.JackpotAsync(RoomKind.Dragon, Ct));

        // Misses alone: the escrow does not move, the jackpot does — a transaction of its own.
        await world.WriteAsync(Batch(session, desk, 3, shots: [new(4, Bullet)]), Ct);
        var missed = await world.WriteAsync(Batch(session, desk, 4, hits: [new(4, 13, Ten, 0)]), Ct);
        Assert.Equal(0, missed.Net);
        Assert.Equal(10, missed.Contribution);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'banca:b:{session.SessionId}:4'"));

        // A bullet too small to give a coin: its misses move nothing at all.
        await world.WriteAsync(Batch(session, desk, 5, shots: [new(5, 50)]), Ct);
        var small = await world.WriteAsync(Batch(session, desk, 6, hits: [new(5, 14, Ten, 0)]), Ct);
        Assert.Equal(0, small.Contribution);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'banca:b:{session.SessionId}:6'"));

        Assert.Equal(BossJackpots.Seed + 30, await world.JackpotAsync(RoomKind.Dragon, Ct));
        Assert.Equal(Funds - 4_050 + 10_000 + 1_000, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(house + 4_050 - 10_000 - 1_000 - 30, await world.HouseAsync(Ct));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_dragon_ball_pays_once_per_number_and_the_dragon_pops_once_a_visit_what_its_jackpot_holds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(RoomKind.Dragon, Ct);
        var (_, hunter) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        var (_, rival) = await world.OpenAsync(Funds, desk.Id, 1, Ct);
        await world.WriteAsync(Batch(hunter, desk, 1, shots: [.. Enumerable.Range(1, 8).Select(id => new BanCaShot(id, Bullet))]), Ct);

        // Six balls, then the sixth again: that number is taken, the bullet only missed.
        var balls = await world.WriteAsync(Batch(hunter, desk, 2, hits: [.. Enumerable.Range(1, 6).Select(n => Ball(n, 900, n)), Ball(7, 900, 6)]), Ct);
        Assert.Equal([1, 2, 3, 4, 5, 6], balls.Awards.Select(award => award.Award.Ordinal));
        Assert.All(balls.Awards, award => Assert.Equal(Bullet * Rtp / Chance, award.Won));
        Assert.Equal([7L], balls.Missed);
        Assert.Equal(6L * 48_000, balls.Won);
        Assert.Equal("4:2", await world.BulletAsync(hunter.SessionId, 1));
        Assert.Equal("1:2", await world.BulletAsync(hunter.SessionId, 7));

        // The seventh: the jackpot as it holds before the batch — its seed and seven bullets' share — and the seed refills it.
        var held = await world.JackpotAsync(RoomKind.Dragon, Ct);
        Assert.Equal(BossJackpots.Seed + 70, held);
        var batch = Batch(hunter, desk, 3, hits: [DragonPop(8, 900)]);
        var popped = await world.WriteAsync(batch, Ct);
        var pop = Assert.Single(popped.Pops);
        Assert.Equal(new BanCaPopped(8, 900, (short)RoomKind.Dragon, BanCaPopCause.DragonBall, Bullet, held, BossJackpots.Seed), pop);
        Assert.Equal(held, popped.Won);
        Assert.Equal(BossJackpots.Seed + 10, await world.JackpotAsync(RoomKind.Dragon, Ct));
        Assert.Equal("5:3", await world.BulletAsync(hunter.SessionId, 8));
        Assert.Equal(Funds - 8_000 + (6 * 48_000) + held, await world.EscrowAsync(hunter.SessionId, Ct));

        // Sent again: read back whole, written once.
        var again = await world.WriteAsync(batch, Ct);
        Assert.Equal(popped.Pops, again.Pops);
        Assert.Equal(popped.Won, again.Won);
        Assert.Equal(popped.Contribution, again.Contribution);
        Assert.Equal(popped.Escrow, again.Escrow);

        // The rival's pop of the same visit: the dragon has popped; its bullet missed, and fed the jackpot.
        await world.WriteAsync(Batch(rival, desk, 1, shots: [new(1, Bullet)]), Ct);
        var late = await world.WriteAsync(Batch(rival, desk, 2, hits: [DragonPop(1, 900)]), Ct);
        Assert.Empty(late.Pops);
        Assert.Equal([1L], late.Missed);
        Assert.Equal(BossJackpots.Seed + 20, await world.JackpotAsync(RoomKind.Dragon, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_pop WHERE desk_id = {desk.Id}"));

        // The jackpot history: the room's pops of the levels named, the winner's name.
        var history = await world.Store.ReadPopPageAsync(BanCaVersions.ThiemThuGameId, (short)RoomKind.Dragon, [], 0, 5, Ct);
        Assert.Equal((1L, Bullet, held), (history.Total, history.Lines.Single().Bet, history.Lines.Single().Amount));
        Assert.Equal(0L, (await world.Store.ReadPopPageAsync(BanCaVersions.ThiemThuGameId, (short)RoomKind.Dragon, [2_000], 0, 5, Ct)).Total);
        Assert.Equal((1L, 0), ((await world.Store.ReadPopPageAsync(BanCaVersions.ThiemThuGameId, (short)RoomKind.Dragon, [Bullet], 5, 5, Ct)).Total, (await world.Store.ReadPopPageAsync(BanCaVersions.ThiemThuGameId, (short)RoomKind.Dragon, [Bullet], 5, 5, Ct)).Lines.Count));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task The_frog_moves_a_stage_once_from_the_stage_it_was_decided_at_pops_once_and_arms_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(RoomKind.Frog, Ct);
        var (_, tamer) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        var (_, rival) = await world.OpenAsync(Funds, desk.Id, 1, Ct);
        await world.WriteAsync(Batch(tamer, desk, 1, shots: [.. Enumerable.Range(1, 6).Select(id => new BanCaShot(id, Bullet))]), Ct);
        await world.WriteAsync(Batch(rival, desk, 1, shots: [new(1, Bullet), new(2, Bullet)]), Ct);

        // The roar: its fish (named for the frog's) pay at the bullet's bet; the award itself nothing.
        var roared = await world.WriteAsync(Batch(tamer, desk, 2, hits: [Stage(1, 1, FrogStage.Armored, [new Victim(101, Five, 5), new Victim(102, Ten, 10)])]), Ct);
        var roar = Assert.Single(roared.Awards);
        Assert.Equal(0, roar.Won);
        Assert.Equal([new BanCaAlong(FirstFrog, 101, Five, Bullet, 5, 5_000), new BanCaAlong(FirstFrog, 102, Ten, Bullet, 10, 10_000)], roared.Along);
        Assert.Equal(15_000, roared.Won);

        // The rival decided the roar at the same stage: the frog moved first, its bullet only missed — and its fish stay alive.
        var raced = await world.WriteAsync(Batch(rival, desk, 2, hits: [Stage(1, 1, FrogStage.Armored, [new Victim(103, Five, 5)])]), Ct);
        Assert.Empty(raced.Awards);
        Assert.Empty(raced.Along);
        Assert.Equal([1L], raced.Missed);

        // The right armor, the whole armor: ×140, ×220.
        Assert.Equal(140 * Bullet, (await world.WriteAsync(Batch(tamer, desk, 3, hits: [Stage(2, 2, FrogStage.LeftArmorGone)]), Ct)).Won);
        Assert.Equal(220 * Bullet, (await world.WriteAsync(Batch(tamer, desk, 4, hits: [Stage(3, 3, FrogStage.RightArmorGone)]), Ct)).Won);

        // The last stage's pop: the rival's. The tamer's, decided at the same stage, finds the frog popped.
        var held = await world.JackpotAsync(RoomKind.Frog, Ct);
        Assert.Equal(BossJackpots.Seed + 40, held);
        var popped = await world.WriteAsync(Batch(rival, desk, 3, hits: [FrogPop(2, BanCaPopCause.FrogStage, FrogStage.ArmorGone)]), Ct);
        Assert.Equal(held, Assert.Single(popped.Pops).Amount);
        Assert.Equal("4:true", await db.ScalarAsync<string>($"SELECT stage || ':' || (rearms_at > clock_timestamp()) FROM game.banca_frog WHERE desk_id = {desk.Id}"));
        var refused = await world.WriteAsync(Batch(tamer, desk, 5, hits: [FrogPop(4, BanCaPopCause.FrogStage, FrogStage.ArmorGone)]), Ct);
        Assert.Empty(refused.Pops);
        Assert.Equal([4L], refused.Missed);

        // A coin stands whatever the stage.
        var coin = await world.WriteAsync(Batch(tamer, desk, 6, hits: [new BanCaHit(5, FirstFrog, FishKinds.GoldenFrog, 0) { Award = new BanCaAward(BanCaAwardKind.Coin, 1, null, null, 4) }]), Ct);
        Assert.Equal(4 * Bullet, coin.Won);

        // Its armor back (30 s on): a critical shot at the first stage pops what the jackpot holds again.
        await using (var rearm = db.Admin.CreateCommand($"UPDATE game.banca_frog SET rearms_at = clock_timestamp() - interval '1 second' WHERE desk_id = {desk.Id}"))
        {
            await rearm.ExecuteNonQueryAsync(Ct);
        }

        var again = await world.JackpotAsync(RoomKind.Frog, Ct);
        Assert.Equal(BossJackpots.Seed + 30, again);
        var critical = await world.WriteAsync(Batch(tamer, desk, 7, hits: [FrogPop(6, BanCaPopCause.FrogCritical, FrogStage.Armored, SecondFrog)]), Ct);
        Assert.Equal(again, Assert.Single(critical.Pops).Amount);
        Assert.Equal(SecondFrog, critical.Pops[0].BossFishId);
        Assert.Equal("4:2", await db.ScalarAsync<string>($"SELECT stage || ':' || life FROM game.banca_frog WHERE desk_id = {desk.Id}"));
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_pop WHERE desk_id = {desk.Id}"));
        Assert.Equal(Funds - 6_000 + 15_000 + (140 * Bullet) + (220 * Bullet) + (4 * Bullet) + again, await world.EscrowAsync(tamer.SessionId, Ct));
        Assert.Equal(Funds - 2_000 + held, await world.EscrowAsync(rival.SessionId, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task The_rows_refuse_a_roar_fish_with_no_roar_and_an_award_off_its_rule()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(RoomKind.Frog, Ct);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, Bullet), new(2, Bullet), new(3, Bullet)]), Ct);
        await world.WriteAsync(Batch(session, desk, 2, hits: [Stage(1, 1, FrogStage.Armored, [new Victim(101, Five, 5)])]), Ct);
        await world.WriteAsync(Batch(session, desk, 3, hits: [new BanCaHit(2, FirstFrog, FishKinds.GoldenFrog, 0) { Award = new BanCaAward(BanCaAwardKind.Coin, 1, null, null, 3) }]), Ct);

        string[] broken =
        [
            // A roar's fish of a bullet whose award is a coin, not the roar.
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won, via) VALUES ({desk.Id}, 201, {session.SessionId}, 2, 3, {Five}, {Bullet}, 5, {5 * Bullet}, 3)",
            // A coin of ×6.
            $"INSERT INTO game.banca_award (session_id, bullet_id, desk_id, seq, boss_fish_id, kind, ordinal, bet, multiplier, won) VALUES ({session.SessionId}, 3, {desk.Id}, 4, 1, 2, 1, {Bullet}, 6, {6 * Bullet})",
            // A ball paying more than the return over its chance.
            $"INSERT INTO game.banca_award (session_id, bullet_id, desk_id, seq, boss_fish_id, kind, ordinal, bet, chance_bp, rtp_bp, won) VALUES ({session.SessionId}, 3, {desk.Id}, 4, 1, 1, 1, {Bullet}, {Chance}, {Rtp}, {(Bullet * Rtp / Chance) + 1})",
            // A pop of room 4 by the dragon.
            $"INSERT INTO game.banca_pop (game_id, room_kind, desk_id, session_id, bullet_id, bet, seq, boss_fish_id, cause, amount, reseed) VALUES ({BanCaVersions.ThiemThuGameId}, 4, {desk.Id}, {session.SessionId}, 3, {Bullet}, 4, 1, 1, 1, 1)",
        ];
        foreach (var sql in broken)
        {
            await Assert.ThrowsAsync<Npgsql.PostgresException>(async () => await world.ExecuteAsAppAsync(sql));
        }

        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_kill WHERE session_id = {session.SessionId} AND via = 3"));
    }

    [Fact]
    public async Task The_frog_pop_grants_one_gun_whose_free_bullets_pay_the_fish_times_the_guns_multiplier()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(RoomKind.Frog, Ct);
        var (_, tamer) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(tamer, desk, 1, shots: [new(1, Bullet), new(2, Bullet)]), Ct);

        // A critical shot pops the frog: the gun comes with it — 100 free bullets at the room's lowest bullet, 300 s.
        var popped = await world.WriteAsync(Batch(tamer, desk, 2, hits: [FrogPop(1, BanCaPopCause.FrogCritical, FrogStage.Armored)]), Ct);
        var gun = Assert.Single(popped.Pops).Cannon;
        Assert.NotNull(gun);
        Assert.Equal((FrogCannon.Bullets, Bullet, 0, true), (gun.Bullets, gun.Bet, gun.Fired, gun.Live));
        Assert.InRange((gun.ExpiresAt - DateTimeOffset.UtcNow).TotalSeconds, 290, 310);
        Assert.Equal(gun, popped.Cannon);

        // Three free bullets: charged nothing, nothing into the jackpot.
        var escrow = await world.EscrowAsync(tamer.SessionId, Ct);
        var jackpot = await world.JackpotAsync(RoomKind.Frog, Ct);
        var fired = await world.WriteAsync(Batch(tamer, desk, 3) with { CannonShots = [101, 102, 103] }, Ct);
        Assert.Equal([101L, 102L, 103L], fired.CannonFired);
        Assert.Equal(97, fired.Cannon!.Left);
        Assert.Equal(0, fired.Staked);
        Assert.Equal(escrow, await world.EscrowAsync(tamer.SessionId, Ct));

        // One catches a ×10 at ×8 — 1 000 × 10 × 8 — one misses, one still flies; a bought bullet's id is no free bullet.
        var batch = Batch(tamer, desk, 4, hits: [CannonHit(101, 11, 10, 8), CannonHit(102, 12, 0, 1)]) with { CannonShots = [2] };
        var hit = await world.WriteAsync(batch, Ct);
        var caught = Assert.Single(hit.Caught);
        Assert.Equal(new BanCaCatch(101, 11, Ten, Bullet, 10, 80_000) { Cannon = true, Boost = 8 }, caught);
        Assert.Equal([102L], hit.Missed);
        Assert.Equal([2L], hit.CannonRefused);
        Assert.Equal(escrow + 80_000, await world.EscrowAsync(tamer.SessionId, Ct));
        Assert.Equal(jackpot, await world.JackpotAsync(RoomKind.Frog, Ct));

        // Sent again: read back whole.
        var again = await world.WriteAsync(batch, Ct);
        Assert.Equal(hit.Caught, again.Caught);
        Assert.Equal(hit.Missed, again.Missed);
        Assert.Equal(hit.CannonRefused, again.CannonRefused);
        Assert.Equal(hit.Cannon, again.Cannon);
        Assert.Equal(hit.Won, again.Won);

        // A second pop while the gun is live grants none.
        await using (var rearm = db.Admin.CreateCommand($"UPDATE game.banca_frog SET rearms_at = clock_timestamp() - interval '1 second' WHERE desk_id = {desk.Id}"))
        {
            await rearm.ExecuteNonQueryAsync(Ct);
        }

        var second = await world.WriteAsync(Batch(tamer, desk, 5, hits: [FrogPop(2, BanCaPopCause.FrogCritical, FrogStage.Armored, SecondFrog)]), Ct);
        Assert.Null(Assert.Single(second.Pops).Cannon);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_cannon WHERE session_id = {tamer.SessionId}"));

        // The close drops the free bullet in flight and ends the gun.
        await world.Store.CloseAsync(tamer.SessionId, Ct);
        Assert.Equal("3", await db.ScalarAsync<string>($"SELECT outcome::text FROM game.banca_cannon_shot WHERE session_id = {tamer.SessionId} AND bullet_id = 103"));
        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT status FROM game.banca_cannon WHERE session_id = {tamer.SessionId}"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_gun_fires_no_more_than_its_bullets_nor_past_its_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(RoomKind.Frog, Ct);
        var (_, tamer) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(tamer, desk, 1, shots: [new(1, Bullet)]), Ct);
        await world.WriteAsync(Batch(tamer, desk, 2, hits: [FrogPop(1, BanCaPopCause.FrogCritical, FrogStage.Armored)]), Ct);

        // 101 in one batch: the gun fires 100 and ends.
        var all = await world.WriteAsync(Batch(tamer, desk, 3) with { CannonShots = [.. Enumerable.Range(1_001, 101).Select(id => (long)id)] }, Ct);
        Assert.Equal(FrogCannon.Bullets, all.CannonFired.Count);
        Assert.Equal([1_101L], all.CannonRefused);
        Assert.Equal((false, 0), (all.Cannon!.Live, all.Cannon.Left));

        // Another session's gun past its time: its bullets are refused, and the gun ended.
        var (_, late) = await world.OpenAsync(Funds, desk.Id, 1, Ct);
        await world.WriteAsync(Batch(late, desk, 1, shots: [new(1, Bullet)]), Ct);
        await using (var rearm = db.Admin.CreateCommand($"UPDATE game.banca_frog SET rearms_at = clock_timestamp() - interval '1 second' WHERE desk_id = {desk.Id}"))
        {
            await rearm.ExecuteNonQueryAsync(Ct);
        }

        // A pop decided on the frog that popped stands for nothing; on the one that came back, it pops.
        var stale = await world.WriteAsync(Batch(late, desk, 2, hits: [FrogPop(1, BanCaPopCause.FrogCritical, FrogStage.Armored)]), Ct);
        Assert.Empty(stale.Pops);
        await world.WriteAsync(Batch(late, desk, 3, shots: [new(2, Bullet)]), Ct);
        var granted = await world.WriteAsync(Batch(late, desk, 4, hits: [FrogPop(2, BanCaPopCause.FrogCritical, FrogStage.Armored, SecondFrog)]), Ct);
        Assert.NotNull(Assert.Single(granted.Pops).Cannon);
        await AsOwnerAsync(db, $"UPDATE game.banca_cannon SET expires_at = clock_timestamp() - interval '1 second', granted_at = clock_timestamp() - interval '301 seconds' WHERE session_id = {late.SessionId}");
        var refused = await world.WriteAsync(Batch(late, desk, 5) with { CannonShots = [2_001] }, Ct);
        Assert.Empty(refused.CannonFired);
        Assert.Equal([2_001L], refused.CannonRefused);
        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT status FROM game.banca_cannon WHERE session_id = {late.SessionId}"));

        // The rows refuse a fish of a free bullet at a multiplier the gun has not, and one with no free bullet.
        string[] broken =
        [
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, seq, fish_kind, bet, multiplier, won, via, cannon_bullet_id, boost) VALUES ({desk.Id}, 501, {tamer.SessionId}, 4, {Ten}, {Bullet}, 10, {30 * Bullet}, 4, 1001, 3)",
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, seq, fish_kind, bet, multiplier, won, via, cannon_bullet_id, boost) VALUES ({desk.Id}, 502, {tamer.SessionId}, 4, {Ten}, {Bullet}, 10, {20 * Bullet}, 4, 9999, 2)",
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won, boost) VALUES ({desk.Id}, 503, {tamer.SessionId}, 1, 4, {Ten}, {Bullet}, 10, {20 * Bullet}, 2)",
        ];
        foreach (var sql in broken)
        {
            await Assert.ThrowsAsync<Npgsql.PostgresException>(async () => await world.ExecuteAsAppAsync(sql));
        }

        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>A write no role of the game may make, as the owner with the triggers off.</summary>
    private static async Task AsOwnerAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new Npgsql.NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new Npgsql.NpgsqlCommand(sql, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    private static BanCaHit CannonHit(long bulletId, long fishId, int multiplier, int boost) =>
        new(bulletId, fishId, Ten, multiplier) { Cannon = true, Boost = boost };

    private static BanCaHit Ball(long bulletId, long dragonId, int ordinal) =>
        new(bulletId, dragonId, FishKinds.Dragon, 0) { Award = new BanCaAward(BanCaAwardKind.Ball, ordinal, Chance, Rtp, null) };

    private static BanCaHit DragonPop(long bulletId, long dragonId) =>
        new(bulletId, dragonId, FishKinds.Dragon, 0) { Pop = new BanCaPopAsk((short)RoomKind.Dragon, BanCaPopCause.DragonBall, null) };

    /// <summary>The desk's first frog (its fish id), then the one after its first pop.</summary>
    private static readonly long FirstFrog = BanCaGame.FrogFishId(1);

    private static readonly long SecondFrog = BanCaGame.FrogFishId(2);

    /// <summary>A hit that takes the first frog from <paramref name="from"/> to stage <paramref name="reached"/>: the roar takes <paramref name="roar"/>.</summary>
    private static BanCaHit Stage(long bulletId, int reached, FrogStage from, Victim[]? roar = null) =>
        new(bulletId, FirstFrog, FishKinds.GoldenFrog, 0)
        {
            Award = new BanCaAward(BanCaAwardKind.FrogStage, reached, null, null, GoldenFrog.WorthOf((FrogStage)reached)) { FromStage = (int)from },
            Along = roar ?? [],
        };

    private static BanCaHit FrogPop(long bulletId, BanCaPopCause cause, FrogStage from, long? frog = null) =>
        new(bulletId, frog ?? FirstFrog, FishKinds.GoldenFrog, 0) { Pop = new BanCaPopAsk((short)RoomKind.Frog, cause, (int)from) };

    private static async Task AssertLedgerHoldsAsync(TestDatabase db)
    {
        var report = await LedgerInvariants.CheckAsync(db, Ct);
        Assert.True(report.Accounts > 0);
        Assert.Empty(report.Violations);
    }
}
