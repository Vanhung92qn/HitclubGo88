using System.Text.Json.Nodes;
using Games.BanCa;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.BanCa;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.BanCa.BanCaWorld;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// Bắn Cá's levers and admin page (V346, docs/THIET-KE-BAN-CA.md §11) on real PostgreSQL: the board through backoffice_app; a room's
/// return set and read back by the hosts' lever read; a pop order — one pending a room — read by the hosts, taken by the ordered
/// player's pop in its batch (not by another's, not once cancelled); every lever refused while public sign-up is open, but for the
/// cancel, a brake; every write audited.
/// </summary>
public sealed class BanCaAdminTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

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

        var board = JsonNode.Parse(await admin.BoardAsync(Ct))!;
        Assert.True(board["leversOn"]!.GetValue<bool>());
        Assert.Equal([1L, 3L, 4L], board["rooms"]!.AsArray().Select(room => room!["room"]!.GetValue<long>()));
        Assert.Equal(BossJackpots.Seed, board["rooms"]![1]!["jackpot"]!.GetValue<long>());
        var seat = board["desks"]!.AsArray().Single()!["seats"]!.AsArray().Single()!;
        Assert.Equal((session.SessionId, player.Id, Funds - 2_000, 2L), (seat["sessionId"]!.GetValue<long>(), seat["playerId"]!.GetValue<long>(), seat["holds"]!.GetValue<long>(), seat["flying"]!.GetValue<long>()));
        Assert.Equal((3L, 1L, 2_000L), (board["today"]![0]!["room"]!.GetValue<long>(), board["today"]![0]!["sessions"]!.GetValue<long>(), board["today"]![0]!["staked"]!.GetValue<long>()));

        // The return: set, and read back by the hosts.
        Assert.Equal(BanCaAdminResult.Ok, await admin.SetRtpAsync((short)RoomKind.Dragon, 9_500, actor, null, Ct));
        Assert.Equal(BanCaAdminResult.Nothing, await admin.SetRtpAsync(2, 9_500, actor, null, Ct));
        var levers = await world.Store.ReadLeversAsync(RoomKind.Dragon, Ct);
        Assert.Equal((9_500, 0, (long?)null), (levers.Rules.RtpBasisPoints, levers.AutoLosePercent, levers.PopOrder?.OrderId));

        // A pop order: one pending a room; read by the hosts; cancelled once.
        Assert.Equal(BanCaAdminResult.Ok, await admin.OrderPopAsync((short)RoomKind.Dragon, player.Id, "thử", actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.Nothing, await admin.OrderPopAsync((short)RoomKind.Dragon, player.Id, null, actor, "smokeadmin", null, Ct));
        Assert.Equal(player.Id, (await world.Store.ReadLeversAsync(RoomKind.Dragon, Ct)).PopOrder?.PlayerId);
        Assert.Equal(BanCaAdminResult.Ok, await admin.CancelPopAsync((short)RoomKind.Dragon, actor, null, Ct));
        Assert.Equal(BanCaAdminResult.Nothing, await admin.CancelPopAsync((short)RoomKind.Dragon, actor, null, Ct));
        Assert.Null((await world.Store.ReadLeversAsync(RoomKind.Dragon, Ct)).PopOrder);

        // Sign-up open: the levers are refused, the brake is not.
        var open = Admin(db, open: "true");
        Assert.Equal(BanCaAdminResult.Disabled, await open.SetRtpAsync((short)RoomKind.Dragon, 9_000, actor, null, Ct));
        Assert.Equal(BanCaAdminResult.Disabled, await open.OrderPopAsync((short)RoomKind.Frog, player.Id, null, actor, "smokeadmin", null, Ct));
        Assert.Equal(BanCaAdminResult.Nothing, await open.CancelPopAsync((short)RoomKind.Frog, actor, null, Ct));
        Assert.Equal(9_500, await db.ScalarAsync<int>("SELECT rtp_bp FROM game.banca_room WHERE room_kind = 3"));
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
        Assert.Equal(BanCaAdminResult.Ok, await admin.OrderPopAsync((short)RoomKind.Frog, rival.Id, null, actor, "smokeadmin", null, Ct));
        var rivalOrder = (await world.Store.ReadLeversAsync(RoomKind.Frog, Ct)).PopOrder!.Value.OrderId;
        var refused = await world.WriteAsync(Batch(mine, desk, 2, hits: [OrderedPop(1, rivalOrder)]), Ct);
        Assert.Empty(refused.Pops);
        Assert.Equal("1", await db.ScalarAsync<string>($"SELECT status::text FROM game.banca_pop_order WHERE id = {rivalOrder}"));

        // Cancelled, then ordered for the tamer: the tamer's pop takes it, in its batch, at the jackpot as it held.
        Assert.Equal(BanCaAdminResult.Ok, await admin.CancelPopAsync((short)RoomKind.Frog, actor, null, Ct));
        var cancelled = await world.WriteAsync(Batch(mine, desk, 3, hits: [OrderedPop(2, rivalOrder)]), Ct);
        Assert.Empty(cancelled.Pops);
        Assert.Equal(BanCaAdminResult.Ok, await admin.OrderPopAsync((short)RoomKind.Frog, tamer.Id, null, actor, "smokeadmin", null, Ct));
        var order = (await world.Store.ReadLeversAsync(RoomKind.Frog, Ct)).PopOrder!.Value.OrderId;
        var held = await world.JackpotAsync(RoomKind.Frog, Ct);
        var popped = await world.WriteAsync(Batch(mine, desk, 4, hits: [OrderedPop(3, order)]), Ct);
        Assert.Equal(held, Assert.Single(popped.Pops).Amount);
        Assert.Equal($"2|{mine.SessionId}", await db.ScalarAsync<string>($"SELECT status || '|' || session_id FROM game.banca_pop_order WHERE id = {order}"));
        Assert.Equal(order, await db.ScalarAsync<long>($"SELECT pop_order FROM game.banca_pop WHERE session_id = {mine.SessionId}"));
        Assert.Null((await world.Store.ReadLeversAsync(RoomKind.Frog, Ct)).PopOrder);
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

        var dragon = (await world.Store.ReadVirtualRoomAsync(RoomKind.Dragon, Ct))!;
        Assert.Equal((true, BossJackpots.Seed, 1_000L, 10), (dragon.On, dragon.Seed, dragon.Bets[0], dragon.Bets.Count));
        Assert.True((await world.Store.ReadVirtualRoomAsync(RoomKind.Frog, Ct))!.On);
        Assert.Null(await world.Store.ReadVirtualRoomAsync(RoomKind.Normal, Ct));
        var board = JsonNode.Parse(await admin.BoardAsync(Ct))!;
        Assert.Equal(
            [(3L, true, "V347"), (4L, true, "V347")],
            board["virtual"]!.AsArray().Select(room => (room!["room"]!.GetValue<long>(), room["enabled"]!.GetValue<bool>(), room["changedBy"]!.GetValue<string>())));
        Assert.Equal(3, board["rooms"]!.AsArray().Count);

        // Off is a brake: allowed while sign-up is open; on again is a lever: refused then, allowed once it is closed.
        var open = Admin(db, open: "true");
        Assert.Equal(BanCaAdminResult.Ok, await open.SetVirtualAsync((short)RoomKind.Dragon, false, actor, "smokeadmin", null, Ct));
        Assert.False((await world.Store.ReadVirtualRoomAsync(RoomKind.Dragon, Ct))!.On);
        Assert.Equal(BanCaAdminResult.Disabled, await open.SetVirtualAsync((short)RoomKind.Dragon, true, actor, "smokeadmin", null, Ct));
        Assert.False((await world.Store.ReadVirtualRoomAsync(RoomKind.Dragon, Ct))!.On);
        Assert.Equal(BanCaAdminResult.Ok, await admin.SetVirtualAsync((short)RoomKind.Dragon, true, actor, "smokeadmin", null, Ct));
        Assert.True((await world.Store.ReadVirtualRoomAsync(RoomKind.Dragon, Ct))!.On);
        Assert.Equal(BanCaAdminResult.Nothing, await admin.SetVirtualAsync((short)RoomKind.Normal, true, actor, "smokeadmin", null, Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_virtual_board"));

        board = JsonNode.Parse(await admin.BoardAsync(Ct))!;
        Assert.Equal("admin:smokeadmin", board["virtual"]![0]!["changedBy"]!.GetValue<string>());
        Assert.Equal(
            "banca.virtual.set|banca.virtual.set.refused",
            await db.ScalarAsync<string>("SELECT string_agg(DISTINCT action, '|' ORDER BY action) FROM audit.event WHERE action LIKE 'banca.virtual%'"));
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
