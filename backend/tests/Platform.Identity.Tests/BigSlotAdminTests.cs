using System.Globalization;
using System.Security.Cryptography;
using System.Net;
using System.Text.Json;
using Games.Slots;
using Games.Slots.Avenger;
using Games.Slots.HaiTac;
using Games.Slots.MiniPoker;
using Games.Slots.ThanTai.Classic;
using Games.Slots.ThuyCung;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Identity.Tests;

/// <summary>
/// The big slots on the admin panel's slot page (SlotAdmin over V222; docs/THIET-KE-SLOT-LON.md §9, Q13), connected as
/// backoffice_app: a game's X2 lose lever - within its range, refused where there is no X2 or while public sign-up is open, every
/// path audited, obeyed by the next pick; no bot is ever switched on for a big slot; and the watch and the board, which count a
/// free spin as nothing out of the wallet, a bonus round as paid, and an X2 gamble as a round of its own.
/// </summary>
public sealed class BigSlotAdminTests(PostgresFixture fixture)
{
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");

    /// <summary>Thủy Cung's three bottles on line 0, the page's preset: ×1 and a treasure round.</summary>
    private static readonly short[] TcBottles = [2, 3, 4, 2, 3, 0, 0, 0, 4, 2, 2, 3, 4, 2, 3];

    /// <summary>Avenger's four gauntlets, the page's preset "4 Bonus": the six stones at rate ×1, nothing on a line.</summary>
    private static readonly short[] AvGauntlets = [13, 7, 8, 6, 7, 6, 7, 13, 6, 7, 6, 13, 8, 6, 13];

    /// <summary>Captain Marvel on one cell of reel 2: half a wild reel, a grid Avenger never shows (AV2).</summary>
    private static readonly short[] AvHalfWild = [6, 0, 8, 6, 7, 6, 7, 8, 6, 7, 6, 7, 8, 6, 7];

    /// <summary>A Jackpot on reel 2, where only Captain Marvel and the common symbols lie.</summary>
    private static readonly short[] AvJackpotOnReelTwo = [6, 2, 8, 6, 7, 6, 7, 8, 6, 7, 6, 7, 8, 6, 7];

    /// <summary>Hải Tặc's preset "5 Free" (sbs, bottom row first): a chain of 8 at ×2; nothing on a line.</summary>
    private static readonly short[] HtFiveFree = [9, 6, 9, 6, 9, 6, 8, 7, 8, 6, 9, 6, 7, 6, 9];

    /// <summary>A Wild on the middle row of reel 3 alone: half a wild reel, a grid Hải Tặc never shows (HT3).</summary>
    private static readonly short[] HtHalfWild = [7, 6, 7, 6, 7, 6, 8, 0, 8, 6, 7, 6, 7, 6, 7];

    /// <summary>A Wild on reel 1, whole: reel 1 holds no Wild.</summary>
    private static readonly short[] HtWildOnReelOne = [0, 6, 7, 6, 7, 0, 8, 7, 8, 6, 0, 6, 7, 6, 7];

    /// <summary>A free spin as laid (codes 0 Wild · 4 book · 6 coin · 7 pouch): Wilds on reels 2 and 3, four coins on every line.</summary>
    private static readonly short[] HtFreeTwoWilds = [6, 7, 4, 6, 7, 6, 0, 0, 6, 7, 6, 7, 4, 6, 7];

    private static readonly int[] AllLines = [.. Enumerable.Range(0, 25)];
    private static readonly int[] TenLines = [.. Enumerable.Range(0, 10)];
    private static readonly short[] Aces = [7, 6, 8, 8, 8, 5, 5, 5, 5, 5, 7, 6, 8, 8, 8];
    private static readonly short[] Scatters = [7, 6, 8, 9, 8, 7, 6, 8, 8, 8, 7, 6, 9, 8, 9];
    private static readonly short[] Cats = [7, 6, 8, 10, 8, 7, 6, 8, 8, 8, 7, 6, 10, 8, 10];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_x2_lever_is_set_within_its_range_audited_and_refused_without_x2_or_with_sign_up_open()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();

