using System.Globalization;
using Games.BanCa;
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
using static Platform.Ledger.Tests.BanCa.BanCaWorld;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// The money of Hải Thần's room 4, "Đón Lộc Thần Tiền" (step P4b, V605; docs/THIET-KE-BAN-CA.md §2.9), on real PostgreSQL through the
/// runtime role: a desk of the room seeds the gods' two jackpots, each under its own owner and key; every bullet the room resolves owes each
/// its share, which it takes as far as it has room below where it is full, the house keeping the rest (the portal lead's Q5, D1, D2); an
/// item of the golden god is the house's to pay; a god's pop pays what its own jackpot holds and its seed refills it, once a visit at a
/// desk; a batch must say the room its desk is in; the admin's orders are of a jackpot; and the reconciliation reads each jackpot by its
/// pot, clean as played and naming the right one when broken — before and after a compaction.
/// </summary>
public sealed class BanCaGodsTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

    /// <summary>A bullet of 1 000, room 4's lowest: 10 owed to each god's jackpot.</summary>
    private const long Bullet = 1_000;

    private const long Share = 10;

    // The gods' fish ids in these desks' worlds (FishSchedule gives each visit the last id of its phase): the store takes the host's word.
    private const long Golden = 120;
    private const long Silver = 240;

    // A plain fish of the catalogue (FishKinds.cs: 8 pays 10), only ever missed here.
    private const int Ten = 8;

    private const long GoldenSeed = 10_000_000;
    private const long SilverSeed = 2_000_000;

    private static readonly long GoldenOwner = BanCaGame.JackpotOwnerOf(BanCaVersions.HaiThanGameId, RoomKind.Frog, BanCaPot.Golden);
    private static readonly long SilverOwner = BanCaGame.JackpotOwnerOf(BanCaVersions.HaiThanGameId, RoomKind.Frog, BanCaPot.Silver);

    private static readonly ReconciliationCheck[] Family =
        [.. ReconciliationSets.Of(ReconciliationCatalog.CheckSets(), ReconciliationCatalog.NoticeSets()).Checks
            .Where(check => check.Name.StartsWith("BanCa", StringComparison.Ordinal))];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_desk_of_the_gods_room_seeds_each_gods_jackpot_once_under_its_own_owner_and_key()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await GodsWorldAsync(db);

        Assert.Equal((2_400_000_079_004L, 2_400_000_039_004L), (GoldenOwner, SilverOwner));
        Assert.True(await world.Store.IsGodsRoomAsync(BanCaVersions.HaiThanGameId, RoomKind.Frog, Ct));
        Assert.False(await world.Store.IsGodsRoomAsync(BanCaVersions.HaiThanGameId, RoomKind.Dragon, Ct));
        Assert.False(await world.Store.IsGodsRoomAsync(BanCaVersions.ThiemThuGameId, RoomKind.Frog, Ct));
        Assert.Equal(
            [new BanCaPotRow(BanCaPot.Silver, SilverSeed, 10_000_000), new BanCaPotRow(BanCaPot.Golden, GoldenSeed, 80_000_000)],
            await world.Store.ReadPotsAsync(BanCaVersions.HaiThanGameId, RoomKind.Frog, Ct));

        await DeskAsync(world);
        await DeskAsync(world);
        Assert.Equal(
            $"{SilverOwner}:{SilverSeed}:banca:seed:2400:4:39|{GoldenOwner}:{GoldenSeed}:banca:seed:2400:4:79",
            await db.ScalarAsync<string>(
                $"""
                SELECT string_agg(format('%s:%s:%s', a.owner_id, a.balance, x.idempotency_key), '|' ORDER BY a.owner_id)
                  FROM ledger.account AS a
                  JOIN ledger.entry AS e ON e.account_id = a.id
                  JOIN ledger.transaction AS x ON x.id = e.transaction_id
                 WHERE a.kind = {(short)AccountKind.JackpotReal}
                """));
        Assert.Equal(
            new Dictionary<BanCaPot, long> { [BanCaPot.Silver] = SilverSeed, [BanCaPot.Golden] = GoldenSeed },
            await world.Store.SeedRoomJackpotsAsync(BanCaVersions.HaiThanGameId, RoomKind.Frog, Ct));

        // The room's one jackpot, read as before V605, is refused in a room of the gods: two rows would give the first one's silently.
        await Assert.ThrowsAsync<InvalidOperationException>(() => world.Store.SeedJackpotAsync(BanCaVersions.HaiThanGameId, RoomKind.Frog, Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => world.Store.ReadVirtualRoomAsync(BanCaVersions.HaiThanGameId, RoomKind.Frog, Ct));
        Assert.Equal(
            (false, GoldenSeed, 7),
            await world.Store.ReadVirtualRoomAsync(BanCaVersions.HaiThanGameId, RoomKind.Frog, BanCaPot.Golden, Ct) is { } board ? (board.On, board.Seed, board.Bets.Count) : default);
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.account WHERE owner_id = {BanCaGame.JackpotOwnerOf(BanCaVersions.HaiThanGameId, RoomKind.Frog)}"));
        await AssertCleanAsync(db);
    }

    /// <summary>
    /// D1: a batch of the room is written with the escrow, the house and both jackpots: each bullet it resolves owes each jackpot its share,
    /// an item of the golden god is paid by the house at its multiplier, a hit on a god that wins nothing is a miss; a refund owes nothing.
    /// </summary>
    [Fact]
    public async Task Every_bullet_the_room_resolves_feeds_both_gods_jackpots_and_the_house_pays_the_golden_gods_item()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await GodsWorldAsync(db);
        var desk = await DeskAsync(world);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        var house = await world.HouseAsync(Ct);

        await world.WriteAsync(Gods(session, desk, 1, shots: [new(1, Bullet), new(2, Bullet), new(3, Bullet), new(4, Bullet)]), Ct);
        var written = await world.WriteAsync(Gods(session, desk, 2, hits: [Miss(1), Item(2, 3), Nothing(3, Silver, FishKinds.SilverGod)], refunds: [4]), Ct);

        Assert.Equal(3 * Share, written.Contribution);
        Assert.Equal((short)RoomKind.Frog, written.Room);
        var item = Assert.Single(written.Awards);
        Assert.Equal((BanCaAwardKind.GodItem, 3, 10, 10_000L), (item.Award.Kind, item.Award.Ordinal, item.Award.Multiplier, item.Won));
        Assert.Equal([1L, 3L], written.Missed.Order());
        Assert.Empty(written.Pops);
        Assert.Equal((GoldenSeed + 3 * Share, SilverSeed + 3 * Share), await PotsAsync(world));
        Assert.Equal(Funds - 4 * Bullet + 10_000 + Bullet, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(house + 4 * Bullet - 10_000 - Bullet - 2 * 3 * Share, await world.HouseAsync(Ct));
        Assert.Equal(4L, await EntriesAsync(db, session, 2));

        // The award's row: kind 5, its ItemID, its multiplier; nothing popped, the god's jackpot untouched but for its share.
        Assert.Equal("5:3:10:10000", await db.ScalarAsync<string>(
            $"SELECT format('%s:%s:%s:%s', kind, ordinal, multiplier, won) FROM game.banca_award WHERE session_id = {session.SessionId}"));
        await AssertCleanAsync(db);
    }

    /// <summary>
    /// The batch says the room its desk is in (the seat's WorldPlan.Boss): one that does not is refused under the session's lock, before a
    /// row or a coin — both ways.
    /// </summary>
    [Fact]
    public async Task A_batch_that_says_otherwise_than_its_desks_room_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await GodsWorldAsync(db);
        var desk = await DeskAsync(world);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Gods(session, desk, 1, shots: [new(1, Bullet)]), Ct);
        var lair = await world.Store.OpenDeskAsync(BanCaVersions.HaiThanGameId, RoomKind.Dragon, seed: 7, preRoll: TimeSpan.Zero, Ct);
        var (_, hunter) = await world.OpenAsync(Funds, lair.Id, 0, Ct);
        await world.WriteAsync(Batch(hunter, lair, 1, shots: [new(1, Bullet)]), Ct);
        var before = await StateAsync(db);

        await Assert.ThrowsAsync<InvalidOperationException>(() => world.Store.WriteAsync(Batch(session, desk, 2, hits: [Miss(1)]), Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => world.Store.WriteAsync(Batch(session, desk, 2, shots: [new(2, Bullet)]), Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => world.Store.WriteAsync(Gods(hunter, lair, 2, hits: [Miss(1)]), Ct));
        Assert.Equal(before, await StateAsync(db));

        Assert.Equal(Share, (await world.WriteAsync(Gods(session, desk, 2, hits: [Miss(1)]), Ct)).Contribution);
        Assert.Equal(Share, (await world.WriteAsync(Batch(hunter, lair, 2, hits: [Miss(1)]), Ct)).Contribution);
        await AssertCleanAsync(db);
    }

    /// <summary>
    /// A god's pop pays what its own jackpot holds under its lock, its seed refills it, and the other jackpot only takes its share; a visit
    /// pops once at a desk (uq_banca_pop_god): a second bullet's pop of it is a miss.
    /// </summary>
    [Fact]
    public async Task A_gods_pop_pays_what_its_own_jackpot_holds_and_its_seed_refills_it_once_a_visit()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await GodsWorldAsync(db);
        var desk = await DeskAsync(world);
        var (player, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Gods(session, desk, 1, shots: [new(1, Bullet), new(2, Bullet), new(3, Bullet), new(4, Bullet)]), Ct);

        var golden = Assert.Single((await world.WriteAsync(Gods(session, desk, 2, hits: [GoldenPop(1)]), Ct)).Pops);
        Assert.Equal((BanCaPot.Golden, BanCaPopCause.GoldenGod, GoldenSeed, GoldenSeed), (golden.Pot, golden.Cause, golden.Amount, golden.Reseed));
        Assert.Equal((GoldenSeed + Share, SilverSeed + Share), await PotsAsync(world));

        var silver = Assert.Single((await world.WriteAsync(Gods(session, desk, 3, hits: [SilverPop(2)]), Ct)).Pops);
        Assert.Equal((BanCaPot.Silver, BanCaPopCause.SilverGod, SilverSeed + Share, SilverSeed), (silver.Pot, silver.Cause, silver.Amount, silver.Reseed));
        Assert.Equal((GoldenSeed + 2 * Share, SilverSeed + Share), await PotsAsync(world));

        // The golden god's visit popped already: another bullet's pop of it is a miss, its share owed as any.
        var again = await world.WriteAsync(Gods(session, desk, 4, hits: [GoldenPop(3)]), Ct);
        Assert.Empty(again.Pops);
        Assert.Equal([3L], again.Missed);
        Assert.Equal((GoldenSeed + 3 * Share, SilverSeed + 2 * Share), await PotsAsync(world));

        Assert.Equal(
            $"4:79:{GoldenSeed}:{GoldenSeed}|5:39:{SilverSeed + Share}:{SilverSeed}",
            await db.ScalarAsync<string>("SELECT string_agg(format('%s:%s:%s:%s', cause, pot_kind, amount, reseed), '|' ORDER BY id) FROM game.banca_pop"));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction WHERE idempotency_key LIKE 'banca:seed:2400:4:%'"));
        Assert.Equal(Funds - 4 * Bullet + GoldenSeed + SilverSeed + Share, await world.EscrowAsync(session.SessionId, Ct));

        var closed = await world.Store.CloseAsync(session.SessionId, Ct);
        Assert.Equal(closed.CashedOut, await world.MainAsync(player, Ct));
        await AssertCleanAsync(db);
    }

    /// <summary>Two seats hit one god at once, each through its own host: one pops it, the other's bullet is a miss — the jackpot pays once.</summary>
    [Fact]
    public async Task Two_seats_popping_one_god_at_once_pop_it_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await GodsWorldAsync(db);
        var desk = await DeskAsync(world);
        var (_, first) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        var (_, second) = await world.OpenAsync(Funds, desk.Id, 1, Ct);
        await world.WriteAsync(Gods(first, desk, 1, shots: [new(1, Bullet)]), Ct);
        await world.WriteAsync(Gods(second, desk, 1, shots: [new(1, Bullet)]), Ct);

        var writes = await Task.WhenAll(
            world.Store.WriteAsync(Gods(first, desk, 2, hits: [GoldenPop(1)]), Ct),
            world.AnotherStore().WriteAsync(Gods(second, desk, 2, hits: [GoldenPop(1)]), Ct));

        Assert.All(writes, write => Assert.NotNull(write.Written));
        Assert.Equal(1, writes.Sum(write => write.Written!.Pops.Count));
        Assert.Equal(1, writes.Sum(write => write.Written!.Missed.Count));
        Assert.Equal((GoldenSeed + 2 * Share, SilverSeed + 2 * Share), await PotsAsync(world));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_pop"));
        Assert.Equal(2 * (Funds - Bullet) + GoldenSeed, await world.EscrowAsync(first.SessionId, Ct) + await world.EscrowAsync(second.SessionId, Ct));
        await AssertCleanAsync(db);
    }

    /// <summary>
    /// Q5 and D2: a jackpot takes of its share as much as it has room for below where it is full (its row's full_at, lowered here so a
    /// few bullets reach it), the house keeps the rest; a full one takes nothing and has no entry; with both full and nothing else moving,
    /// the batch moves no money at all; a full jackpot's pop pays what it holds, and from its seed it takes its share again. R1–R4 hold.
    /// </summary>
    [Fact]
    public async Task A_jackpot_takes_its_share_only_as_far_as_it_is_full_and_the_house_keeps_the_rest()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await GodsWorldAsync(db);
        var desk = await DeskAsync(world);
        await FullAtAsync(db, BanCaPot.Silver, SilverSeed + 15);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Gods(session, desk, 1, shots: [.. Enumerable.Range(1, 6).Select(id => new BanCaShot(id, Bullet))]), Ct);
        var house = await world.HouseAsync(Ct);

        // 20 owed to each: the silver god's takes the 15 it has room for, the golden god's all 20, the house keeps 5. After each write the
        // reconciliation first (R1–R4 — what a mutation of the ceiling must meet), then the balances.
        Assert.Equal(2 * Share, (await world.WriteAsync(Gods(session, desk, 2, hits: [Miss(1), Miss(2)]), Ct)).Contribution);
        await AssertCleanAsync(db);
        Assert.Equal((GoldenSeed + 20, SilverSeed + 15), await PotsAsync(world));
        Assert.Equal(house - 35, await world.HouseAsync(Ct));

        // The silver god's full: no entry of it; the golden god's takes its share.
        await world.WriteAsync(Gods(session, desk, 3, hits: [Miss(3)]), Ct);
        await AssertCleanAsync(db);
        Assert.Equal((GoldenSeed + 30, SilverSeed + 15), await PotsAsync(world));
        Assert.Equal(2L, await EntriesAsync(db, session, 3));

        // Both full: a miss moves no money — no transaction at all; an item moves the escrow and the house alone.
        await FullAtAsync(db, BanCaPot.Golden, GoldenSeed + 30);
        Assert.Equal(Share, (await world.WriteAsync(Gods(session, desk, 4, hits: [Miss(4)]), Ct)).Contribution);
        await AssertCleanAsync(db);
        Assert.Equal(0L, await EntriesAsync(db, session, 4));
        Assert.Equal(4, await world.SessionAsync<int>(session.SessionId, "batch_seq"));
        await world.WriteAsync(Gods(session, desk, 5, hits: [Item(5, 1)]), Ct);
        await AssertCleanAsync(db);
        Assert.Equal(2L, await EntriesAsync(db, session, 5));
        Assert.Equal((GoldenSeed + 30, SilverSeed + 15), await PotsAsync(world));
        Assert.Equal(house - 45 - 2 * Bullet, await world.HouseAsync(Ct));

        // The silver god's full jackpot pops: it pays the 2 000 015 it holds, its seed refills it, and it takes its share again.
        var pop = Assert.Single((await world.WriteAsync(Gods(session, desk, 6, hits: [SilverPop(6)]), Ct)).Pops);
        await AssertCleanAsync(db);
        Assert.Equal(SilverSeed + 15, pop.Amount);
        Assert.Equal((GoldenSeed + 30, SilverSeed + Share), await PotsAsync(world));
    }

    /// <summary>
    /// What the database holds the gods' rows to, whoever writes them (V605): an item to its ItemID's multiplier, a god's pop to its own
    /// pot, a visit at a desk to one pop, an order to a jackpot its room has.
    /// </summary>
    [Fact]
    public async Task The_database_holds_an_item_to_its_multiplier_a_gods_pop_to_its_pot_and_a_visit_to_one_pop()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await GodsWorldAsync(db);
        var desk = await DeskAsync(world);
        var (player, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Gods(session, desk, 1, shots: [new(1, Bullet), new(2, Bullet), new(3, Bullet), new(4, Bullet)]), Ct);

        string Award(long bullet, int itemId, int multiplier) =>
            $"INSERT INTO game.banca_award (session_id, bullet_id, desk_id, seq, boss_fish_id, kind, ordinal, bet, multiplier, won) VALUES ({session.SessionId}, {bullet}, {desk.Id}, 2, {Golden}, 5, {itemId}, {Bullet}, {multiplier}, {Bullet * multiplier})";
        string Pop(long bullet, int cause, int pot, long fish) =>
            $"INSERT INTO game.banca_pop (game_id, room_kind, desk_id, session_id, bullet_id, bet, seq, boss_fish_id, cause, amount, reseed, pot_kind) VALUES (2400, 4, {desk.Id}, {session.SessionId}, {bullet}, {Bullet}, 2, {fish}, {cause}, 5, 5, {pot})";

        await AssertRefusedAsync(world.ExecuteAsAppAsync(Award(1, 3, 100)), "23514", "ck_banca_award_kind");
        await AssertRefusedAsync(world.ExecuteAsAppAsync(Award(1, 8, 100)), "23514", "ck_banca_award_kind");
        await world.ExecuteAsAppAsync(Award(1, 3, 10));
        await AssertRefusedAsync(world.ExecuteAsAppAsync(Pop(2, 4, 39, Golden)), "23514", "ck_banca_pop_cause");
        await AssertRefusedAsync(world.ExecuteAsAppAsync(Pop(2, 5, 79, Silver)), "23514", "ck_banca_pop_cause");
        await AssertRefusedAsync(world.ExecuteAsAppAsync(Pop(2, 3, 0, 1)), "23503", "fk_banca_pop_jackpot");
        await world.ExecuteAsAppAsync(Pop(2, 4, 79, Golden));
        await AssertRefusedAsync(world.ExecuteAsAppAsync(Pop(3, 4, 79, Golden)), "23505", "uq_banca_pop_god");
        await world.ExecuteAsAppAsync(Pop(3, 5, 39, Silver));
        await AssertRefusedAsync(
            db.ScalarAsync<object>($"INSERT INTO game.banca_pop_order (game_id, room_kind, pot_kind, player_id, created_by) VALUES (2400, 4, 0, {player.Id}, 'tests') RETURNING id"),
            "23503", "fk_banca_pop_order_jackpot");
        Assert.Equal("5:3:10|4:79|5:39", await db.ScalarAsync<string>(
            "SELECT (SELECT string_agg(concat_ws(':', kind, ordinal, multiplier), ',') FROM game.banca_award) || '|' || (SELECT string_agg(cause || ':' || pot_kind, '|' ORDER BY id) FROM game.banca_pop)"));
    }

    /// <summary>What no hit on a god may be, and a god's anything outside the room of the gods: refused before a row or a coin.</summary>
    [Fact]
    public async Task What_the_gods_do_not_allow_is_refused_before_anything_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await GodsWorldAsync(db);
        var desk = await DeskAsync(world);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Gods(session, desk, 1, shots: [new(1, Bullet)]), Ct);
        var lair = await world.Store.OpenDeskAsync(BanCaVersions.HaiThanGameId, RoomKind.Dragon, seed: 7, preRoll: TimeSpan.Zero, Ct);
        var (_, hunter) = await world.OpenAsync(Funds, lair.Id, 0, Ct);
        await world.WriteAsync(Batch(hunter, lair, 1, shots: [new(1, Bullet)]), Ct);
        var before = await StateAsync(db);

        BanCaHit[] godsRefuse =
        [
            new(1, Silver, FishKinds.SilverGod, 0) { Award = GodItem(1) },
            new(1, Golden, FishKinds.GoldenGod, 50),
            new(1, Golden, FishKinds.GoldenGod, 0) { Award = new BanCaAward(BanCaAwardKind.GodItem, 3, null, null, 20) },
            new(1, Golden, FishKinds.GoldenGod, 0) { Award = new BanCaAward(BanCaAwardKind.GodItem, 8, null, null, 100) },
            new(1, Golden, FishKinds.GoldenGod, 0) { Award = new BanCaAward(BanCaAwardKind.GodItem, 1, 100, null, 2) },
            new(1, Golden, FishKinds.GoldenGod, 0) { Award = GodItem(1) with { FromStage = 0 } },
            new(1, Golden, FishKinds.GoldenGod, 0) { Award = GodItem(1), Lucky = 2 },
            new(1, Golden, FishKinds.GoldenGod, 0) { Award = GodItem(1), Along = [new Victim(11, Ten, 10)] },
            new(1, Silver, FishKinds.SilverGod, 0) { Pop = new BanCaPopAsk((short)RoomKind.Frog, BanCaPopCause.GoldenGod, null) },
            new(1, Golden, FishKinds.GoldenGod, 0) { Pop = new BanCaPopAsk((short)RoomKind.Frog, BanCaPopCause.GoldenGod, 1) },
            new(1, Golden, FishKinds.GoldenGod, 0) { Pop = new BanCaPopAsk((short)RoomKind.Frog, BanCaPopCause.FrogCritical, null) },
            new(1, 11, Ten, 0) { Award = GodItem(1) },
            new(1, 11, Ten, 0) { Pop = new BanCaPopAsk((short)RoomKind.Frog, BanCaPopCause.SilverGod, null) },
            new(1, 11, Ten, 10) { Along = [new Victim(Silver, FishKinds.SilverGod, 0)] },
            new(1, 900, FishKinds.Dragon, 0) { Award = new BanCaAward(BanCaAwardKind.Ball, 1, 200, 9_600, null) },
        ];
        foreach (var hit in godsRefuse)
        {
            await Assert.ThrowsAsync<ArgumentException>(() => world.Store.WriteAsync(Gods(session, desk, 2, hits: [hit]), Ct));
        }

        var laser = Gods(session, desk, 2) with { Lasers = [new BanCaLaserShot(1, [new Victim(11, Ten, 10), new Victim(Golden, FishKinds.GoldenGod, 0)])] };
        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.WriteAsync(laser, Ct));

        // Outside the room of the gods: neither an item nor a god's pop.
        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.WriteAsync(Batch(hunter, lair, 2, hits: [Item(1, 1)]), Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.WriteAsync(Batch(hunter, lair, 2, hits: [GoldenPop(1)]), Ct));
        Assert.Equal(before, await StateAsync(db));
    }

    /// <summary>
    /// The admin's orders are of a jackpot (V605): one pending a pot, read by the seats by pot (BanCaLevers.GodOrders), the room's one
    /// jackpot's lever refused by name in a room that has none; an ordered pop carries out its own pot's order only.
    /// </summary>
    [Fact]
    public async Task An_order_is_of_one_gods_jackpot_and_an_ordered_pop_carries_out_its_own_pots_only()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await GodsWorldAsync(db);
        var desk = await DeskAsync(world);
        var (player, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);

        var none = await world.Store.ReadLeversAsync(BanCaVersions.HaiThanGameId, RoomKind.Frog, Ct);
        Assert.Null(none.PopOrder);
        Assert.Empty(none.GodOrders);

        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var refused = await Assert.ThrowsAsync<PostgresException>(() => OrderAsync(backoffice, $"{player.Id}"));
        Assert.Equal((PostgresErrorCodes.NoDataFound, "banca_room_of_game"), (refused.SqlState, refused.ConstraintName));
        var goldenOrder = (long)await OrderAsync(backoffice, $"79::smallint, {player.Id}");
        var silverOrder = (long)await OrderAsync(backoffice, $"39::smallint, {player.Id}");
        Assert.Equal(DBNull.Value, await OrderAsync(backoffice, $"79::smallint, {player.Id}"));

        var levers = await world.Store.ReadLeversAsync(BanCaVersions.HaiThanGameId, RoomKind.Frog, Ct);
        Assert.Null(levers.PopOrder);
        Assert.Equal(
            new Dictionary<BanCaPot, (long, long)> { [BanCaPot.Golden] = (goldenOrder, player.Id), [BanCaPot.Silver] = (silverOrder, player.Id) },
            levers.GodOrders);

        // The silver god's order on the golden god's pop: no pop, the order still pending. Then each its own.
        await world.WriteAsync(Gods(session, desk, 1, shots: [new(1, Bullet), new(2, Bullet), new(3, Bullet)]), Ct);
        Assert.Empty((await world.WriteAsync(Gods(session, desk, 2, hits: [GoldenPop(1) with { Pop = GoldenPop(1).Pop! with { OrderId = silverOrder } }]), Ct)).Pops);
        Assert.Single((await world.WriteAsync(Gods(session, desk, 3, hits: [GoldenPop(2) with { Pop = GoldenPop(2).Pop! with { OrderId = goldenOrder } }]), Ct)).Pops);
        Assert.Single((await world.WriteAsync(Gods(session, desk, 4, hits: [SilverPop(3) with { Pop = SilverPop(3).Pop! with { OrderId = silverOrder } }]), Ct)).Pops);

        Assert.Equal(
            $"{goldenOrder}:79:2:{session.SessionId}|{silverOrder}:39:2:{session.SessionId}",
            await db.ScalarAsync<string>("SELECT string_agg(format('%s:%s:%s:%s', id, pot_kind, status, session_id), '|' ORDER BY id) FROM game.banca_pop_order"));
        Assert.Equal(
            $"4:{goldenOrder}|5:{silverOrder}",
            await db.ScalarAsync<string>("SELECT string_agg(format('%s:%s', cause, pop_order), '|' ORDER BY id) FROM game.banca_pop"));
        Assert.Empty((await world.Store.ReadLeversAsync(BanCaVersions.HaiThanGameId, RoomKind.Frog, Ct)).GodOrders);
        await AssertCleanAsync(db);
    }

    /// <summary>
    /// The portal lead's condition: with two jackpots in one room, each query of the reconciliation reads each by its pot. Played — each
    /// popping batch moving both — every check is silent; broken on one god's jackpot, each check names that one, never the other.
    /// </summary>
    [Fact]
    public async Task With_two_jackpots_in_a_room_each_check_names_the_right_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await GodsWorldAsync(db);
        var desk = await DeskAsync(world);
        var (_, goldenPlayer) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        var (_, silverPlayer) = await world.OpenAsync(Funds, desk.Id, 1, Ct);
        await world.WriteAsync(Gods(goldenPlayer, desk, 1, shots: [new(1, Bullet), new(2, Bullet)]), Ct);
        await world.WriteAsync(Gods(silverPlayer, desk, 1, shots: [new(1, Bullet)]), Ct);
        await world.WriteAsync(Gods(goldenPlayer, desk, 2, hits: [Item(1, 2)]), Ct);
        Assert.Single((await world.WriteAsync(Gods(goldenPlayer, desk, 3, hits: [GoldenPop(2)]), Ct)).Pops);
        Assert.Single((await world.WriteAsync(Gods(silverPlayer, desk, 2, hits: [SilverPop(1)]), Ct)).Pops);
        await AssertCleanAsync(db);

        // A coin into the golden god's jackpot from outside its seed and its room's batches: named by its owner and its pot.
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var goldenAccount = await db.Ledger.EnsureAccountAsync(AccountKind.JackpotReal, GoldenOwner, Ct);
        Assert.Equal(PostingStatus.Applied, (await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:banca-gods:stray"), TransactionKind.Transfer, [new Posting(house, -1), new Posting(goldenAccount, 1)]), Ct)).Status);
        var stray = await Reconciler(db).RunAsync(Ct);
        Assert.Equal([GoldenOwner], Subjects(stray, ReconciliationCheck.BanCaJackpotMovesOnlyWithItsRoom));
        Assert.Contains("room 4 pot 79", Assert.Single(stray.Violations, v => v.Check == ReconciliationCheck.BanCaJackpotMovesOnlyWithItsRoom).Detail, StringComparison.Ordinal);

        // The silver god's pop said to have paid other than its jackpot held: named by its session, the golden god's pop not.
        await db.ScalarAsync<object>($"UPDATE game.banca_pop SET amount = amount + 1 WHERE cause = {(short)BanCaPopCause.SilverGod} RETURNING id");
        Assert.Equal([silverPlayer.SessionId], Subjects(await Reconciler(db).RunAsync(Ct), ReconciliationCheck.BanCaPopPaidWhatItsJackpotHeld));

        // The silver god's seed raised over what it holds: its owner. The golden god's ceiling lowered under what it held (R1): its owner too.
        await db.ScalarAsync<object>("UPDATE game.banca_jackpot SET seed = 3000000 WHERE pot_kind = 39 RETURNING seed");
        Assert.Equal([SilverOwner], Subjects(await Reconciler(db).RunAsync(Ct), ReconciliationCheck.BanCaJackpotHoldsItsSeed));
        await FullAtAsync(db, BanCaPot.Golden, GoldenSeed + 1);
        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Equal([SilverOwner, GoldenOwner], Subjects(broken, ReconciliationCheck.BanCaJackpotHoldsItsSeed));
        Assert.Contains(broken.Violations, v => v.Check == ReconciliationCheck.BanCaJackpotHoldsItsSeed && v.Subject == GoldenOwner && v.Detail.Contains("pot 79", StringComparison.Ordinal));
    }

    /// <summary>An item of the golden god at a desk of no room of the gods is named by its session (the store never writes one; a row can).</summary>
    [Fact]
    public async Task An_item_of_the_golden_god_outside_the_room_of_the_gods_is_named()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await GodsWorldAsync(db);
        var lair = await world.Store.OpenDeskAsync(BanCaVersions.HaiThanGameId, RoomKind.Dragon, seed: 7, preRoll: TimeSpan.Zero, Ct);
        var (_, hunter) = await world.OpenAsync(Funds, lair.Id, 0, Ct);
        await world.WriteAsync(Batch(hunter, lair, 1, shots: [new(1, Bullet)]), Ct);
        await world.WriteAsync(Batch(hunter, lair, 2, hits: [new(1, 900, FishKinds.Dragon, 0) { Award = new BanCaAward(BanCaAwardKind.Ball, 1, 200, 9_600, null) }]), Ct);
        Assert.Empty(Subjects(await Reconciler(db).RunAsync(Ct), ReconciliationCheck.BanCaGodItemOfItsRoom));

        await db.ScalarAsync<object>("UPDATE game.banca_award SET kind = 5, ordinal = 1, chance_bp = NULL, rtp_bp = NULL, multiplier = 2, won = bet * 2 RETURNING kind");
        Assert.Equal([hunter.SessionId], Subjects(await Reconciler(db).RunAsync(Ct), ReconciliationCheck.BanCaGodItemOfItsRoom));
    }

    /// <summary>
    /// The portal lead's condition: a compaction (ledger.compact_rounds) of a session with an item of the golden god and both gods' pops
    /// keeps each pop with its cause — 4 and 5, whose pots they name — and the books stay clean.
    /// </summary>
    [Fact]
    public async Task A_compaction_keeps_the_gods_pops_with_their_causes_and_the_books_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var compaction = await CompactionWorld.PlayAsync(db);
        var world = await GodsWorldAsync(db);
        var desk = await DeskAsync(world);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Gods(session, desk, 1, shots: [new(1, Bullet), new(2, Bullet), new(3, Bullet)]), Ct);
        await world.WriteAsync(Gods(session, desk, 2, hits: [Item(1, 7)]), Ct);
        Assert.Single((await world.WriteAsync(Gods(session, desk, 3, hits: [GoldenPop(2)]), Ct)).Pops);
        Assert.Single((await world.WriteAsync(Gods(session, desk, 4, hits: [SilverPop(3)]), Ct)).Pops);
        await world.Store.CloseAsync(session.SessionId, Ct);
        await AssertCleanAsync(db);

        // The newest session of each version, which P7b keeps (V357: the newest per game id).
        foreach (var gameId in BanCaVersions.All)
        {
            var normal = await world.Store.OpenDeskAsync(gameId, RoomKind.Normal, seed: 7, preRoll: TimeSpan.Zero, Ct);
            var (_, newest) = await world.OpenAsync(Funds, normal.Id, 0, Ct);
            await world.Store.CloseAsync(newest.SessionId, Ct);
        }

        await compaction.AgeAsync(TimeSpan.FromDays(40));
        var summary = await compaction.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal("0:0", await db.ScalarAsync<string>(
            $"SELECT (SELECT count(*) FROM game.banca_pop) || ':' || (SELECT count(*) FROM game.banca_award WHERE session_id = {session.SessionId})"));
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"{session.SessionId}:2400:4:4:{GoldenSeed + Share},{session.SessionId}:2400:4:5:{SilverSeed + 2 * Share}"),
            await db.ScalarAsync<string>("SELECT string_agg(format('%s:%s:%s:%s:%s', session_id, game_id, room_kind, cause, amount), ',' ORDER BY pop_id) FROM game.banca_pop_kept"));
        var report = await compaction.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        Assert.DoesNotContain(report.Violations, v => Family.Contains(v.Check));
    }

    // -----------------------------------------------------------------------------------------------------------------------------

    private static async Task AssertRefusedAsync(Task write, string state, string constraint)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() => write);
        Assert.Equal((state, constraint), (refused.SqlState, refused.ConstraintName));
    }

    /// <summary>A world whose version 2400 is open, as an operator opens it.</summary>
    private static async Task<BanCaWorld> GodsWorldAsync(TestDatabase db)
    {
        var world = await CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(BanCaVersions.HaiThanGameId, open: true, "the tests", "open for the tests", Ct));
        return world;
    }

    private static Task<BanCaDeskRow> DeskAsync(BanCaWorld world) =>
        world.Store.OpenDeskAsync(BanCaVersions.HaiThanGameId, RoomKind.Frog, seed: 1_993, preRoll: TimeSpan.FromSeconds(30), Ct);

    /// <summary>A batch of a desk of the room of the gods, as its seat says it (WorldPlan.Boss).</summary>
    private static BanCaBatch Gods(BanCaOpened session, BanCaDeskRow desk, int seq, BanCaShot[]? shots = null, BanCaHit[]? hits = null, long[]? refunds = null) =>
        Batch(session, desk, seq, shots, hits, refunds) with { Gods = true };

    private static BanCaHit Miss(long bulletId) => new(bulletId, 10 + bulletId, Ten, 0);

    private static BanCaHit Nothing(long bulletId, long fishId, int kind) => new(bulletId, fishId, kind, 0);

    private static BanCaAward GodItem(int itemId) => new(BanCaAwardKind.GodItem, itemId, null, null, GoldenGod.MultiplierOf(itemId));

    private static BanCaHit Item(long bulletId, int itemId) => new(bulletId, Golden, FishKinds.GoldenGod, 0) { Award = GodItem(itemId) };

    private static BanCaHit GoldenPop(long bulletId) =>
        new(bulletId, Golden, FishKinds.GoldenGod, 0) { Pop = new BanCaPopAsk((short)RoomKind.Frog, BanCaPopCause.GoldenGod, null) };

    private static BanCaHit SilverPop(long bulletId) =>
        new(bulletId, Silver, FishKinds.SilverGod, 0) { Pop = new BanCaPopAsk((short)RoomKind.Frog, BanCaPopCause.SilverGod, null) };

    /// <summary>What the two gods' jackpots hold: (golden, silver).</summary>
    private static async Task<(long Golden, long Silver)> PotsAsync(BanCaWorld world) => (
        await world.Db.Ledger.FindBalanceAsync(AccountKind.JackpotReal, GoldenOwner, Ct) ?? 0,
        await world.Db.Ledger.FindBalanceAsync(AccountKind.JackpotReal, SilverOwner, Ct) ?? 0);

    /// <summary>The entries of a batch's ledger transaction (0: it moved no money).</summary>
    private static Task<long> EntriesAsync(TestDatabase db, BanCaOpened session, int seq) => db.ScalarAsync<long>(
        $"SELECT count(*) FROM ledger.entry AS e JOIN ledger.transaction AS x ON x.id = e.transaction_id WHERE x.idempotency_key = 'banca:b:{session.SessionId}:{seq}'");

    /// <summary>A god's jackpot's ceiling, as a migration would set it: the test's lever to reach it in a few bullets.</summary>
    private static async Task FullAtAsync(TestDatabase db, BanCaPot pot, long fullAt) => Assert.Equal(fullAt, await db.ScalarAsync<long>(
        $"UPDATE game.banca_jackpot SET full_at = {fullAt} WHERE game_id = 2400 AND room_kind = 4 AND pot_kind = {(short)pot} RETURNING full_at"));

    /// <summary>The admin's order of Hải Thần's room 4 as the back office asks it — a pot and a player, or a player alone (pot 0): its id or NULL.</summary>
    private static async Task<object> OrderAsync(NpgsqlDataSource backoffice, string arguments)
    {
        await using var command = backoffice.CreateCommand($"SELECT game.admin_order_banca_pop(2400::smallint, 4::smallint, {arguments}, 'tests', NULL)");
        return (await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>What a refused batch must leave as it was: every session's batch and sums, every jackpot, the rows the bosses write.</summary>
    private static Task<string> StateAsync(TestDatabase db) => db.ScalarAsync<string>(
        $"""
        SELECT (SELECT string_agg(id || ':' || batch_seq || ':' || staked || ':' || won, ',' ORDER BY id) FROM game.banca_session)
               || '|' || (SELECT coalesce(string_agg(owner_id || ':' || balance, ',' ORDER BY owner_id), '') FROM ledger.account WHERE kind = {(short)AccountKind.JackpotReal})
               || '|' || (SELECT count(*) FROM game.banca_pop) || ':' || (SELECT count(*) FROM game.banca_award) || ':' || (SELECT count(*) FROM game.banca_kill)
               || '|' || (SELECT count(*) FROM ledger.transaction)
        """);

    /// <summary>The ledger sums to nothing, its own invariants hold, and no check of the family speaks.</summary>
    private static async Task AssertCleanAsync(TestDatabase db)
    {
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account"));
        var report = await Reconciler(db).RunAsync(Ct);
        Assert.Empty(report.Violations.Where(v => Family.Contains(v.Check)).Select(v => $"{v.Check}: {v.Detail}"));
        Assert.Empty(CompactionWorld.BooksViolations(report));
        var invariants = await LedgerInvariants.CheckAsync(db, Ct);
        Assert.True(invariants.Accounts > 0);
        Assert.Empty(invariants.Violations);
    }

    private static LedgerReconciler Reconciler(TestDatabase db) =>
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance);

    private static long[] Subjects(ReconciliationReport report, ReconciliationCheck check) =>
        [.. report.Violations.Where(v => v.Check == check && v.Subject is not null).Select(v => v.Subject!.Value).Distinct().Order()];
}
