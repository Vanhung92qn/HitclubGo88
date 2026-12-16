using System.Text.Json.Nodes;
using Games.BanCa;
using Games.BanCa.HaiThan;
using Games.BanCa.ThiemThu;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BanCa;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.BanCa.BanCaWorld;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// Bắn Cá's levers and admin page (V346, docs/THIET-KE-BAN-CA.md §11) on real PostgreSQL: the board through backoffice_app; a room's
/// return set and read back by the hosts' lever read; a pop order — one pending a room — read by the hosts, taken by the ordered
/// player's pop in its batch (not by another's, not once cancelled); every lever refused while public sign-up is open, but for the
/// cancel, a brake; every write audited. Every read and lever of one version (V591): Hải Thần's (2400) and Thiềm Thừ's (400) never
/// touch each other's rows.
/// </summary>
public sealed class BanCaAdminTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

    private const short ThiemThu = BanCaThiemThuRules.GameId;

    private const short HaiThan = BanCaHaiThanRules.GameId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_board_shows_rooms_desks_and_the_day_and_the_levers_set_the_return_and_order_a_pop()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(RoomKind.Dragon, Ct);
        var (player, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 1_000), new(2, 1_000)]), Ct);
        var actor = await ActorAsync(db);
        var admin = Admin(db);

        var board = JsonNode.Parse(await admin.BoardAsync(ThiemThu, Ct))!;
        Assert.True(board["leversOn"]!.GetValue<bool>());
        Assert.Equal([1L, 3L, 4L], board["rooms"]!.AsArray().Select(room => room!["room"]!.GetValue<long>()));
        Assert.Equal(BossJackpots.Seed, board["rooms"]![1]!["jackpot"]!.GetValue<long>());
        var seat = board["desks"]!.AsArray().Single()!["seats"]!.AsArray().Single()!;
        Assert.Equal((session.SessionId, player.Id, Funds - 2_000, 2L), (seat["sessionId"]!.GetValue<long>(), seat["playerId"]!.GetValue<long>(), seat["holds"]!.GetValue<long>(), seat["flying"]!.GetValue<long>()));
        Assert.Equal((3L, 1L, 2_000L), (board["today"]![0]!["room"]!.GetValue<long>(), board["today"]![0]!["sessions"]!.GetValue<long>(), board["today"]![0]!["staked"]!.GetValue<long>()));

        // The return: set, and read back by the hosts.
        Assert.Equal(BanCaAdminResult.Ok, await admin.SetRtpAsync(ThiemThu, (short)RoomKind.Dragon, 9_500, actor, null, Ct));
        Assert.Equal(BanCaAdminResult.NoRoom, await admin.SetRtpAsync(ThiemThu, 2, 9_500, actor, null, Ct));
        var levers = await world.Store.ReadLeversAsync(BanCaThiemThuRules.GameId, RoomKind.Dragon, Ct);
        Assert.Equal((9_500, 0, (long?)null), (levers.Rules.RtpBasisPoints, levers.AutoLosePercent, levers.PopOrder?.OrderId));

        // A pop order: one pending a room; read by the hosts; cancelled once.
        Assert.Equal(BanCaAdminResult.Ok, await admin.OrderPopAsync(ThiemThu, (short)RoomKind.Dragon, player.Id, "thử", actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.Nothing, await admin.OrderPopAsync(ThiemThu, (short)RoomKind.Dragon, player.Id, null, actor, "smokeadmin", null, Ct));
        Assert.Equal(player.Id, (await world.Store.ReadLeversAsync(BanCaThiemThuRules.GameId, RoomKind.Dragon, Ct)).PopOrder?.PlayerId);
        Assert.Equal(BanCaAdminResult.Ok, await admin.CancelPopAsync(ThiemThu, (short)RoomKind.Dragon, actor, null, Ct));
        Assert.Equal(BanCaAdminResult.Nothing, await admin.CancelPopAsync(ThiemThu, (short)RoomKind.Dragon, actor, null, Ct));
        Assert.Null((await world.Store.ReadLeversAsync(BanCaThiemThuRules.GameId, RoomKind.Dragon, Ct)).PopOrder);

        // Sign-up open: the levers are refused, the brake is not.
        var open = Admin(db, open: "true");
        Assert.Equal(BanCaAdminResult.Disabled, await open.SetRtpAsync(ThiemThu, (short)RoomKind.Dragon, 9_000, actor, null, Ct));
        Assert.Equal(BanCaAdminResult.Disabled, await open.OrderPopAsync(ThiemThu, (short)RoomKind.Frog, player.Id, null, actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.Nothing, await open.CancelPopAsync(ThiemThu, (short)RoomKind.Frog, actor, null, Ct));
        Assert.Equal(9_500, await db.ScalarAsync<int>("SELECT rtp_bp FROM game.banca_room WHERE game_id = 400 AND room_kind = 3"));
        // A lever of Thiềm Thừ's is Thiềm Thừ's alone: Hải Thần's room 3 keeps what V590 copied.
        Assert.Equal(9_600, await db.ScalarAsync<int>("SELECT rtp_bp FROM game.banca_room WHERE game_id = 2400 AND room_kind = 3"));
        Assert.Equal(
            "banca.pop.cancel|banca.pop.order|banca.pop.order.refused|banca.rtp.set|banca.rtp.set.refused",
            await db.ScalarAsync<string>("SELECT string_agg(DISTINCT action, '|' ORDER BY action) FROM audit.event WHERE action LIKE 'banca.%'"));
    }

    [Fact]
    public async Task An_ordered_pop_takes_its_order_and_anothers_order_or_a_cancelled_one_pops_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(RoomKind.Frog, Ct);
        var (tamer, mine) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        var (rival, theirs) = await world.OpenAsync(Funds, desk.Id, 1, Ct);
        await world.WriteAsync(Batch(mine, desk, 1, shots: [new(1, 1_000), new(2, 1_000), new(3, 1_000)]), Ct);
        var actor = await ActorAsync(db);
        var admin = Admin(db);

        // The rival's order: the tamer's pop carrying it pops nothing, and leaves it pending.
        Assert.Equal(BanCaAdminResult.Ok, await admin.OrderPopAsync(ThiemThu, (short)RoomKind.Frog, rival.Id, null, actor, "smokeadmin", null, Ct));
        var rivalOrder = (await world.Store.ReadLeversAsync(BanCaThiemThuRules.GameId, RoomKind.Frog, Ct)).PopOrder!.Value.OrderId;
        var refused = await world.WriteAsync(Batch(mine, desk, 2, hits: [OrderedPop(1, rivalOrder)]), Ct);
        Assert.Empty(refused.Pops);
        Assert.Equal("1", await db.ScalarAsync<string>($"SELECT status::text FROM game.banca_pop_order WHERE id = {rivalOrder}"));

        // Cancelled, then ordered for the tamer: the tamer's pop takes it, in its batch, at the jackpot as it held.
        Assert.Equal(BanCaAdminResult.Ok, await admin.CancelPopAsync(ThiemThu, (short)RoomKind.Frog, actor, null, Ct));
        var cancelled = await world.WriteAsync(Batch(mine, desk, 3, hits: [OrderedPop(2, rivalOrder)]), Ct);
        Assert.Empty(cancelled.Pops);
        Assert.Equal(BanCaAdminResult.Ok, await admin.OrderPopAsync(ThiemThu, (short)RoomKind.Frog, tamer.Id, null, actor, "smokeadmin", null, Ct));
        var order = (await world.Store.ReadLeversAsync(BanCaThiemThuRules.GameId, RoomKind.Frog, Ct)).PopOrder!.Value.OrderId;
        var held = await world.JackpotAsync(RoomKind.Frog, Ct);
        var popped = await world.WriteAsync(Batch(mine, desk, 4, hits: [OrderedPop(3, order)]), Ct);
        Assert.Equal(held, Assert.Single(popped.Pops).Amount);
        Assert.Equal($"2|{mine.SessionId}", await db.ScalarAsync<string>($"SELECT status || '|' || session_id FROM game.banca_pop_order WHERE id = {order}"));
        Assert.Equal(order, await db.ScalarAsync<long>($"SELECT pop_order FROM game.banca_pop WHERE session_id = {mine.SessionId}"));
        Assert.Null((await world.Store.ReadLeversAsync(BanCaThiemThuRules.GameId, RoomKind.Frog, Ct)).PopOrder);
        _ = theirs;
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>
    /// The virtual pops' switches (V347, docs/THIET-KE-BAN-CA.md §12.3): on for both jackpot rooms, read by the hosts with the room's seed
    /// and levels; turned off — a brake, whatever the sign-up — and on again only while sign-up is closed; every write audited.
    /// </summary>
    [Fact]
    public async Task The_virtual_pops_start_on_in_both_jackpot_rooms_and_the_admin_turns_them_off_and_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var actor = await ActorAsync(db);
        var admin = Admin(db);

        var dragon = (await world.Store.ReadVirtualRoomAsync(BanCaThiemThuRules.GameId, RoomKind.Dragon, Ct))!;
        Assert.Equal((true, BossJackpots.Seed, 1_000L, 10), (dragon.On, dragon.Seed, dragon.Bets[0], dragon.Bets.Count));
        Assert.True((await world.Store.ReadVirtualRoomAsync(BanCaThiemThuRules.GameId, RoomKind.Frog, Ct))!.On);
        Assert.Null(await world.Store.ReadVirtualRoomAsync(BanCaThiemThuRules.GameId, RoomKind.Normal, Ct));
        var board = JsonNode.Parse(await admin.BoardAsync(ThiemThu, Ct))!;
        Assert.Equal(
            [(3L, true, "V347"), (4L, true, "V347")],
            board["virtual"]!.AsArray().Select(room => (room!["room"]!.GetValue<long>(), room["enabled"]!.GetValue<bool>(), room["changedBy"]!.GetValue<string>())));
        Assert.Equal(3, board["rooms"]!.AsArray().Count);

        // Off is a brake: allowed while sign-up is open; on again is a lever: refused then, allowed once it is closed.
        var open = Admin(db, open: "true");
        Assert.Equal(BanCaAdminResult.Ok, await open.SetVirtualAsync(ThiemThu, (short)RoomKind.Dragon, false, actor, "smokeadmin", null, Ct));
        Assert.False((await world.Store.ReadVirtualRoomAsync(BanCaThiemThuRules.GameId, RoomKind.Dragon, Ct))!.On);
        Assert.Equal(BanCaAdminResult.Disabled, await open.SetVirtualAsync(ThiemThu, (short)RoomKind.Dragon, true, actor, "smokeadmin", null, Ct));
        Assert.False((await world.Store.ReadVirtualRoomAsync(BanCaThiemThuRules.GameId, RoomKind.Dragon, Ct))!.On);
        Assert.Equal(BanCaAdminResult.Ok, await admin.SetVirtualAsync(ThiemThu, (short)RoomKind.Dragon, true, actor, "smokeadmin", null, Ct));
        Assert.True((await world.Store.ReadVirtualRoomAsync(BanCaThiemThuRules.GameId, RoomKind.Dragon, Ct))!.On);
        Assert.Equal(BanCaAdminResult.NoRoom, await admin.SetVirtualAsync(ThiemThu, (short)RoomKind.Normal, true, actor, "smokeadmin", null, Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_virtual_board WHERE game_id = 400"));
        // Thiềm Thừ's switches only: Hải Thần's room 3 keeps what V590 wrote.
        Assert.Equal("true|migration V590", await db.ScalarAsync<string>("SELECT enabled || '|' || changed_by FROM game.banca_virtual_board WHERE game_id = 2400 AND room_kind = 3"));

        board = JsonNode.Parse(await admin.BoardAsync(ThiemThu, Ct))!;
        Assert.Equal("admin:smokeadmin", board["virtual"]![0]!["changedBy"]!.GetValue<string>());
        Assert.Equal(
            "banca.virtual.set|banca.virtual.set.refused",
            await db.ScalarAsync<string>("SELECT string_agg(DISTINCT action, '|' ORDER BY action) FROM audit.event WHERE action LIKE 'banca.virtual%'"));
    }

    /// <summary>
    /// The section's reads (V348, V349, docs/THIET-KE-BAN-CA.md §11.2) as the admin page runs them, through backoffice_app, over a
    /// session that shot twice and caught a fish: the day by room, minute and fish; the session in the list (found by name, not by
    /// another room) and in full; the days' statistics; the players. And the guests' switch: on, three a desk; off is a brake, on a lever.
    /// </summary>
    [Fact]
    public async Task The_section_reads_a_played_session_and_the_guests_switch_follows_the_lab_gate()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(RoomKind.Normal, Ct);
        var (player, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 1_000), new(2, 1_000)]), Ct);
        await world.WriteAsync(Batch(session, desk, 2, hits: [new BanCaHit(1, 77, 3, 5)]), Ct);
        var actor = await ActorAsync(db);
        var admin = Admin(db);
        var today = admin.Today;

        var day = JsonNode.Parse(await admin.DayAsync(ThiemThu, Ct))!;
        var normal = day["rooms"]!.AsArray().Single(room => room!["room"]!.GetValue<long>() == 1)!;
        Assert.Equal(
            (1L, 1L, 2L, 2_000L, 5_000L),
            (normal["sessions"]!.GetValue<long>(), normal["players"]!.GetValue<long>(), normal["shots"]!.GetValue<long>(), normal["staked"]!.GetValue<long>(), normal["won"]!.GetValue<long>()));
        var fish = day["fish"]!.AsArray().Single()!;
        Assert.Equal((3L, 1L, 5_000L, 5L), (fish["kind"]!.GetValue<long>(), fish["caught"]!.GetValue<long>(), fish["won"]!.GetValue<long>(), fish["best"]!.GetValue<long>()));
        Assert.Equal(2_000L, day["series"]!.AsArray().Sum(at => at!["staked"]!.GetValue<long>()));
        Assert.Equal(player.Id, day["top"]![0]!["id"]!.GetValue<long>());
        Assert.Equal(1L, day["live"]!.AsArray().Single()!["seated"]!.GetValue<long>());
        Assert.Equal(2, day["jackpots"]!.AsArray().Count);

        var list = JsonNode.Parse(await admin.SessionsAsync(ThiemThu, today, today, null, null, 0, 25, Ct))!;
        Assert.Equal(1L, list["total"]!.GetValue<long>());
        var line = list["items"]![0]!;
        Assert.Equal((session.SessionId, 2_000L, 5_000L, Funds - 2_000 + 5_000), (line["id"]!.GetValue<long>(), line["staked"]!.GetValue<long>(), line["won"]!.GetValue<long>(), line["holds"]!.GetValue<long>()));
        var username = line["username"]!.GetValue<string>();
        Assert.Equal(1L, JsonNode.Parse(await admin.SessionsAsync(ThiemThu, today, today, 1, username, 0, 25, Ct))!["total"]!.GetValue<long>());
        Assert.Equal(0L, JsonNode.Parse(await admin.SessionsAsync(ThiemThu, today, today, 3, null, 0, 25, Ct))!["total"]!.GetValue<long>());
        Assert.Equal(0L, JsonNode.Parse(await admin.SessionsAsync(ThiemThu, today, today, null, "nobody-such", 0, 25, Ct))!["total"]!.GetValue<long>());

        var one = JsonNode.Parse((await admin.SessionAsync(ThiemThu, session.SessionId, Ct))!)!;
        Assert.Equal(player.Id, one["player"]!["id"]!.GetValue<long>());
        Assert.Equal((1_000L, 2L), (one["levels"]![0]!["bet"]!.GetValue<long>(), one["levels"]![0]!["bullets"]!.GetValue<long>()));
        Assert.Equal((3L, 5_000L), (one["catches"]![0]!["kind"]!.GetValue<long>(), one["catches"]![0]!["won"]!.GetValue<long>()));
        Assert.Equal(1L, one["flying"]!.GetValue<long>());
        Assert.Null(await admin.SessionAsync(ThiemThu, -1, Ct));

        var stats = JsonNode.Parse(await admin.StatsAsync(ThiemThu, today, today, Ct))!;
        var row = stats["days"]!.AsArray().Single()!;
        Assert.Equal((1L, 1L, 2L, 2_000L, 5_000L), (row["room"]!.GetValue<long>(), row["sessions"]!.GetValue<long>(), row["shots"]!.GetValue<long>(), row["staked"]!.GetValue<long>(), row["won"]!.GetValue<long>()));
        Assert.Equal((1_000L, 1L), (stats["levels"]![0]!["bet"]!.GetValue<long>(), stats["levels"]![0]!["caught"]!.GetValue<long>()));

        var players = JsonNode.Parse(await admin.PlayersAsync(ThiemThu, today, today, null, 0, 25, Ct))!;
        Assert.Equal(1L, players["total"]!.GetValue<long>());
        var who = players["items"]![0]!;
        Assert.Equal((player.Id, 1L, 2_000L, 5_000L, true), (who["id"]!.GetValue<long>(), who["sessions"]!.GetValue<long>(), who["staked"]!.GetValue<long>(), who["won"]!.GetValue<long>(), who["playing"]!.GetValue<bool>()));

        // The guests' switch: on, three a desk, as deployed; off is a brake, on a lever; a count out of 0..3 writes nothing.
        var bots = JsonNode.Parse(await admin.BoardAsync(ThiemThu, Ct))!["bots"]!;
        Assert.Equal((true, 3L), (bots["enabled"]!.GetValue<bool>(), bots["mostPerDesk"]!.GetValue<long>()));
        var open = Admin(db, open: "true");
        Assert.Equal(BanCaAdminResult.Ok, await open.SetBotsAsync(ThiemThu, false, 3, actor, "smokeadmin", null, Ct));
        Assert.Equal(new BanCaBotSettings(false, 3), await world.Store.ReadBotSettingsAsync(BanCaThiemThuRules.GameId, Ct));
        Assert.Equal(BanCaAdminResult.Disabled, await open.SetBotsAsync(ThiemThu, true, 2, actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.Ok, await admin.SetBotsAsync(ThiemThu, true, 2, actor, "smokeadmin", null, Ct));
        Assert.Equal(new BanCaBotSettings(true, 2), await world.Store.ReadBotSettingsAsync(BanCaThiemThuRules.GameId, Ct));
        Assert.Equal(BanCaAdminResult.Nothing, await admin.SetBotsAsync(ThiemThu, true, 4, actor, "smokeadmin", null, Ct));
        Assert.Equal(new BanCaBotSettings(true, 2), await world.Store.ReadBotSettingsAsync(BanCaThiemThuRules.GameId, Ct));
        Assert.Equal(
            "banca.bots.set|banca.bots.set.refused",
            await db.ScalarAsync<string>("SELECT string_agg(DISTINCT action, '|' ORDER BY action) FROM audit.event WHERE action LIKE 'banca.bots%'"));
    }

    /// <summary>
    /// Each version's page is its own (V591): on one database where a session of each version shot, the board, the levers and the
    /// section's reads of Hải Thần (2400) and of Thiềm Thừ (400) never touch the other's rows — a return, an order (one pending a
    /// version's room), its cancel, the virtual pops, the guests, the jackpot read from the version's own account — and each write is
    /// audited under its version (game:{id}:room:{room}). A lever on a room the version does not have (Hải Thần's room 4; a room without
    /// a jackpot) is refused by name and writes nothing, its audit neither.
    /// </summary>
    [Fact]
    public async Task Each_version_has_its_own_board_levers_and_reads_and_a_room_it_lacks_is_refused_by_name()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(HaiThan, open: true, "the tests", "open for the tests", Ct));
        var thiemThuDesk = await world.Store.OpenDeskAsync(ThiemThu, RoomKind.Dragon, seed: 7, preRoll: TimeSpan.Zero, Ct);
        var haiThanDesk = await world.Store.OpenDeskAsync(HaiThan, RoomKind.Dragon, seed: 7, preRoll: TimeSpan.Zero, Ct);
        var (thiemThuPlayer, thiemThuSession) = await world.OpenAsync(Funds, thiemThuDesk.Id, 0, Ct);
        var (haiThanPlayer, haiThanSession) = await world.OpenAsync(Funds, haiThanDesk.Id, 0, Ct);
        await world.WriteAsync(Batch(thiemThuSession, thiemThuDesk, 1, shots: [new(1, 1_000)]), Ct);
        await world.WriteAsync(Batch(haiThanSession, haiThanDesk, 1, shots: [new(1, 1_000), new(2, 1_000)]), Ct);
        // Each bullet missed: a resolved bullet's share goes to its own version's jackpot, two shares to one — the jackpots differ.
        await world.WriteAsync(Batch(thiemThuSession, thiemThuDesk, 2, hits: [new BanCaHit(1, 11, 8, 0)]), Ct);
        await world.WriteAsync(Batch(haiThanSession, haiThanDesk, 2, hits: [new BanCaHit(1, 11, 8, 0), new BanCaHit(2, 12, 8, 0)]), Ct);
        var actor = await ActorAsync(db);
        var admin = Admin(db);

        // The return: each version's own room.
        Assert.Equal(BanCaAdminResult.Ok, await admin.SetRtpAsync(HaiThan, (short)RoomKind.Dragon, 9_100, actor, null, Ct));
        Assert.Equal(BanCaAdminResult.Ok, await admin.SetRtpAsync(ThiemThu, (short)RoomKind.Dragon, 9_300, actor, null, Ct));
        Assert.Equal(9_100, (await world.Store.ReadLeversAsync(HaiThan, RoomKind.Dragon, Ct)).Rules.RtpBasisPoints);
        Assert.Equal(9_300, (await world.Store.ReadLeversAsync(ThiemThu, RoomKind.Dragon, Ct)).Rules.RtpBasisPoints);

        // An order: one pending a version's room — Hải Thần's beside Thiềm Thừ's, each cancelled alone.
        Assert.Equal(BanCaAdminResult.Ok, await admin.OrderPopAsync(HaiThan, (short)RoomKind.Dragon, haiThanPlayer.Id, null, actor, "smokeadmin", null, Ct));
        Assert.Null((await world.Store.ReadLeversAsync(ThiemThu, RoomKind.Dragon, Ct)).PopOrder);
        Assert.Equal(BanCaAdminResult.Ok, await admin.OrderPopAsync(ThiemThu, (short)RoomKind.Dragon, thiemThuPlayer.Id, null, actor, "smokeadmin", null, Ct));
        Assert.Equal(haiThanPlayer.Id, (await world.Store.ReadLeversAsync(HaiThan, RoomKind.Dragon, Ct)).PopOrder?.PlayerId);
        Assert.Equal(BanCaAdminResult.Ok, await admin.CancelPopAsync(HaiThan, (short)RoomKind.Dragon, actor, null, Ct));
        Assert.Null((await world.Store.ReadLeversAsync(HaiThan, RoomKind.Dragon, Ct)).PopOrder);
        Assert.Equal(thiemThuPlayer.Id, (await world.Store.ReadLeversAsync(ThiemThu, RoomKind.Dragon, Ct)).PopOrder?.PlayerId);

        // The virtual pops and the guests: Hải Thần's switched, Thiềm Thừ's as deployed.
        Assert.Equal(BanCaAdminResult.Ok, await admin.SetVirtualAsync(HaiThan, (short)RoomKind.Dragon, false, actor, "smokeadmin", null, Ct));
        Assert.False((await world.Store.ReadVirtualRoomAsync(HaiThan, RoomKind.Dragon, Ct))!.On);
        Assert.True((await world.Store.ReadVirtualRoomAsync(ThiemThu, RoomKind.Dragon, Ct))!.On);
        Assert.Equal(BanCaAdminResult.Ok, await admin.SetBotsAsync(HaiThan, false, 1, actor, "smokeadmin", null, Ct));
        Assert.Equal(new BanCaBotSettings(false, 1), await world.Store.ReadBotSettingsAsync(HaiThan, Ct));
        Assert.Equal(new BanCaBotSettings(true, 3), await world.Store.ReadBotSettingsAsync(ThiemThu, Ct));

        // A room Hải Thần does not have, and a room without a jackpot of its own — the normal room, and Hải Thần's room 4 whose two jackpots
        // are the gods' (V605: pots 79 and 39, no pot 0, the one the page's levers name): refused by name; nothing written, nothing audited.
        var audited = await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'banca.%'");
        Assert.Equal(BanCaAdminResult.NoRoom, await admin.SetRtpAsync(HaiThan, 2, 9_000, actor, null, Ct));
        Assert.Equal(BanCaAdminResult.NoRoom, await admin.OrderPopAsync(HaiThan, (short)RoomKind.Frog, haiThanPlayer.Id, null, actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.NoRoom, await admin.CancelPopAsync(HaiThan, (short)RoomKind.Frog, actor, null, Ct));
        Assert.Equal(BanCaAdminResult.NoRoom, await admin.SetVirtualAsync(HaiThan, (short)RoomKind.Frog, true, actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.NoRoom, await admin.OrderPopAsync(HaiThan, (short)RoomKind.Normal, haiThanPlayer.Id, null, actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.NoRoom, await admin.OrderPopAsync(ThiemThu, (short)RoomKind.Normal, thiemThuPlayer.Id, null, actor, "smokeadmin", null, Ct));
        Assert.Equal(audited, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'banca.%'"));
        Assert.Equal("0|0|0", await db.ScalarAsync<string>(
            """
            SELECT (SELECT count(*) FROM game.banca_room WHERE room_kind = 2)
                   || '|' || (SELECT count(*) FROM game.banca_pop_order WHERE room_kind IN (1, 4))
                   || '|' || (SELECT count(*) FROM game.banca_virtual_board WHERE game_id = 2400 AND room_kind = 4 AND pot_kind = 0)
            """));
        Assert.Equal(
            "banca.bots.set:game:2400|banca.pop.cancel:game:2400:room:3|banca.pop.order:game:2400:room:3|banca.pop.order:game:400:room:3|banca.rtp.set:game:2400:room:3|banca.rtp.set:game:400:room:3|banca.virtual.set:game:2400:room:3",
            await db.ScalarAsync<string>("SELECT string_agg(action || ':' || target, '|' ORDER BY action || ':' || target COLLATE \"C\") FROM audit.event WHERE action LIKE 'banca.%'"));

        // The board: each version's rooms, desks, orders, day, levers — and its jackpot from its own account.
        var haiThanBoard = JsonNode.Parse(await admin.BoardAsync(HaiThan, Ct))!;
        var thiemThuBoard = JsonNode.Parse(await admin.BoardAsync(ThiemThu, Ct))!;
        Assert.Equal([1L, 3L, 4L], haiThanBoard["rooms"]!.AsArray().Select(room => room!["room"]!.GetValue<long>()));
        Assert.Equal([1L, 3L, 4L], thiemThuBoard["rooms"]!.AsArray().Select(room => room!["room"]!.GetValue<long>()));
        Assert.Equal((9_100L, 9_300L), (haiThanBoard["rooms"]![1]!["rtpBp"]!.GetValue<long>(), thiemThuBoard["rooms"]![1]!["rtpBp"]!.GetValue<long>()));
        var haiThanJackpot = await world.Db.Ledger.FindBalanceAsync(AccountKind.JackpotReal, BanCaGame.JackpotOwnerOf(HaiThan, RoomKind.Dragon), Ct);
        var thiemThuJackpot = await world.Db.Ledger.FindBalanceAsync(AccountKind.JackpotReal, BanCaGame.JackpotOwnerOf(ThiemThu, RoomKind.Dragon), Ct);
        Assert.NotEqual(haiThanJackpot, thiemThuJackpot);
        Assert.Equal(haiThanJackpot, haiThanBoard["rooms"]![1]!["jackpot"]!.GetValue<long>());
        Assert.Equal(thiemThuJackpot, thiemThuBoard["rooms"]![1]!["jackpot"]!.GetValue<long>());
        Assert.Equal(haiThanDesk.Id, haiThanBoard["desks"]!.AsArray().Single()!["id"]!.GetValue<long>());
        Assert.Equal(thiemThuDesk.Id, thiemThuBoard["desks"]!.AsArray().Single()!["id"]!.GetValue<long>());
        Assert.Equal((1, 3L), (haiThanBoard["orders"]!.AsArray().Count, haiThanBoard["orders"]![0]!["status"]!.GetValue<long>()));
        Assert.Equal((1, 1L), (thiemThuBoard["orders"]!.AsArray().Count, thiemThuBoard["orders"]![0]!["status"]!.GetValue<long>()));
        Assert.Equal((2_000L, 1_000L), (haiThanBoard["today"]![0]!["staked"]!.GetValue<long>(), thiemThuBoard["today"]![0]!["staked"]!.GetValue<long>()));
        Assert.Equal(
            [(3L, 0L, false), (4L, 39L, false), (4L, 79L, false)],
            haiThanBoard["virtual"]!.AsArray().Select(room => (room!["room"]!.GetValue<long>(), room["pot"]!.GetValue<long>(), room["enabled"]!.GetValue<bool>())));
        Assert.Null(haiThanBoard["rooms"]![2]!["seed"]);
        Assert.Equal(
            [(39L, 2_000_000L, 10_000_000L), (79L, 10_000_000L, 80_000_000L)],
            haiThanBoard["rooms"]![2]!["pots"]!.AsArray().Select(pot => (pot!["pot"]!.GetValue<long>(), pot["seed"]!.GetValue<long>(), pot["fullAt"]!.GetValue<long>())));
        Assert.Equal((false, 1L, true, 3L), (
            haiThanBoard["bots"]!["enabled"]!.GetValue<bool>(), haiThanBoard["bots"]!["mostPerDesk"]!.GetValue<long>(),
            thiemThuBoard["bots"]!["enabled"]!.GetValue<bool>(), thiemThuBoard["bots"]!["mostPerDesk"]!.GetValue<long>()));

        // The section's reads: each version's sessions, day, statistics and players; another version's session is not found.
        var today = admin.Today;
        foreach (var (gameId, session, player, staked) in new[] { (HaiThan, haiThanSession, haiThanPlayer, 2_000L), (ThiemThu, thiemThuSession, thiemThuPlayer, 1_000L) })
        {
            Assert.Equal(session.SessionId, JsonNode.Parse(await admin.SessionsAsync(gameId, today, today, null, null, 0, 25, Ct))!["items"]!.AsArray().Single()!["id"]!.GetValue<long>());
            Assert.Equal(staked, JsonNode.Parse((await admin.SessionAsync(gameId, session.SessionId, Ct))!)!["staked"]!.GetValue<long>());
            var day = JsonNode.Parse(await admin.DayAsync(gameId, Ct))!;
            Assert.Equal(staked, day["rooms"]!.AsArray().Single(room => room!["room"]!.GetValue<long>() == 3)!["staked"]!.GetValue<long>());
            Assert.Equal(staked, JsonNode.Parse(await admin.StatsAsync(gameId, today, today, Ct))!["days"]!.AsArray().Single()!["staked"]!.GetValue<long>());
            Assert.Equal(player.Id, JsonNode.Parse(await admin.PlayersAsync(gameId, today, today, null, 0, 25, Ct))!["items"]!.AsArray().Single()!["id"]!.GetValue<long>());
        }

        Assert.Equal([1L, 3L, 4L], JsonNode.Parse(await admin.DayAsync(HaiThan, Ct))!["rooms"]!.AsArray().Select(room => room!["room"]!.GetValue<long>()));
        Assert.Equal(
            [(3L, 0L), (4L, 39L), (4L, 79L)],
            JsonNode.Parse(await admin.DayAsync(HaiThan, Ct))!["jackpots"]!.AsArray().Select(room => (room!["room"]!.GetValue<long>(), room["pot"]!.GetValue<long>())));
        Assert.Null(await admin.SessionAsync(HaiThan, thiemThuSession.SessionId, Ct));
        Assert.Null(await admin.SessionAsync(ThiemThu, haiThanSession.SessionId, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>
    /// A god's jackpot is its own lever (V605, step P4d): an order, its cancel and the virtual pops name the pot — one order pending a pot,
    /// the golden god's and the silver god's side by side, read by the seats by pot; a god's board read with its ceiling, the pops it
    /// shows never above it (VirtualPopsTests). Refused while public sign-up is open, but for the brakes; a pot the room has not refused by name, nothing
    /// written. Audited as <c>game:{id}:room:{room}:pot:{pot}</c>; pot 0 is the room's one jackpot, the call without a pot, its target as
    /// before.
    /// </summary>
    [Fact]
    public async Task A_gods_jackpot_has_its_own_order_cancel_and_virtual_pops_and_a_pot_the_room_lacks_is_refused_by_name()
    {
        const short Gods = (short)RoomKind.Frog;
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(HaiThan, open: true, "the tests", "open for the tests", Ct));
        var desk = await world.Store.OpenDeskAsync(HaiThan, RoomKind.Frog, seed: 7, preRoll: TimeSpan.Zero, Ct);
        var (player, _) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        var dragonDesk = await world.Store.OpenDeskAsync(ThiemThu, RoomKind.Dragon, seed: 7, preRoll: TimeSpan.Zero, Ct);
        var (dragonPlayer, _) = await world.OpenAsync(Funds, dragonDesk.Id, 0, Ct);
        var actor = await ActorAsync(db);
        var admin = Admin(db);
        var open = Admin(db, open: "true");

        // While sign-up is open: an order and turning the virtual pops on are refused; the brakes are not.
        Assert.Equal(BanCaAdminResult.Disabled, await open.OrderPopAsync(HaiThan, Gods, BanCaPot.Golden, player.Id, null, actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.Disabled, await open.SetVirtualAsync(HaiThan, Gods, BanCaPot.Silver, true, actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.Nothing, await open.CancelPopAsync(HaiThan, Gods, BanCaPot.Golden, actor, null, Ct));

        // An order a pot: the two gods' side by side, a second on a pending pot nothing; the seats read them by pot.
        Assert.Equal(BanCaAdminResult.Ok, await admin.OrderPopAsync(HaiThan, Gods, BanCaPot.Golden, player.Id, "vàng", actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.Nothing, await admin.OrderPopAsync(HaiThan, Gods, BanCaPot.Golden, player.Id, null, actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.Ok, await admin.OrderPopAsync(HaiThan, Gods, BanCaPot.Silver, player.Id, null, actor, "smokeadmin", null, Ct));
        var levers = await world.Store.ReadLeversAsync(HaiThan, RoomKind.Frog, Ct);
        Assert.Null(levers.PopOrder);
        Assert.Equal(
            [(BanCaPot.Silver, player.Id), (BanCaPot.Golden, player.Id)],
            levers.GodOrders.OrderBy(order => order.Key).Select(order => (order.Key, order.Value.PlayerId)));

        // Its cancel, a brake whatever the sign-up: the golden god's only.
        Assert.Equal(BanCaAdminResult.Ok, await open.CancelPopAsync(HaiThan, Gods, BanCaPot.Golden, actor, null, Ct));
        Assert.Equal(BanCaAdminResult.Nothing, await admin.CancelPopAsync(HaiThan, Gods, BanCaPot.Golden, actor, null, Ct));
        Assert.Equal([BanCaPot.Silver], (await world.Store.ReadLeversAsync(HaiThan, RoomKind.Frog, Ct)).GodOrders.Keys);

        // The virtual pops: each god's board, off as deployed, read with its ceiling; on and off again (off a brake).
        Assert.Equal(BanCaAdminResult.Ok, await admin.SetVirtualAsync(HaiThan, Gods, BanCaPot.Silver, true, actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.Ok, await admin.SetVirtualAsync(HaiThan, Gods, BanCaPot.Golden, true, actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.Ok, await open.SetVirtualAsync(HaiThan, Gods, BanCaPot.Golden, false, actor, "smokeadmin", null, Ct));
        var silver = await world.Store.ReadVirtualRoomAsync(HaiThan, RoomKind.Frog, BanCaPot.Silver, Ct);
        var golden = await world.Store.ReadVirtualRoomAsync(HaiThan, RoomKind.Frog, BanCaPot.Golden, Ct);
        Assert.Equal((true, 2_000_000L, 10_000_000L), (silver!.On, silver.Seed, silver.FullAt));
        Assert.Equal((false, 10_000_000L, 80_000_000L), (golden!.On, golden.Seed, golden.FullAt));
        Assert.Null((await world.Store.ReadVirtualRoomAsync(ThiemThu, RoomKind.Dragon, Ct))!.FullAt);

        // Pot 0, the room's one jackpot: the call without a pot, its audit target as before.
        Assert.Equal(BanCaAdminResult.Ok, await admin.OrderPopAsync(ThiemThu, (short)RoomKind.Dragon, BanCaPot.Room, dragonPlayer.Id, null, actor, "smokeadmin", null, Ct));
        Assert.Equal(dragonPlayer.Id, (await world.Store.ReadLeversAsync(ThiemThu, RoomKind.Dragon, Ct)).PopOrder?.PlayerId);
        Assert.Equal(BanCaAdminResult.Ok, await admin.CancelPopAsync(ThiemThu, (short)RoomKind.Dragon, BanCaPot.Room, actor, null, Ct));
        Assert.Equal(BanCaAdminResult.Ok, await admin.SetVirtualAsync(ThiemThu, (short)RoomKind.Dragon, BanCaPot.Room, false, actor, "smokeadmin", null, Ct));
        Assert.False((await world.Store.ReadVirtualRoomAsync(ThiemThu, RoomKind.Dragon, Ct))!.On);

        // A pot the room has not — a god's in the dragon's room, in Thiềm Thừ's room 4, in a room without a jackpot: refused by name,
        // nothing written, nothing audited.
        var audited = await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'banca.%'");
        var orders = await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_pop_order");
        Assert.Equal(BanCaAdminResult.NoRoom, await admin.OrderPopAsync(HaiThan, (short)RoomKind.Dragon, BanCaPot.Golden, player.Id, null, actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.NoRoom, await admin.OrderPopAsync(ThiemThu, Gods, BanCaPot.Silver, dragonPlayer.Id, null, actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.NoRoom, await admin.OrderPopAsync(HaiThan, (short)RoomKind.Normal, BanCaPot.Golden, player.Id, null, actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.NoRoom, await admin.CancelPopAsync(HaiThan, (short)RoomKind.Dragon, BanCaPot.Silver, actor, null, Ct));
        Assert.Equal(BanCaAdminResult.NoRoom, await admin.SetVirtualAsync(ThiemThu, Gods, BanCaPot.Golden, true, actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.NoRoom, await admin.SetVirtualAsync(HaiThan, (short)RoomKind.Dragon, BanCaPot.Golden, false, actor, "smokeadmin", null, Ct));
        Assert.Equal((audited, orders), (
            await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'banca.%'"),
            await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_pop_order")));

        Assert.Equal(
            "banca.pop.cancel:game:2400:room:4:pot:79|banca.pop.cancel:game:400:room:3|banca.pop.order.refused:game:2400:room:4:pot:79"
            + "|banca.pop.order:game:2400:room:4:pot:39|banca.pop.order:game:2400:room:4:pot:79|banca.pop.order:game:400:room:3"
            + "|banca.virtual.set.refused:game:2400:room:4:pot:39|banca.virtual.set:game:2400:room:4:pot:39|banca.virtual.set:game:2400:room:4:pot:79"
            + "|banca.virtual.set:game:400:room:3",
            await db.ScalarAsync<string>(
                """
                SELECT string_agg(t.written, '|' ORDER BY t.written COLLATE "C")
                  FROM (SELECT DISTINCT action || ':' || target AS written FROM audit.event WHERE action LIKE 'banca.%') AS t
                """));
        await AssertLedgerHoldsAsync(db);
    }

    private static BanCaHit OrderedPop(long bulletId, long order) =>
        new(bulletId, BanCaGame.FrogFishId(1), FishKinds.GoldenFrog, 0) { Pop = new BanCaPopAsk((short)RoomKind.Frog, BanCaPopCause.FrogCritical, 0) { OrderId = order } };

    private static BanCaAdmin Admin(TestDatabase db, string open = "false") => new(
        NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString)),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = open }).Build(),
        BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId),
        TimeProvider.System);

    /// <summary>An admin user: an audit row names who.</summary>
    private static async Task<long> ActorAsync(TestDatabase db)
    {
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForBaccaratTestsOnly==', decode(repeat('00', 32), 'hex'), 1)
            RETURNING id
            """);
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }

    private static async Task AssertLedgerHoldsAsync(TestDatabase db)
    {
        var report = await LedgerInvariants.CheckAsync(db, Ct);
        Assert.True(report.Accounts > 0);
        Assert.Empty(report.Violations);
    }
}
