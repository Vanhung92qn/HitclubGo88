using System.Globalization;
using System.Net;
using System.Text.Json;
using Games.Slots;
using Games.Slots.BiNgo;
using Games.Slots.TuThanThu;
using Games.Slots.Cc30;
using Games.Slots.Frankenstein;
using Games.Slots.LocMaNhuY;
using Games.Slots.Momotaro;
using Games.Slots.LanSinh;
using Games.Slots.NaTra;
using Games.Slots.OngDo;
using Games.Slots.Santa;
using Games.Slots.TayDu;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Identity.Tests;

/// <summary>
/// The cc30 slot family's panel (docs/THIET-KE-SLOT-CC30.md §9; V282, <see cref="Cc30SlotAdmin"/>), as backoffice_app over a real
/// database with the game's own session store: an order applies to exactly one paid spin and is spent; a new one replaces the one
/// waiting; a cancel says whether anything waited; what the version cannot lay, a name of nobody or of a bot, and an open sign-up are
/// refused; the board tells the span; and the functions belong to their NOLOGIN roles.
/// </summary>
public sealed class Cc30SlotAdminTests(PostgresFixture fixture)
{
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_order_is_applied_by_one_paid_spin_replaced_by_a_new_one_and_cancelled_each_audited()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();

        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(NaTraGame.Gid, player.Username, NaTraOrders.FreeOption, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(NaTraGame.Gid, player.Username, NaTraOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal("1:3 2:1", await h.Db.ScalarAsync<string>("SELECT string_agg(row_number || ':' || status, ' ') FROM (SELECT status, row_number() OVER (ORDER BY id) FROM game.cc30_slot_force) AS x"));

        // The paid spin takes the order waiting: it is spent, the session's outcome came from it.
        var forced = await h.SpinAsync(player, "55");
        Assert.True(forced.Finished);
        Assert.Equal((short)2, await h.Db.ScalarAsync<short>($"SELECT status FROM game.cc30_slot_force WHERE applied_session_id = {forced.SessionId}"));
        Assert.Equal((short)OutcomeSource.Forced, await h.Db.ScalarAsync<short>($"SELECT outcome_from FROM game.cc30_slot_session WHERE id = {forced.SessionId}"));

        // Spent: the next paid spin is the game's own, and no order names it.
        var next = await h.SpinAsync(player, "55");
        Assert.Equal((short)OutcomeSource.Drawn, await h.Db.ScalarAsync<short>($"SELECT outcome_from FROM game.cc30_slot_session WHERE id = {next.SessionId}"));
        Assert.Equal(0L, await h.Db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_force WHERE applied_session_id = {next.SessionId}"));
        await h.PlayOutAsync(player);

        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(NaTraGame.Gid, player.Username, NaTraOrders.JackpotPick, (short)JackpotTier.Mini, actor, "smokeadmin", Ip, Ct));
        Assert.True(await h.Admin.CancelOrderAsync(NaTraGame.Gid, player.Username, actor, Ip, Ct));
        Assert.False(await h.Admin.CancelOrderAsync(NaTraGame.Gid, player.Username, actor, Ip, Ct));
        Assert.Equal(
            "cc30slot.order.set game:421 | cc30slot.order.set game:421 | cc30slot.order.set game:421 | cc30slot.order.cancel game:421",
            await h.Db.ScalarAsync<string>("SELECT string_agg(action || ' ' || target, ' | ' ORDER BY id) FROM audit.event WHERE action LIKE 'cc30slot.%'"));
    }

    [Fact]
    public async Task What_the_version_cannot_lay_a_name_of_nobody_or_of_a_bot_and_an_open_sign_up_are_refused()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();
        var bot = await h.BotAsync();

        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(NaTraGame.Gid, player.Username, 9, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(NaTraGame.Gid, player.Username, NaTraOrders.JackpotPick, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(NaTraGame.Gid, player.Username, NaTraOrders.FreeOption, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(999, player.Username, NaTraOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.SetAutoLoseAsync(NaTraGame.Gid, 10_001, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.NoSuchPlayer, await h.Admin.OrderAsync(NaTraGame.Gid, "nobody", NaTraOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.NoSuchPlayer, await h.Admin.OrderAsync(NaTraGame.Gid, bot.Username, NaTraOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(0L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_force"));

        await using var open = await Harness.CreateAsync(fixture, signUpOpen: true);
        var other = await open.InsertAdminAsync();
        var theirs = await open.PlayerAsync();
        Assert.Equal(SlotOrderResult.Disabled, await open.Admin.OrderAsync(NaTraGame.Gid, theirs.Username, NaTraOrders.Nothing, null, other, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Disabled, await open.Admin.SetAutoLoseAsync(NaTraGame.Gid, 5_000, other, "smokeadmin", Ip, Ct));
        Assert.Equal(0L, await open.Db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_force"));
        Assert.Equal(0L, await open.Db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_lever"));
        Assert.Equal(2L, await open.Db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'cc30slot.%.refused'"));
    }

    [Fact]
    public async Task The_board_tells_the_span_its_sources_days_players_pools_orders_and_who_plays_now()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var a = await h.PlayerAsync();
        var b = await h.PlayerAsync();
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(NaTraGame.Gid, a.Username, NaTraOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        var lost = await h.SpinAsync(a, "55");
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(NaTraGame.Gid, b.Username, NaTraOrders.JackpotPick, (short)JackpotTier.Mini, actor, "smokeadmin", Ip, Ct));
        await h.SpinAsync(b, "35");
        var picks = await h.PlayOutAsync(b);
        var drawn = await h.SpinAsync(a, "11");
        await h.PlayOutAsync(a);
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetAutoLoseAsync(NaTraGame.Gid, 2_500, actor, "smokeadmin", Ip, Ct));

        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        using var page = JsonDocument.Parse(await h.Admin.BoardAsync(NaTraGame.Gid, DateTimeOffset.UtcNow, today.AddDays(-1), today, Ct));
        var board = page.RootElement.GetProperty("board");
        Assert.True(board.GetProperty("open").GetBoolean());
        Assert.Equal(2_500, board.GetProperty("autoLoseBp").GetInt32());
        var pools = board.GetProperty("pools").EnumerateArray().ToList();
        Assert.Equal(28, pools.Count);
        // ×1's Xích Hỏa first: 200 coins of 25 at the least (the drawn spin at "11" fed it, and might have popped it).
        Assert.Equal((1, 1), (pools[0].GetProperty("betLevel").GetInt32(), pools[0].GetProperty("tier").GetInt32()));
        Assert.InRange(pools[0].GetProperty("amount").GetInt64(), 5_000, 5_001);
        var sources = board.GetProperty("bySource").EnumerateArray().ToDictionary(s => s.GetProperty("source").GetInt32(), s => s);
        Assert.Equal(2, sources[(int)OutcomeSource.Forced].GetProperty("sessions").GetInt32());
        Assert.Equal(1, sources[(int)OutcomeSource.Forced].GetProperty("pops").GetInt32());
        Assert.Equal(picks[^1].JackpotWon + picks[^1].Boost, sources[(int)OutcomeSource.Forced].GetProperty("jackpotWon").GetInt64());
        Assert.Equal(1, sources[(int)OutcomeSource.Drawn].GetProperty("sessions").GetInt32());

        var days = board.GetProperty("days").EnumerateArray().ToList();
        Assert.Equal([today.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)], days.Select(d => d.GetProperty("day").GetString()));
        Assert.Equal((3, 2, 220_000L + 22_000 + 200), (days[1].GetProperty("sessions").GetInt32(), days[1].GetProperty("players").GetInt32(), days[1].GetProperty("bet").GetInt64()));
        Assert.Equal([(a.Username, 2), (b.Username, 1)], board.GetProperty("players").EnumerateArray().Select(p => (p.GetProperty("username").GetString()!, p.GetProperty("sessions").GetInt32())));
        Assert.Equal(new[] { a.Username, b.Username }.Order(StringComparer.Ordinal), board.GetProperty("live").EnumerateArray().Select(p => p.GetProperty("username").GetString()!).Order(StringComparer.Ordinal));
        Assert.Equal([2, 2], board.GetProperty("orders").EnumerateArray().Select(o => o.GetProperty("status").GetInt32()));
        Assert.Equal(
            [drawn.SessionId, lost.SessionId],
            board.GetProperty("recent").EnumerateArray().Select(r => r.GetProperty("id").GetInt64()).Where(id => id == drawn.SessionId || id == lost.SessionId));
        Assert.Equal(today, DateOnly.ParseExact(page.RootElement.GetProperty("today").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task The_panels_functions_belong_to_their_nologin_roles_and_to_backoffice_app_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal(
            "admin_cancel_cc30_slot_orders:result_setter,admin_cc30_slot_board:admin_board_reader,admin_order_cc30_slot_spin:result_setter,admin_set_cc30_slot_auto_lose:result_setter",
            await db.ScalarAsync<string>(
                """
                SELECT string_agg(p.proname || ':' || r.rolname, ',' ORDER BY p.proname)
                  FROM pg_proc AS p JOIN pg_roles AS r ON r.oid = p.proowner
                 WHERE p.pronamespace = 'game'::regnamespace AND p.prosecdef AND p.proname LIKE '%cc30_slot%'
                """));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_proc AS p
             WHERE p.pronamespace = 'game'::regnamespace AND p.proname LIKE '%cc30_slot%' AND p.prosecdef
               AND (has_function_privilege('platform_app', p.oid, 'EXECUTE') OR NOT has_function_privilege('backoffice_app', p.oid, 'EXECUTE'))
            """));
        // A session's state: read by admin_board_reader since V474 — for game.slot_admin_ahead alone, an open session's alone
        // (docs/THIET-KE-ADMIN-SLOT.md §7, S3) — and still never by backoffice_app itself.
        Assert.True(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.cc30_slot_session', 'state', 'SELECT')"));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_column_privilege('backoffice_app', 'game.cc30_slot_session', 'state', 'SELECT')"));
    }

    /// <summary>
    /// Ông Đồ's orders (OD6, cách A) through the panel: a free game laid on a level with no gold to take sends one in at its next spin and
    /// opens at the level's spin after, Hũ Tài popping in it; the order waits — on the panel, where it can be cancelled — until the spin
    /// that opens the free game; a kind or tier it has not is refused; its board tells its 16 pools.
    /// </summary>
    [Fact]
    public async Task An_ong_do_free_game_is_laid_within_two_spins_and_its_board_tells_its_sixteen_pools()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false, gameId: OngDoGame.Gid);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();

        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(OngDoGame.Gid, player.Username, OngDoOrders.FreeGame, (short)JackpotTier.Mini, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(OngDoGame.Gid, player.Username, OngDoOrders.Nothing, (short)JackpotTier.Major, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(OngDoGame.Gid, player.Username, 3, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(OngDoGame.Gid, player.Username, OngDoOrders.FreeGame, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));

        // A level never played has no gold: the first spin sends one in, and the order still waits; the level's next opens the free game
        // and is the session the order is applied to.
        var planted = await h.SpinAsync(player, "10");
        Assert.True(planted.Finished);
        Assert.Equal((short)1, await h.Db.ScalarAsync<short>($"SELECT status FROM game.cc30_slot_force WHERE player_id = {player.Test.Id}"));
        var opened = await h.SpinAsync(player, "10");
        Assert.False(opened.Finished);
        Assert.Equal((short)OutcomeSource.Forced, await h.Db.ScalarAsync<short>($"SELECT outcome_from FROM game.cc30_slot_session WHERE id = {opened.SessionId}"));
        Assert.Equal((short)2, await h.Db.ScalarAsync<short>($"SELECT status FROM game.cc30_slot_force WHERE applied_session_id = {opened.SessionId}"));
        var steps = await h.PlayOutAsync(player);
        Assert.Contains(steps, step => step.JackpotTier == JackpotTier.Grand);

        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        using var page = JsonDocument.Parse(await h.Admin.BoardAsync(OngDoGame.Gid, DateTimeOffset.UtcNow, today, today, Ct));
        var board = page.RootElement.GetProperty("board");
        var pools = board.GetProperty("pools").EnumerateArray().ToList();
        Assert.Equal(16, pools.Count);
        Assert.Equal(
            [.. Enumerable.Range(1, 8).SelectMany(level => new[] { (level, 3), (level, 4) })],
            pools.Select(pool => (pool.GetProperty("betLevel").GetInt32(), pool.GetProperty("tier").GetInt32())));
        // Hũ Tài of "10" popped and went back to its seed: 2,000 bets of 1,000.
        Assert.Equal(2_000_000, pools[1].GetProperty("amount").GetInt64());
        var forced = board.GetProperty("bySource").EnumerateArray().Single(s => s.GetProperty("source").GetInt32() == (int)OutcomeSource.Forced);
        Assert.Equal(2, forced.GetProperty("sessions").GetInt32());
        Assert.InRange(forced.GetProperty("pops").GetInt32(), 1, 3);   // a free spin may pop one more as drawn
    }

    /// <summary>
    /// Bí Ngô's orders as the page lays them (BN7): a respin, a free game with or without the GRAND, nothing — and what Bí Ngô cannot lay
    /// refused. From a moon of 0 an order of a free game pushes it to 2 and waits; the player's next paid spin fills it, the free game
    /// opens at the chain's end, the GRAND pops; the board tells the ten GRANDs, the tenth keyed level 10.
    /// </summary>
    [Fact]
    public async Task A_bi_ngo_free_game_with_the_grand_is_laid_in_two_spins_and_its_board_tells_its_ten_grands()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false, gameId: BiNgoGame.Gid);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();

        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(BiNgoGame.Gid, player.Username, BiNgoOrders.FreeGame, (short)JackpotTier.Major, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(BiNgoGame.Gid, player.Username, BiNgoOrders.Respin, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(BiNgoGame.Gid, player.Username, 4, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(BiNgoGame.Gid, player.Username, BiNgoOrders.Respin, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(BiNgoGame.Gid, player.Username, BiNgoOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(BiNgoGame.Gid, player.Username, BiNgoOrders.FreeGame, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));

        var pushed = await h.SpinAsync(player, "10");
        await h.PlayOutAsync(player);
        Assert.Equal((short)1, await h.Db.ScalarAsync<short>($"SELECT status FROM game.cc30_slot_force WHERE player_id = {player.Test.Id} AND game_id = 429 ORDER BY id DESC LIMIT 1"));
        var opened = await h.SpinAsync(player, "10");
        Assert.Equal((short)2, await h.Db.ScalarAsync<short>($"SELECT status FROM game.cc30_slot_force WHERE applied_session_id = {opened.SessionId}"));
        var steps = await h.PlayOutAsync(player);
        Assert.Contains(steps, step => step.Command == PlayCommand.FreeSpin);
        Assert.Contains(steps, step => step.JackpotTier == JackpotTier.Grand);

        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        using var page = JsonDocument.Parse(await h.Admin.BoardAsync(BiNgoGame.Gid, DateTimeOffset.UtcNow, today, today, Ct));
        var pools = page.RootElement.GetProperty("board").GetProperty("pools").EnumerateArray().ToList();
        Assert.Equal([.. Enumerable.Range(1, 10).Select(level => (level, 4))], pools.Select(pool => (pool.GetProperty("betLevel").GetInt32(), pool.GetProperty("tier").GetInt32())));
        Assert.Equal(1_000_000, pools[0].GetProperty("amount").GetInt64());     // GRAND of "10" popped, back at its seed
        Assert.Equal(1_000_000_000, pools[9].GetProperty("amount").GetInt64());
        Assert.True(pushed.SessionId < opened.SessionId);
    }

    /// <summary>
    /// Frankenstein's orders as the page lays them (FK6): the instant cash of 6 to 14 pins, a free game with or without the GRAND,
    /// nothing — and what Frankenstein cannot lay refused. The cash pays its pins on the next paid spin; the GRAND pops in a respin of
    /// the free game, which plays on; the board tells the ten GRANDs, the tenth keyed level 10.
    /// </summary>
    [Fact]
    public async Task Frankensteins_cash_and_free_game_with_the_grand_are_laid_and_its_board_tells_its_ten_grands()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false, gameId: FrankensteinGame.Gid);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();

        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(FrankensteinGame.Gid, player.Username, FrankensteinOrders.FreeGame, (short)JackpotTier.Major, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(FrankensteinGame.Gid, player.Username, 8, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(FrankensteinGame.Gid, player.Username, 5, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(FrankensteinGame.Gid, player.Username, 15, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(FrankensteinGame.Gid, player.Username, FrankensteinOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(FrankensteinGame.Gid, player.Username, 8, null, actor, "smokeadmin", Ip, Ct));

        // Eight pins: ×20 the total bet, the session over.
        var cash = await h.SpinAsync(player, "10");
        Assert.True(cash.Finished);
        Assert.Equal(20 * 1_000L, FrankensteinGame.Ladder.Of("10")!.Value.Pay(FrankensteinGame.ReadShown(cash.Shown).CashCoins));
        Assert.Equal((short)2, await h.Db.ScalarAsync<short>($"SELECT status FROM game.cc30_slot_force WHERE applied_session_id = {cash.SessionId}"));

        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(FrankensteinGame.Gid, player.Username, FrankensteinOrders.FreeGame, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));
        var opened = await h.SpinAsync(player, "10");
        var steps = await h.PlayOutAsync(player);
        Assert.Equal(FrankensteinGame.FreeSpins, steps.Count(step => step.Command == PlayCommand.FreeSpin));
        Assert.Contains(steps, step => step.Command == PlayCommand.Respin && step.JackpotTier == JackpotTier.Grand);

        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        using var page = JsonDocument.Parse(await h.Admin.BoardAsync(FrankensteinGame.Gid, DateTimeOffset.UtcNow, today, today, Ct));
        var pools = page.RootElement.GetProperty("board").GetProperty("pools").EnumerateArray().ToList();
        Assert.Equal([.. Enumerable.Range(1, 10).Select(level => (level, 4))], pools.Select(pool => (pool.GetProperty("betLevel").GetInt32(), pool.GetProperty("tier").GetInt32())));
        Assert.Equal(750_000, pools[0].GetProperty("amount").GetInt64());     // GRAND of "10" popped, back at its seed
        Assert.Equal(750_000_000, pools[9].GetProperty("amount").GetInt64());
        Assert.True(cash.SessionId < opened.SessionId);
    }

    /// <summary>
    /// Lộc Mã Như Ý's orders as the page lays them (Q9): a free game with or without the GRAND ("Mã Đáo Thành Công"), nothing — and what it
    /// cannot lay refused. The GRAND pops at the eighth Horse that leaves the free game's board, which ends it; the board tells the ten
    /// GRANDs, the tenth keyed level 10; the level's board stays the player's carry.
    /// </summary>
    [Fact]
    public async Task Loc_ma_nhu_ys_free_game_with_the_grand_is_laid_and_its_board_tells_its_ten_grands()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false, gameId: LocMaNhuYGame.Gid);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();

        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(LocMaNhuYGame.Gid, player.Username, LocMaNhuYOrders.FreeGame, (short)JackpotTier.Major, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(LocMaNhuYGame.Gid, player.Username, LocMaNhuYOrders.Nothing, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(LocMaNhuYGame.Gid, player.Username, 3, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(LocMaNhuYGame.Gid, player.Username, LocMaNhuYOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));

        var blank = await h.SpinAsync(player, "10");
        Assert.True(blank.Finished);
        Assert.Equal((LocMaNhuYBonus.Empty, LocMaNhuYBonus.Empty), (LocMaNhuYGame.ReadShown(blank.Shown).Play.Left, LocMaNhuYGame.ReadShown(blank.Shown).Play.Right));
        Assert.Equal((short)2, await h.Db.ScalarAsync<short>($"SELECT status FROM game.cc30_slot_force WHERE applied_session_id = {blank.SessionId}"));

        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(LocMaNhuYGame.Gid, player.Username, LocMaNhuYOrders.FreeGame, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));
        var opened = await h.SpinAsync(player, "10");
        var steps = await h.PlayOutAsync(player);
        Assert.Equal(11, steps.Count(step => step.Command == PlayCommand.FreeSpin));
        Assert.Equal(JackpotTier.Grand, steps[^1].JackpotTier);

        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        using var page = JsonDocument.Parse(await h.Admin.BoardAsync(LocMaNhuYGame.Gid, DateTimeOffset.UtcNow, today, today, Ct));
        var pools = page.RootElement.GetProperty("board").GetProperty("pools").EnumerateArray().ToList();
        Assert.Equal([.. Enumerable.Range(1, 10).Select(level => (level, 4))], pools.Select(pool => (pool.GetProperty("betLevel").GetInt32(), pool.GetProperty("tier").GetInt32())));
        Assert.Equal(500_000, pools[0].GetProperty("amount").GetInt64());     // GRAND of "10" popped, back at its seed
        Assert.Equal(500_000_000, pools[9].GetProperty("amount").GetInt64());
        Assert.True(blank.SessionId < opened.SessionId);
    }

    /// <summary>
    /// Momotaro's orders as the page lays them (MO5): a dog, a free game with or without the GRAND, nothing — and what Momotaro cannot lay
    /// refused. From a bar of 0 an order of a free game fills it four Oni a spin and waits; the third paid spin opens the free game, the King
    /// falls, the GRAND pops; the board tells the ten GRANDs, the tenth keyed level 10.
    /// </summary>
    [Fact]
    public async Task A_momotaro_free_game_with_the_grand_is_laid_in_three_spins_and_its_board_tells_its_ten_grands()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false, gameId: MomotaroGame.Gid);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();

        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(MomotaroGame.Gid, player.Username, MomotaroOrders.FreeGame, (short)JackpotTier.Major, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(MomotaroGame.Gid, player.Username, MomotaroOrders.Dog, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(MomotaroGame.Gid, player.Username, 4, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(MomotaroGame.Gid, player.Username, MomotaroOrders.Dog, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(MomotaroGame.Gid, player.Username, MomotaroOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(MomotaroGame.Gid, player.Username, MomotaroOrders.FreeGame, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));

        var first = await h.SpinAsync(player, "10");
        await h.PlayOutAsync(player);
        await h.SpinAsync(player, "10");
        await h.PlayOutAsync(player);
        Assert.Equal((short)1, await h.Db.ScalarAsync<short>($"SELECT status FROM game.cc30_slot_force WHERE player_id = {player.Test.Id} AND game_id = 432 ORDER BY id DESC LIMIT 1"));
        var opened = await h.SpinAsync(player, "10");
        Assert.Equal((short)2, await h.Db.ScalarAsync<short>($"SELECT status FROM game.cc30_slot_force WHERE applied_session_id = {opened.SessionId}"));
        var steps = await h.PlayOutAsync(player);
        Assert.Contains(steps, step => step.Command == PlayCommand.FreeSpin);
        Assert.Contains(steps, step => step.JackpotTier == JackpotTier.Grand);

        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        using var page = JsonDocument.Parse(await h.Admin.BoardAsync(MomotaroGame.Gid, DateTimeOffset.UtcNow, today, today, Ct));
        var pools = page.RootElement.GetProperty("board").GetProperty("pools").EnumerateArray().ToList();
        Assert.Equal([.. Enumerable.Range(1, 10).Select(level => (level, 4))], pools.Select(pool => (pool.GetProperty("betLevel").GetInt32(), pool.GetProperty("tier").GetInt32())));
        Assert.Equal(800_000, pools[0].GetProperty("amount").GetInt64());     // GRAND of "10" popped, back at its seed
        Assert.Equal(800_000_000, pools[9].GetProperty("amount").GetInt64());
        Assert.True(first.SessionId < opened.SessionId);
    }

    /// <summary>
    /// Tứ Thần Thú's orders as the page lays them (TT8): a chain led to a guardian's bar, to the GRAND, or nothing — and what Tứ Thần Thú
    /// cannot lay refused. The GRAND's order is the player's next paid spin's: its chain pops the level's GRAND, the order applied to it; the
    /// board tells the eight GRANDs.
    /// </summary>
    [Fact]
    public async Task A_tu_than_thu_order_leads_the_next_chain_to_the_grand_and_its_board_tells_its_eight_grands()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false, gameId: TuThanThuGame.Gid);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();

        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(TuThanThuGame.Gid, player.Username, TuThanThuOrders.Turtle, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(TuThanThuGame.Gid, player.Username, TuThanThuOrders.Jackpot, (short)JackpotTier.Major, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(TuThanThuGame.Gid, player.Username, 7, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(TuThanThuGame.Gid, player.Username, TuThanThuOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(TuThanThuGame.Gid, player.Username, TuThanThuOrders.Phoenix, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(TuThanThuGame.Gid, player.Username, TuThanThuOrders.Jackpot, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));

        var spin = await h.SpinAsync(player, "10");
        Assert.Equal((short)2, await h.Db.ScalarAsync<short>($"SELECT status FROM game.cc30_slot_force WHERE applied_session_id = {spin.SessionId}"));
        var steps = await h.PlayOutAsync(player);
        Assert.Single(steps, step => step.JackpotTier == JackpotTier.Grand);
        Assert.True(TuThanThuGame.ReadShown(steps[^1].Shown).After.Collected >= TuThanThuGame.JackpotAt);

        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        using var page = JsonDocument.Parse(await h.Admin.BoardAsync(TuThanThuGame.Gid, DateTimeOffset.UtcNow, today, today, Ct));
        var pools = page.RootElement.GetProperty("board").GetProperty("pools").EnumerateArray().ToList();
        Assert.Equal([.. Enumerable.Range(1, 8).Select(level => (level, 4))], pools.Select(pool => (pool.GetProperty("betLevel").GetInt32(), pool.GetProperty("tier").GetInt32())));
        Assert.Equal(1_000_000, pools[0].GetProperty("amount").GetInt64());     // GRAND of "10" popped, back at its seed
        Assert.Equal(500_000_000, pools[7].GetProperty("amount").GetInt64());
    }

    /// <summary>
    /// Lân Sinh's orders (docs/THIET-KE-SLOT-CC30-WAYS.md LS8): Lì Xì only with a tier, the free spins and nothing only without; Lì Xì with
    /// the GRAND is laid on the next paid spin and won with the GRAND; the board tells the 40 pools.
    /// </summary>
    [Fact]
    public async Task A_lan_sinh_li_xi_with_the_grand_is_laid_on_the_next_spin_and_its_board_tells_its_forty_pools()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false, gameId: LanSinhGame.Gid);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();

        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(LanSinhGame.Gid, player.Username, LanSinhOrders.Envelopes, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(LanSinhGame.Gid, player.Username, LanSinhOrders.FreeSpins12, (short)JackpotTier.Mini, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(LanSinhGame.Gid, player.Username, 6, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(LanSinhGame.Gid, player.Username, LanSinhOrders.FreeSpins20, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(LanSinhGame.Gid, player.Username, LanSinhOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(LanSinhGame.Gid, player.Username, LanSinhOrders.Envelopes, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));

        var opened = await h.SpinAsync(player, "10");
        Assert.Equal((short)2, await h.Db.ScalarAsync<short>($"SELECT status FROM game.cc30_slot_force WHERE applied_session_id = {opened.SessionId}"));
        var steps = await h.PlayOutAsync(player);
        Assert.Equal(JackpotTier.Grand, Assert.Single(steps, step => step.JackpotTier is not null).JackpotTier);

        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        using var page = JsonDocument.Parse(await h.Admin.BoardAsync(LanSinhGame.Gid, DateTimeOffset.UtcNow, today, today, Ct));
        var pools = page.RootElement.GetProperty("board").GetProperty("pools").EnumerateArray().ToList();
        Assert.Equal(40, pools.Count);
        Assert.Equal([.. Enumerable.Range(1, 10).SelectMany(level => Enumerable.Range(1, 4).Select(tier => (level, tier)))], pools.Select(pool => (pool.GetProperty("betLevel").GetInt32(), pool.GetProperty("tier").GetInt32())));
        Assert.Equal(20_000L * 50, pools[3].GetProperty("amount").GetInt64());     // GRAND of "10" popped, back at its seed
        Assert.Equal(1_000_000_000L, pools[39].GetProperty("amount").GetInt64());
    }

    /// <summary>
    /// Tây Du's orders (docs/THIET-KE-SLOT-CC30-WAYS.md TD9): Tiệc Bàn Đào only with one of its three tiers, the free game and nothing only
    /// without; Tiệc Bàn Đào with the GRAND is laid on the next paid spin and won with the GRAND alone; the board tells the 18 pools.
    /// </summary>
    [Fact]
    public async Task A_tay_du_tiec_ban_dao_with_the_grand_is_laid_on_the_next_spin_and_its_board_tells_its_eighteen_pools()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false, gameId: TayDuGame.Gid);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();

        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(TayDuGame.Gid, player.Username, TayDuOrders.Peaches, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(TayDuGame.Gid, player.Username, TayDuOrders.Peaches, (short)JackpotTier.Mini, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(TayDuGame.Gid, player.Username, TayDuOrders.FreeGame, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(TayDuGame.Gid, player.Username, 4, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(TayDuGame.Gid, player.Username, TayDuOrders.FreeGame, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(TayDuGame.Gid, player.Username, TayDuOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(TayDuGame.Gid, player.Username, TayDuOrders.Peaches, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));

        var opened = await h.SpinAsync(player, "10");
        Assert.Equal((short)2, await h.Db.ScalarAsync<short>($"SELECT status FROM game.cc30_slot_force WHERE applied_session_id = {opened.SessionId}"));
        var steps = await h.PlayOutAsync(player);
        var pop = Assert.Single(steps, step => step.JackpotTier is not null);
        Assert.Equal((JackpotTier.Grand, 0L), (pop.JackpotTier!.Value, pop.Boost));

        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        using var page = JsonDocument.Parse(await h.Admin.BoardAsync(TayDuGame.Gid, DateTimeOffset.UtcNow, today, today, Ct));
        var pools = page.RootElement.GetProperty("board").GetProperty("pools").EnumerateArray().ToList();
        Assert.Equal(18, pools.Count);
        Assert.Equal([.. Enumerable.Range(1, 6).SelectMany(level => Enumerable.Range(2, 3).Select(tier => (level, tier)))], pools.Select(pool => (pool.GetProperty("betLevel").GetInt32(), pool.GetProperty("tier").GetInt32())));
        Assert.Equal(50_000L * 20, pools[2].GetProperty("amount").GetInt64());     // GRAND of "10" popped, back at its seed
        Assert.Equal(250_000_000L, pools[17].GetProperty("amount").GetInt64());
    }

    /// <summary>
    /// Santa's orders (docs/THIET-KE-SLOT-CC30-CASCADE.md SA13): the free game with or without the GRAND, nothing without a tier — and what
    /// Santa cannot lay refused. The free game with the GRAND is laid on the next paid spin, its free game pops the level's GRAND; the board
    /// tells the ten GRANDs.
    /// </summary>
    [Fact]
    public async Task A_santa_free_game_with_the_grand_is_laid_on_the_next_spin_and_its_board_tells_its_ten_grands()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false, gameId: SantaGame.Gid);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();

        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(SantaGame.Gid, player.Username, SantaOrders.FreeGame, (short)JackpotTier.Major, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(SantaGame.Gid, player.Username, SantaOrders.Nothing, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(SantaGame.Gid, player.Username, 3, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(SantaGame.Gid, player.Username, SantaOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(SantaGame.Gid, player.Username, SantaOrders.FreeGame, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(SantaGame.Gid, player.Username, SantaOrders.FreeGame, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));

        var opened = await h.SpinAsync(player, "10");
        Assert.Equal((short)2, await h.Db.ScalarAsync<short>($"SELECT status FROM game.cc30_slot_force WHERE applied_session_id = {opened.SessionId}"));
        var steps = await h.PlayOutAsync(player);
        Assert.Equal(JackpotTier.Grand, Assert.Single(steps, step => step.JackpotTier is not null).JackpotTier);
        Assert.Contains(steps, step => step.Command == PlayCommand.FreeSpin);

        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        using var page = JsonDocument.Parse(await h.Admin.BoardAsync(SantaGame.Gid, DateTimeOffset.UtcNow, today, today, Ct));
        var pools = page.RootElement.GetProperty("board").GetProperty("pools").EnumerateArray().ToList();
        Assert.Equal([.. Enumerable.Range(1, 10).Select(level => (level, 4))], pools.Select(pool => (pool.GetProperty("betLevel").GetInt32(), pool.GetProperty("tier").GetInt32())));
        Assert.Equal(500_000, pools[0].GetProperty("amount").GetInt64());     // GRAND of "10" popped, back at its seed
        Assert.Equal(500_000_000, pools[9].GetProperty("amount").GetInt64());
    }

    private sealed record Player(string Username, TestPlayer Test);

    private sealed class Harness : IAsyncDisposable
    {
        private Harness(TestDatabase db, bool signUpOpen, short gameId)
        {
            Db = db;
            GameId = gameId;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = signUpOpen ? "true" : "false" })
                .Build();
            Admin = new Cc30SlotAdmin(Backoffice, configuration);
            Store = new Cc30SlotSessionStore(
                db.App,
                db.Ledger,
                TimeProvider.System,
                BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId),
                new CryptoRandomSource(),
                configuration,
                NullLogger<Cc30SlotSessionStore>.Instance);
            Players = new TaiXiuWorld(db);
        }

        public TestDatabase Db { get; }

        /// <summary>The version the harness spins: Na Tra unless said.</summary>
        public short GameId { get; }

        public NpgsqlDataSource Backoffice { get; }

        public Cc30SlotAdmin Admin { get; }

        private Cc30SlotSessionStore Store { get; }

        private TaiXiuWorld Players { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture, bool signUpOpen, short gameId = NaTraGame.Gid)
        {
            var harness = new Harness(await fixture.CreateDatabaseAsync(), signUpOpen, gameId);
            await new GameSwitchStore(harness.Db.App).SetAsync(gameId, open: true, "the tests", null, Ct);
            return harness;
        }

        public async Task<Player> PlayerAsync()
        {
            var player = await Players.PlayerAsync(10_000_000, Ct);
            return new Player(await Db.ScalarAsync<string>($"SELECT username FROM identity.player WHERE id = {player.Id}"), player);
        }

        /// <summary>A bot of the card reserve: a player of kind 2.</summary>
        public async Task<Player> BotAsync()
        {
            var bot = await PlayerAsync();
            await using var kind = Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 2 WHERE id = {bot.Test.Id}");
            Assert.Equal(1, await kind.ExecuteNonQueryAsync(Ct));
            return bot;
        }

        /// <summary>A paid spin that must be played.</summary>
        public async Task<Cc30SlotPlayed> SpinAsync(Player player, string betId)
        {
            var order = new Cc30SpinOrder(await Store.NextSessionIdAsync(Ct), Guid.NewGuid(), GameId, player.Test.Id, player.Test.LoginId, betId, "9929---" + Guid.NewGuid().ToString("D"));
            var result = await Store.SpinAsync(order, Ct);
            return result.Played ?? throw new Xunit.Sdk.XunitException($"The paid spin was refused: {result.Refusal}.");
        }

        /// <summary>The player's open session to its end: option 1, the first closed cell of a pick.</summary>
        public async Task<List<Cc30SlotPlayed>> PlayOutAsync(Player player)
        {
            var steps = new List<Cc30SlotPlayed>();
            while (await Store.OpenSessionOfAsync(player.Test.Id, GameId, Ct) is { } open)
            {
                var argument = open.Next switch
                {
                    PlayCommand.FreeSpinOption => 1,
                    PlayCommand.MiniGame when GameId == LanSinhGame.Gid => LanSinhGame.Read(open.State).Envelopes!.Closed[0],
                    PlayCommand.MiniGame when GameId == TayDuGame.Gid => Enumerable.Range(0, PeachBanquet.CellCount).First(cell => !TayDuGame.Read(open.State).Peaches!.Opened.Contains(cell)) + 1,
                    PlayCommand.MiniGame => NaTraGame.Read(open.State).Pick!.Cells.Select((value, cell) => (value, cell)).First(entry => entry.value == 0).cell,
                    _ => 0,
                };
                var result = await Store.AdvanceAsync(new Cc30StepOrder(GameId, player.Test.Id, "9929---" + Guid.NewGuid().ToString("D"), open.Next, argument), Ct);
                steps.Add(result.Played ?? throw new Xunit.Sdk.XunitException($"Step {open.Version + 1} was refused: {result.Refusal}."));
            }

            return steps;
        }

        public async Task<long> InsertAdminAsync()
        {
            await using var insert = Db.Admin.CreateCommand(
                """
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
                VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForGameTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
                RETURNING id
                """);
            return (long)(await insert.ExecuteScalarAsync(Ct))!;
        }

        public async ValueTask DisposeAsync()
        {
            await Backoffice.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