        Assert.Equal(SlotOrderResult.Refused, await h.Admin.SetGambleLoseAsync(ThanTaiClassicMachine.Gid, 10_001, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.SetGambleLoseAsync(ThanTaiClassicMachine.Gid, -1, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.SetGambleLoseAsync(MiniPokerMachine.Gid, 5_000, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetGambleLoseAsync(ThanTaiClassicMachine.Gid, 2_500, actor, "smokeadmin", Ip, Ct));

        Assert.Equal(2_500, await h.Db.ScalarAsync<int>($"SELECT gamble_lose_bp FROM game.slot_lever WHERE game_id = {ThanTaiClassicMachine.Gid}"));
        Assert.Equal(0, await h.Db.ScalarAsync<int>($"SELECT auto_lose_bp FROM game.slot_lever WHERE game_id = {ThanTaiClassicMachine.Gid}"));
        Assert.Equal("slot.gamblelose.set game:204", await h.Db.ScalarAsync<string>("SELECT string_agg(action || ' ' || target, ' | ' ORDER BY id) FROM audit.event WHERE action LIKE 'slot.%'"));
        using var board = JsonDocument.Parse(await h.Admin.BoardAsync(ThanTaiClassicMachine.Gid, new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 5), Ct));
        Assert.Equal(2_500, board.RootElement.GetProperty("gambleLoseBp").GetInt32());

        // The setter is result_setter's, a definer the backoffice runs and no runtime role.
        Assert.Equal(
            "result_setter:definer",
            await h.Db.ScalarAsync<string>(
                """
                SELECT r.rolname || ':' || CASE WHEN p.prosecdef THEN 'definer' ELSE 'invoker' END
                  FROM pg_proc AS p JOIN pg_roles AS r ON r.oid = p.proowner
                 WHERE p.pronamespace = 'game'::regnamespace AND p.proname = 'admin_set_slot_gamble_lose'
                """));
        Assert.False(await h.Db.ScalarAsync<bool>(
            "SELECT has_function_privilege('platform_app', 'game.admin_set_slot_gamble_lose(smallint, integer, text)', 'EXECUTE')"));

        await using var open = await Harness.CreateAsync(fixture, signUpOpen: true);
        var other = await open.InsertAdminAsync();
        Assert.Equal(SlotOrderResult.Disabled, await open.Admin.SetGambleLoseAsync(ThanTaiClassicMachine.Gid, 5_000, other, "smokeadmin", Ip, Ct));
        Assert.Equal(0L, await open.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_lever"));
        Assert.Equal("slot.gamblelose.refused game:204", await open.Db.ScalarAsync<string>("SELECT string_agg(action || ' ' || target, ' | ' ORDER BY id) FROM audit.event WHERE action LIKE 'slot.%'"));
    }

    /// <summary>
    /// A slot's virtual jackpot history and top (docs/THIET-KE-SLOT-LON.md §19, VH3): on from V350 for every slot game; off and on
    /// again by a superadmin, audited, the board telling it as virtualOn; turning it on refused while public sign-up is open, as a
    /// lever; its setter result_setter's, its read admin_board_reader's, neither the runtime role's.
    /// </summary>
    [Fact]
    public async Task A_slot_s_virtual_board_switches_off_and_on_and_its_board_says_so()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var day = new DateOnly(2026, 11, 8);
        Assert.Equal(7L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_virtual_board WHERE enabled"));

        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetVirtualBoardAsync(ThanTaiClassicMachine.Gid, false, actor, "smokeadmin", Ip, Ct));
        using (var board = JsonDocument.Parse(await h.Admin.BoardAsync(ThanTaiClassicMachine.Gid, day, day, Ct)))
        {
            Assert.False(board.RootElement.GetProperty("virtualOn").GetBoolean());
            Assert.True(board.RootElement.TryGetProperty("pools", out _));
        }

        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetVirtualBoardAsync(ThanTaiClassicMachine.Gid, true, actor, "smokeadmin", Ip, Ct));
        using (var board = JsonDocument.Parse(await h.Admin.BoardAsync(ThanTaiClassicMachine.Gid, day, day, Ct)))
        {
            Assert.True(board.RootElement.GetProperty("virtualOn").GetBoolean());
        }

        Assert.Equal("admin:smokeadmin", await h.Db.ScalarAsync<string>($"SELECT changed_by FROM game.slot_virtual_board WHERE game_id = {ThanTaiClassicMachine.Gid}"));
        Assert.Equal(
            "slot.virtual.set game:204 | slot.virtual.set game:204",
            await h.Db.ScalarAsync<string>("SELECT string_agg(action || ' ' || target, ' | ' ORDER BY id) FROM audit.event WHERE action LIKE 'slot.virtual.%'"));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.SetVirtualBoardAsync(1, true, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(
            "admin_set_slot_virtual_board result_setter | admin_slot_virtual_board admin_board_reader",
            await h.Db.ScalarAsync<string>(
                """
                SELECT string_agg(p.proname || ' ' || r.rolname, ' | ' ORDER BY p.proname)
                  FROM pg_proc AS p JOIN pg_roles AS r ON r.oid = p.proowner
                 WHERE p.pronamespace = 'game'::regnamespace AND p.proname IN ('admin_set_slot_virtual_board', 'admin_slot_virtual_board')
                """));
        Assert.False(await h.Db.ScalarAsync<bool>(
            "SELECT has_function_privilege('platform_app', 'game.admin_set_slot_virtual_board(smallint, boolean, text)', 'EXECUTE')"));

        await using var open = await Harness.CreateAsync(fixture, signUpOpen: true);
        var other = await open.InsertAdminAsync();
        Assert.Equal(SlotOrderResult.Ok, await open.Admin.SetVirtualBoardAsync(ThanTaiClassicMachine.Gid, false, other, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Disabled, await open.Admin.SetVirtualBoardAsync(ThanTaiClassicMachine.Gid, true, other, "smokeadmin", Ip, Ct));
        Assert.False(await open.Db.ScalarAsync<bool>($"SELECT enabled FROM game.slot_virtual_board WHERE game_id = {ThanTaiClassicMachine.Gid}"));
    }

    [Fact]
    public async Task A_big_slot_s_bots_switch_on_and_off_as_a_mini_slot_s()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();

        // Since the second batch (docs/THIET-KE-SLOT-LON.md §19, BS4) the bots spin a big slot too.
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetBotsAsync(ThanTaiClassicMachine.Gid, true, actor, "smokeadmin", Ip, Ct));
        Assert.True(await h.Db.ScalarAsync<bool>($"SELECT enabled FROM game.slot_bots WHERE game_id = {ThanTaiClassicMachine.Gid}"));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetBotsAsync(ThanTaiClassicMachine.Gid, false, actor, "smokeadmin", Ip, Ct));
        Assert.False(await h.Db.ScalarAsync<bool>($"SELECT enabled FROM game.slot_bots WHERE game_id = {ThanTaiClassicMachine.Gid}"));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetBotsAsync(MiniPokerMachine.Gid, true, actor, "smokeadmin", Ip, Ct));
    }

    [Fact]
    public async Task The_watch_and_the_board_count_free_spins_bonus_rounds_and_gambles_as_the_money_moved()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var a = await h.PlayerAsync();

        // A win gambled once and stopped; three scatters on ten lines; then two of the free spins: three cats, and a win whose pick
        // the lever loses.
        var aces = await h.SpinAsync(a, Aces, AllLines);
        Assert.Equal(29_700L, await h.GambleOnceAndStopAsync(a));
        var scatters = await h.SpinAsync(a, Scatters, TenLines);
        var free = await h.SpinAsync(a, Cats, AllLines);
        Assert.True(free is { Free: true, BonusWon: > 0 });
        var bonus = free.BonusWon;
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetGambleLoseAsync(ThanTaiClassicMachine.Gid, 10_000, actor, "smokeadmin", Ip, Ct));
        var lostWin = await h.SpinAsync(a, Aces, AllLines);
        Assert.False(await h.GambleOnceAsync(a));

        // Noon in Vietnam, every row a minute before it: one business day, whatever the clock of the run.
        var now = Vietnam(2026, 11, 5, 12, 0, 0);
        await h.MovedToAsync(a, now.AddMinutes(-1));

        using var watch = JsonDocument.Parse(await h.Admin.WatchAsync(ThanTaiClassicMachine.Gid, now, new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 5), Ct));
        var root = watch.RootElement;

        // What left the wallet: a paid spin of 25 lines, one of ten, two wins gambled; what came back: the lines, the bonus round,
        // the stopped gamble. The free spins bet nothing.
        const long Bet = 2_500 + 1_000 + 15_000 + 15_000;
        var paid = 15_000 + bonus + 15_000 + 29_700;
        var player = Assert.Single(root.GetProperty("live").GetProperty("players").EnumerateArray());
        Assert.Equal(ThanTaiClassicMachine.Gid, player.GetProperty("gameId").GetInt16());
        Assert.Equal(4, player.GetProperty("spins").GetInt32());
        Assert.Equal(2, player.GetProperty("gambles").GetInt32());
        Assert.Equal(Bet, player.GetProperty("bet").GetInt64());
        Assert.Equal(paid, player.GetProperty("paid").GetInt64());
        Assert.Equal(paid - Bet, player.GetProperty("net").GetInt64());
        var recent = player.GetProperty("recent").EnumerateArray().ToDictionary(s => s.GetProperty("id").GetInt64());
        Assert.Equal([lostWin.SpinId, free.SpinId, scatters.SpinId, aces.SpinId], recent.Keys);
        Assert.True(recent[free.SpinId].GetProperty("free").GetBoolean());
        Assert.True(recent[lostWin.SpinId].GetProperty("free").GetBoolean());
        Assert.False(recent[aces.SpinId].GetProperty("free").GetBoolean());
        Assert.Equal(0, recent[free.SpinId].GetProperty("bet").GetInt64());
        Assert.Equal(bonus, recent[free.SpinId].GetProperty("bonusWon").GetInt64());
        Assert.Equal(3, recent[scatters.SpinId].GetProperty("freeSpinsWon").GetInt32());
        Assert.Equal("""{"base":15000,"picks":1,"credit":29700,"status":3}""", Compact(recent[aces.SpinId].GetProperty("gamble")));
        Assert.Equal("""{"base":15000,"picks":1,"credit":0,"status":4}""", Compact(recent[lostWin.SpinId].GetProperty("gamble")));
        Assert.Equal(JsonValueKind.Null, recent[scatters.SpinId].GetProperty("gamble").ValueKind);

        // The day's rounds: four spins and two gambles; the house kept what the player lost over both.
        var today = root.GetProperty("todayByGame").EnumerateArray().Single(g => g.GetProperty("gameId").GetInt16() == ThanTaiClassicMachine.Gid);
        Assert.Equal(6, today.GetProperty("spins").GetInt32());
        Assert.Equal(Bet, today.GetProperty("bet").GetInt64());
        Assert.Equal(paid, today.GetProperty("paid").GetInt64());
        Assert.Equal(Bet - paid, today.GetProperty("houseNet").GetInt64());
        var period = root.GetProperty("period").GetProperty("totals");
        Assert.Equal(Bet - paid, period.GetProperty("houseNet").GetInt64());

        // The tile: the free spin left, no gamble playing, the lever as set.
        var tile = root.GetProperty("games").EnumerateArray().Single(g => g.GetProperty("gameId").GetInt16() == ThanTaiClassicMachine.Gid);
        Assert.Equal(1, tile.GetProperty("freeSpinsHeld").GetInt32());
        Assert.Equal(0, tile.GetProperty("gamblesPlaying").GetInt32());
        Assert.Equal(10_000, tile.GetProperty("gambleLoseBp").GetInt32());
        Assert.False(tile.GetProperty("botsOn").GetBoolean());

        // The board: the spins by source, free spins and bonus rounds apart; the gambles, the lever's pick among them.
        using var board = JsonDocument.Parse(await h.Admin.BoardAsync(ThanTaiClassicMachine.Gid, new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 5), Ct));
        var forced = Assert.Single(board.RootElement.GetProperty("bySource").EnumerateArray());
        Assert.Equal(2, forced.GetProperty("source").GetInt32());
        Assert.Equal(4, forced.GetProperty("spins").GetInt32());
        Assert.Equal(3_500, forced.GetProperty("bet").GetInt64());
        Assert.Equal(30_000, forced.GetProperty("won").GetInt64());
        Assert.Equal(2, forced.GetProperty("freeSpins").GetInt32());
        Assert.Equal(3, forced.GetProperty("freeSpinsWon").GetInt32());
        Assert.Equal(1, forced.GetProperty("bonusRounds").GetInt32());
        Assert.Equal(bonus, forced.GetProperty("bonusWon").GetInt64());
        Assert.Equal(
            """{"lost":1,"gambled":30000,"playing":0,"started":2,"steered":1,"paidBack":29700,"collected":1}""",
            Compact(board.RootElement.GetProperty("gambles")));
        Assert.Equal(4, board.RootElement.GetProperty("recent").GetArrayLength());
    }

    [Fact]
    public async Task Thuy_cung_takes_an_operators_order_and_counts_its_treasure_round_but_has_no_x2_and_no_bot()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        await new GameSwitchStore(h.Db.App).SetAsync(ThuyCungMachine.Gid, open: true, "the tests", null, Ct);
        var actor = await h.InsertAdminAsync();
        var a = await h.PlayerAsync();

        // No X2 lever for it (TC10): refused, nothing written. Its bots since the second batch (§19, BS4).
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.SetGambleLoseAsync(ThuyCungMachine.Gid, 2_500, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(0L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_lever"));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetBotsAsync(ThuyCungMachine.Gid, true, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetBotsAsync(ThuyCungMachine.Gid, false, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(1L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_bots WHERE NOT enabled"));

        // The page's preset "3 Bonus hàng giữa": the operator's order, laid by the player's next spin. A symbol the game cannot show
        // is refused.
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(ThuyCungMachine.Gid, a.Username, [.. Enumerable.Repeat((short)7, 15)], actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(ThuyCungMachine.Gid, a.Username, TcBottles, actor, "smokeadmin", Ip, Ct));
        var treasure = await h.SpinGameAsync(a, ThuyCungMachine.Gid, [.. Enumerable.Range(0, 20)]);
        Assert.Equal(TcBottles, treasure.Symbols);
        Assert.True(treasure.BonusWon > 0);

        var now = Vietnam(2026, 11, 5, 12, 0, 0);
        await h.MovedToAsync(a, now.AddMinutes(-1));
        var day = new DateOnly(2026, 11, 5);
        using var watch = JsonDocument.Parse(await h.Admin.WatchAsync(ThuyCungMachine.Gid, now, day, day, Ct));
        var player = Assert.Single(watch.RootElement.GetProperty("live").GetProperty("players").EnumerateArray());
        Assert.Equal(ThuyCungMachine.Gid, player.GetProperty("gameId").GetInt16());
        Assert.Equal((1, 2_000L, 100 + treasure.BonusWon), (player.GetProperty("spins").GetInt32(), player.GetProperty("bet").GetInt64(), player.GetProperty("paid").GetInt64()));
        var spin = Assert.Single(player.GetProperty("recent").EnumerateArray());
        Assert.Equal(treasure.BonusWon, spin.GetProperty("bonusWon").GetInt64());
        var tile = watch.RootElement.GetProperty("games").EnumerateArray().Single(g => g.GetProperty("gameId").GetInt16() == ThuyCungMachine.Gid);
        Assert.Equal((0, 0, 0, false), (tile.GetProperty("freeSpinsHeld").GetInt32(), tile.GetProperty("gamblesPlaying").GetInt32(), tile.GetProperty("gambleLoseBp").GetInt32(), tile.GetProperty("botsOn").GetBoolean()));

        // The board: the forced spin and its treasure round, its pools, its order applied; no gamble.
        using var board = JsonDocument.Parse(await h.Admin.BoardAsync(ThuyCungMachine.Gid, day, day, Ct));
        var forced = Assert.Single(board.RootElement.GetProperty("bySource").EnumerateArray());
        Assert.Equal((2, 1, 1, treasure.BonusWon), (forced.GetProperty("source").GetInt32(), forced.GetProperty("spins").GetInt32(), forced.GetProperty("bonusRounds").GetInt32(), forced.GetProperty("bonusWon").GetInt64()));
        Assert.Equal(3, board.RootElement.GetProperty("pools").GetArrayLength());
        Assert.Equal(0, board.RootElement.GetProperty("gambles").GetProperty("started").GetInt32());
        Assert.Equal("slot.order.set game:205", await h.Db.ScalarAsync<string>("SELECT string_agg(action || ' ' || target, ' | ' ORDER BY id) FROM audit.event WHERE action = 'slot.order.set'"));
    }

    [Fact]
    public async Task Avenger_takes_an_operators_order_but_never_half_a_wild_reel_and_counts_its_stones_with_no_x2_and_no_bot()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        await new GameSwitchStore(h.Db.App).SetAsync(AvengerMachine.Gid, open: true, "the tests", null, Ct);
        var actor = await h.InsertAdminAsync();
        var a = await h.PlayerAsync();

        // No X2 lever for it (AV12): refused, nothing written. Its bots since the second batch (§19, BS4).
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.SetGambleLoseAsync(AvengerMachine.Gid, 2_500, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(0L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_lever"));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetBotsAsync(AvengerMachine.Gid, true, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetBotsAsync(AvengerMachine.Gid, false, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(1L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_bots WHERE NOT enabled"));

        // A grid the game cannot show is refused, nothing written: half a wild reel, a Jackpot on reel 2 (AV2, AV14).
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(AvengerMachine.Gid, a.Username, AvHalfWild, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(AvengerMachine.Gid, a.Username, AvJackpotOnReelTwo, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(0L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_force"));

        // The page's preset "4 Bonus": the operator's order, laid by the player's next spin, the six stones opened.
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(AvengerMachine.Gid, a.Username, AvGauntlets, actor, "smokeadmin", Ip, Ct));
        var stones = await h.SpinGameAsync(a, AvengerMachine.Gid, [.. Enumerable.Range(0, AvengerMachine.LineCount)]);
        Assert.Equal(AvGauntlets, stones.Symbols);
        Assert.Equal(1, stones.Bonus!.Multiplier);
        Assert.True(stones.BonusWon > 0);

        var now = Vietnam(2026, 11, 6, 12, 0, 0);
        await h.MovedToAsync(a, now.AddMinutes(-1));
        var day = new DateOnly(2026, 11, 6);
        using var watch = JsonDocument.Parse(await h.Admin.WatchAsync(AvengerMachine.Gid, now, day, day, Ct));
        var player = Assert.Single(watch.RootElement.GetProperty("live").GetProperty("players").EnumerateArray());
        Assert.Equal(AvengerMachine.Gid, player.GetProperty("gameId").GetInt16());
        Assert.Equal((1, 2_000L, stones.BonusWon), (player.GetProperty("spins").GetInt32(), player.GetProperty("bet").GetInt64(), player.GetProperty("paid").GetInt64()));
        var spin = Assert.Single(player.GetProperty("recent").EnumerateArray());
        Assert.Equal(stones.BonusWon, spin.GetProperty("bonusWon").GetInt64());
        var tile = watch.RootElement.GetProperty("games").EnumerateArray().Single(g => g.GetProperty("gameId").GetInt16() == AvengerMachine.Gid);
        Assert.Equal((0, 0, 0, false), (tile.GetProperty("freeSpinsHeld").GetInt32(), tile.GetProperty("gamblesPlaying").GetInt32(), tile.GetProperty("gambleLoseBp").GetInt32(), tile.GetProperty("botsOn").GetBoolean()));

        // The board: the forced spin and its stones, its three pools, its order applied; no gamble. Only the order taken is audited.
        using var board = JsonDocument.Parse(await h.Admin.BoardAsync(AvengerMachine.Gid, day, day, Ct));
        var forced = Assert.Single(board.RootElement.GetProperty("bySource").EnumerateArray());
        Assert.Equal((2, 1, 1, stones.BonusWon), (forced.GetProperty("source").GetInt32(), forced.GetProperty("spins").GetInt32(), forced.GetProperty("bonusRounds").GetInt32(), forced.GetProperty("bonusWon").GetInt64()));
        Assert.Equal(3, board.RootElement.GetProperty("pools").GetArrayLength());
        Assert.Equal(0, board.RootElement.GetProperty("gambles").GetProperty("started").GetInt32());
        Assert.Equal("slot.order.set game:218", await h.Db.ScalarAsync<string>("SELECT string_agg(action || ' ' || target, ' | ' ORDER BY id) FROM audit.event WHERE action = 'slot.order.set'"));
    }

    [Fact]
    public async Task Hai_tac_takes_its_x2_lever_and_an_order_for_a_paid_spin_never_half_a_wild_reel_and_counts_its_chains()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        await new GameSwitchStore(h.Db.App).SetAsync(HaiTacMachine.Gid, open: true, "the tests", null, Ct);
        var actor = await h.InsertAdminAsync();
        var a = await h.PlayerAsync();
        int[] lines = [.. Enumerable.Range(0, HaiTacMachine.LineCount)];

        // X2's lose lever, as Thần Tài's (HT10, HT14); its bots since the second batch (§19, BS4).
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetGambleLoseAsync(HaiTacMachine.Gid, 2_500, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetBotsAsync(HaiTacMachine.Gid, true, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetBotsAsync(HaiTacMachine.Gid, false, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(1L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_bots WHERE NOT enabled"));

        // A grid the game cannot show is refused, nothing written: half a wild reel, a Wild on reel 1 (HT3, HT14).
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(HaiTacMachine.Gid, a.Username, HtHalfWild, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(HaiTacMachine.Gid, a.Username, HtWildOnReelOne, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(0L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_force"));

        // The page's preset "5 Free": the player's next paid spin opens a chain at ×2; its free spin takes no order and is drawn as laid.
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(HaiTacMachine.Gid, a.Username, HtFiveFree, actor, "smokeadmin", Ip, Ct));
        var opened = await h.SpinGameAsync(a, HaiTacMachine.Gid, lines, stake: 1_000);
        Assert.Equal(HtFiveFree, opened.Symbols);
        Assert.Equal(HaiTacMachine.ChainSpins, opened.FreeSpinsWon);
        var free = await h.FreeSpinAsync(a, HaiTacMachine.Gid, lines, 1_000, HtFreeTwoWilds);
        Assert.True(free is { Free: true, Paid: 4_000_000 });

        var now = Vietnam(2026, 11, 7, 12, 0, 0);
        await h.MovedToAsync(a, now.AddMinutes(-1));
        var day = new DateOnly(2026, 11, 7);
        using var board = JsonDocument.Parse(await h.Admin.BoardAsync(HaiTacMachine.Gid, day, day, Ct));
        var root = board.RootElement;
        Assert.Equal(2_500, root.GetProperty("gambleLoseBp").GetInt32());
        Assert.Equal(3, root.GetProperty("pools").GetArrayLength());

        // The chain: started in the day at ×2, eight free spins won, one spun, what it paid; the recent line says its multiplier.
        var rows = root.GetProperty("bySource").EnumerateArray().ToList();
        long Sum(string field) => rows.Sum(row => row.GetProperty(field).GetInt64());
        Assert.Equal((1L, 1L, 8L, 1L, 4_000_000L), (Sum("chainsStarted"), Sum("chainsDoubled"), Sum("freeSpinsWon"), Sum("freeSpins"), Sum("freeWon")));
        var recent = root.GetProperty("recent").EnumerateArray().First();
        Assert.Equal((free.SpinId, true, 2), (recent.GetProperty("id").GetInt64(), recent.GetProperty("free").GetBoolean(), recent.GetProperty("multiplier").GetInt32()));
        Assert.Equal(
            "slot.gamblelose.set game:217 | slot.order.set game:217",
            await h.Db.ScalarAsync<string>("SELECT string_agg(action || ' ' || target, ' | ' ORDER BY id) FROM audit.event WHERE action IN ('slot.order.set', 'slot.gamblelose.set')"));
    }

    /// <summary>A jsonb object as compact text, its keys in jsonb's order (shorter first): PostgreSQL's own text has spaces.</summary>
    private static string Compact(JsonElement element) => JsonSerializer.Serialize(element);

    private static DateTimeOffset Vietnam(int year, int month, int day, int hour, int minute, int second) =>
        new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.FromHours(7)).ToUniversalTime();

    private sealed record Player(string Username, TestPlayer Test);

    private sealed class Harness : IAsyncDisposable
    {
        private Harness(TestDatabase db, bool signUpOpen)
        {
            Db = db;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = signUpOpen ? "true" : "false" })
                .Build();
            Admin = new SlotAdmin(Backoffice, configuration);
            Store = new SlotSpinStore(db.App, db.Ledger, TimeProvider.System, Draws, configuration);
            Gambles = new SlotGambleStore(db.App, db.Ledger, TimeProvider.System, new Wins(), configuration, TimeSpan.Zero);
            Players = new TaiXiuWorld(db);
        }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public SlotAdmin Admin { get; }

        private SlotSpinStore Store { get; }

        /// <summary>The store's draws: grids laid for a free spin of a chain, which takes no order; the system's otherwise.</summary>
        private LaidThenDrawn Draws { get; } = new();

        private SlotGambleStore Gambles { get; }

        private TaiXiuWorld Players { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture, bool signUpOpen)
        {
            var harness = new Harness(await fixture.CreateDatabaseAsync(), signUpOpen);
            await new GameSwitchStore(harness.Db.App).SetAsync(ThanTaiClassicMachine.Gid, open: true, "the tests", null, Ct);
            return harness;
        }

        public async Task<Player> PlayerAsync()
        {
            var player = await Players.PlayerAsync(10_000_000, Ct);
            return new Player(await Db.ScalarAsync<string>($"SELECT username FROM identity.player WHERE id = {player.Id}"), player);
        }

        /// <summary>A spin of stake 100 laid as an operator orders it.</summary>
        public async Task<SlotSpinTaken> SpinAsync(Player player, short[] symbols, int[] lines)
        {
            await using (var order = Db.Admin.CreateCommand("INSERT INTO game.slot_force (game_id, player_id, symbols, created_by) VALUES ($1, $2, $3, 'the tests')"))
            {
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Smallint, Value = ThanTaiClassicMachine.Gid });
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint, Value = player.Test.Id });
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Smallint, Value = symbols });
                await order.ExecuteNonQueryAsync(Ct);
            }

            var spin = new SlotSpinOrder(await Store.NextSpinIdAsync(Ct), Guid.NewGuid(), ThanTaiClassicMachine.Gid, player.Test.Id, player.Test.LoginId, 100, lines);
            return (await Store.SpinAsync(spin, Ct)).Taken!;
        }

        /// <summary>A spin of a game as the store spins it, at stake 100 unless said: an order an operator set waits for it.</summary>
        public async Task<SlotSpinTaken> SpinGameAsync(Player player, short game, int[] lines, long stake = 100)
        {
            var spin = new SlotSpinOrder(await Store.NextSpinIdAsync(Ct), Guid.NewGuid(), game, player.Test.Id, player.Test.LoginId, stake, lines);
            return (await Store.SpinAsync(spin, Ct)).Taken!;
        }

        /// <summary>A free spin of a chain, drawn as laid cell by cell from the chain's own reels.</summary>
        public async Task<SlotSpinTaken> FreeSpinAsync(Player player, short game, int[] lines, long stake, short[] laid)
        {
            Draws.Lay(HaiTacMachine.FreeReels, laid);
            return await SpinGameAsync(player, game, lines, stake);
        }

        /// <summary>One pick of the latest spin's win: whether it won.</summary>
        public async Task<bool> GambleOnceAsync(Player player) =>
            (await Gambles.PickAsync(new SlotGambleOrder(await Gambles.NextGambleIdAsync(Ct), player.Test.Id, player.Test.LoginId, ThanTaiClassicMachine.Gid), Ct)).Picked!.Won;

        /// <summary>One pick, won, then a stop: what the stop paid.</summary>
        public async Task<long?> GambleOnceAndStopAsync(Player player)
        {
            Assert.True(await GambleOnceAsync(player));
            return await Gambles.CollectAsync(player.Test.Id, ThanTaiClassicMachine.Gid, SlotGambleCollector.Player, Ct);
        }

        /// <summary>Moves a player's spins and gambles to a moment of the test's choosing, as the OWNER with the triggers off.</summary>
        public async Task MovedToAsync(Player player, DateTimeOffset at)
        {
            var moment = string.Create(CultureInfo.InvariantCulture, $"'{at.UtcDateTime:yyyy-MM-ddTHH:mm:ss}Z'");
            await using var connection = await Db.Admin.OpenConnectionAsync(Ct);
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            foreach (var statement in new[]
            {
                "SET LOCAL session_replication_role = replica",
                $"UPDATE game.slot_spin SET created_at = {moment} WHERE player_id = {player.Test.Id}",
                $"UPDATE game.slot_gamble SET created_at = {moment}, last_step_at = {moment}, ended_at = CASE WHEN ended_at IS NULL THEN NULL ELSE {moment}::timestamptz END WHERE player_id = {player.Test.Id}",
            })
            {
                await using var command = new NpgsqlCommand(statement, connection, transaction);
                await command.ExecuteNonQueryAsync(Ct);
            }

            await transaction.CommitAsync(Ct);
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

        /// <summary>Every pick a win, unless a lever loses it.</summary>
        private sealed class Wins : IRandomSource
        {
            public int NextBelow(int exclusiveMax) => 0;
        }

        /// <summary>The draws of laid grids, cell by cell as LineGrid.Draw takes them; every other draw the system's own.</summary>
        private sealed class LaidThenDrawn : IRandomSource
        {
            private readonly Queue<int> _laid = new();

            public void Lay(IReadOnlyList<WeightedSymbols> reels, short[] grid)
            {
                for (var at = 0; at < grid.Length; at++)
                {
                    var index = 0;
                    foreach (var (symbol, weight) in reels[at % 5].Weights)
                    {
                        if (symbol == grid[at])
                        {
                            break;
                        }

                        index += weight;
                    }

                    _laid.Enqueue(index);
                }
            }

            public int NextBelow(int exclusiveMax) => _laid.TryDequeue(out var draw) ? draw : RandomNumberGenerator.GetInt32(exclusiveMax);
        }
    }
}
