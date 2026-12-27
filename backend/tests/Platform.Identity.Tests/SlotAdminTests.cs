using System.Globalization;
using System.Net;
using System.Text.Json;
using Games.Slots;
using Games.Slots.MiniPoker;
using Games.Slots.Witcher;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin panel's mini slot page (SlotAdmin over V172; docs/THIET-KE-MINI-SLOT.md §8), connected as backoffice_app: an order for a
/// player's next spin — applied by exactly one spin of that game and that player, replaced by a new one, cancelled, refused for
/// symbols the game cannot show, refused while public sign-up is open —, a game's auto-lose, every path audited; the role writes
/// neither table past its functions; and the board, which keeps a forced spin apart from the game's own.
/// </summary>
public sealed class SlotAdminTests(PostgresFixture fixture)
{
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");
    private static readonly short[] Queens = [44, 45, 28, 22, 9];
    private static readonly int[] OneLine = [0];

    /// <summary>
    /// The games with a pool, as the watch lists them: Mini Poker, Sunwin's six big and mini slots V732 took the switches of (their
    /// pools stay until step 4), Mèo Tài Lộc, Tây Du Ký, The Witcher, Kim Cương AnyTwo and Thần Tài WildPops.
    /// </summary>
    private static readonly short[] WithPools =
    [
        MiniPokerMachine.Gid, 202, 204, 205, 217, 218, 219, SlotMachines.MeoTaiLocGid, SlotMachines.TayDuKyGid, WitcherGame.Gid,
        SlotMachines.KimCuongAnyTwoGid, SlotMachines.ThanTaiWildPopsGid,
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_order_is_applied_by_one_spin_replaced_by_a_new_one_and_cancelled_each_audited()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();

        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(MiniPokerMachine.Gid, player.Username, Queens, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(MiniPokerMachine.Gid, player.Username, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal("1:3 2:1", await h.Db.ScalarAsync<string>("SELECT string_agg(row_number || ':' || status, ' ') FROM (SELECT status, row_number() OVER (ORDER BY id) FROM game.slot_force) AS x"));

        var taken = (await h.SpinAsync(player, MiniPokerMachine.Gid)).Taken!;
        Assert.True(taken.Jackpot);
        Assert.Equal((short)2, await h.Db.ScalarAsync<short>($"SELECT status FROM game.slot_force WHERE applied_spin_id = {taken.SpinId}"));

        // Spent: the next spin is the game's own.
        var next = (await h.SpinAsync(player, MiniPokerMachine.Gid)).Taken!;
        Assert.Equal((short)1, await h.Db.ScalarAsync<short>($"SELECT outcome_from FROM game.slot_spin WHERE id = {next.SpinId}"));

        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(MiniPokerMachine.Gid, player.Username, Queens, actor, "smokeadmin", Ip, Ct));
        Assert.True(await h.Admin.CancelOrderAsync(MiniPokerMachine.Gid, player.Username, actor, Ip, Ct));
        Assert.False(await h.Admin.CancelOrderAsync(MiniPokerMachine.Gid, player.Username, actor, Ip, Ct));
        Assert.Equal(
            "slot.order.set game:199 | slot.order.set game:199 | slot.order.set game:199 | slot.order.cancel game:199",
            await h.Db.ScalarAsync<string>("SELECT string_agg(action || ' ' || target, ' | ' ORDER BY id) FROM audit.event WHERE action LIKE 'slot.%'"));
    }

    [Fact]
    public async Task Symbols_a_game_cannot_show_a_player_that_is_not_there_and_an_open_sign_up_are_refused()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();

        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(MiniPokerMachine.Gid, player.Username, [0, 0, 1, 2, 3], actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(SlotMachines.KimCuongAnyTwoGid, player.Username, Queens, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(999, player.Username, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.NoSuchPlayer, await h.Admin.OrderAsync(MiniPokerMachine.Gid, "nobody", null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(0L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_force"));

        await using var open = await Harness.CreateAsync(fixture, signUpOpen: true);
        var other = await open.InsertAdminAsync();
        var theirs = await open.PlayerAsync();
        Assert.Equal(SlotOrderResult.Disabled, await open.Admin.OrderAsync(MiniPokerMachine.Gid, theirs.Username, null, other, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Disabled, await open.Admin.SetAutoLoseAsync(MiniPokerMachine.Gid, 5_000, other, "smokeadmin", Ip, Ct));
        Assert.Equal(0L, await open.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_force"));
        Assert.Equal(0L, await open.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_lever"));
    }

    /// <summary>
    /// Kim Cương AnyTwo and Thần Tài WildPops: the auto-lose the page sets for a game's id is the one its spins obey, each by its own.
    /// </summary>
    [Theory]
    [InlineData(SlotMachines.KimCuongAnyTwoGid)]
    [InlineData(SlotMachines.ThanTaiWildPopsGid)]
    public async Task The_auto_lose_is_set_within_its_range_and_a_spin_obeys_it(short game)
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        await h.OpenAsync(game);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();

        Assert.Equal(SlotOrderResult.Refused, await h.Admin.SetAutoLoseAsync(game, 10_001, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetAutoLoseAsync(game, 10_000, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(10_000, await h.Db.ScalarAsync<int>($"SELECT auto_lose_bp FROM game.slot_lever WHERE game_id = {game}"));

        for (var i = 0; i < 10; i++)
        {
            var lost = (await h.SpinAsync(player, game)).Taken!;
            Assert.Equal(game, lost.GameId);
            Assert.Equal(0, lost.Paid);
            Assert.Equal((short)3, await h.Db.ScalarAsync<short>($"SELECT outcome_from FROM game.slot_spin WHERE id = {lost.SpinId}"));
        }

        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetAutoLoseAsync(game, 0, actor, "smokeadmin", Ip, Ct));
        var plain = (await h.SpinAsync(player, game)).Taken!;
        Assert.Equal((short)1, await h.Db.ScalarAsync<short>($"SELECT outcome_from FROM game.slot_spin WHERE id = {plain.SpinId}"));
    }

    [Fact]
    public async Task The_role_writes_no_lever_past_its_functions()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        foreach (var statement in new[]
        {
            "INSERT INTO game.slot_lever (game_id, auto_lose_bp, changed_by) VALUES (199, 1, 'x')",
            "INSERT INTO game.slot_bots (game_id, enabled, changed_by) VALUES (199, true, 'x')",
            "UPDATE game.slot_virtual_board SET enabled = false",
            "INSERT INTO game.slot_force (game_id, player_id, created_by) VALUES (199, 1, 'x')",
            "UPDATE game.slot_force SET status = 2",
            "UPDATE game.slot_spin SET won = 1",
        })
        {
            await using var command = h.Backoffice.CreateCommand(statement);
            var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }
    }

    [Fact]
    public async Task The_board_keeps_a_forced_spin_apart_from_the_games_own_and_shows_the_pools()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();
        await h.Admin.OrderAsync(MiniPokerMachine.Gid, player.Username, null, actor, "smokeadmin", Ip, Ct);
        var pop = (await h.SpinAsync(player, MiniPokerMachine.Gid)).Taken!;
        await h.Admin.OrderAsync(MiniPokerMachine.Gid, player.Username, Queens, actor, "smokeadmin", Ip, Ct);
        await h.SpinAsync(player, MiniPokerMachine.Gid);
        await h.SpinAsync(player, MiniPokerMachine.Gid);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        using var board = JsonDocument.Parse(await h.Admin.BoardAsync(MiniPokerMachine.Gid, today.AddDays(-1), today.AddDays(1), Ct));

        var root = board.RootElement;
        Assert.True(root.GetProperty("open").GetBoolean());
        Assert.Equal(3, root.GetProperty("pools").GetArrayLength());
        var first = root.GetProperty("pools")[0];
        Assert.Equal(100, first.GetProperty("stake").GetInt64());
        Assert.True(first.GetProperty("amount").GetInt64() >= 500_000);
        var sources = root.GetProperty("bySource").EnumerateArray().ToDictionary(row => row.GetProperty("source").GetInt32());
        Assert.Equal(2, sources[2].GetProperty("spins").GetInt64());
        Assert.Equal(1, sources[2].GetProperty("pops").GetInt64());
        Assert.Equal(pop.JackpotWon, sources[2].GetProperty("jackpotWon").GetInt64());
        Assert.Equal(1, sources[1].GetProperty("spins").GetInt64());
        Assert.Equal(3, root.GetProperty("recent").GetArrayLength());
        Assert.Equal(player.Username, root.GetProperty("recent")[0].GetProperty("username").GetString());
        Assert.Equal(2, root.GetProperty("orders").GetArrayLength());
    }

    [Fact]
    public async Task The_bots_are_switched_a_game_at_a_time_audited_and_the_board_keeps_their_spins_apart()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();
        var bot = await h.BotAsync();

        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetBotsAsync(MiniPokerMachine.Gid, true, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.SetBotsAsync(999, true, actor, "smokeadmin", Ip, Ct));
        // A bot never pops: no order is a bot's, its name finds no player (V175).
        Assert.Equal(SlotOrderResult.NoSuchPlayer, await h.Admin.OrderAsync(MiniPokerMachine.Gid, bot.Username, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(0L, await h.Db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_force WHERE player_id = {bot.Test.Id}"));
        Assert.True(await h.Db.ScalarAsync<bool>($"SELECT enabled FROM game.slot_bots WHERE game_id = {MiniPokerMachine.Gid}"));

        // A player's spin, then a bot's with its share of the jackpot.
        await h.SpinAsync(player, MiniPokerMachine.Gid);
        await h.BotSpinAsync(bot, MiniPokerMachine.Gid, contribution: 11);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        using (var board = JsonDocument.Parse(await h.Admin.BoardAsync(MiniPokerMachine.Gid, today.AddDays(-1), today.AddDays(1), Ct)))
        {
            var root = board.RootElement;
            Assert.True(root.GetProperty("botsOn").GetBoolean());
            var first = root.GetProperty("pools")[0];
            Assert.Equal(1 + 11, first.GetProperty("contributed").GetInt64());
            Assert.Equal(0, first.GetProperty("pops").GetInt64());
            var rows = root.GetProperty("bySource").EnumerateArray().ToDictionary(row => row.GetProperty("bot").GetBoolean());
            Assert.Equal(1, rows[false].GetProperty("spins").GetInt64());
            Assert.Equal(1, rows[true].GetProperty("spins").GetInt64());
            Assert.Equal(11, rows[true].GetProperty("contributed").GetInt64());
            // The players' recent spins and the bots' apart, so the bots' never hide a player's.
            Assert.Equal(1, root.GetProperty("recent").GetArrayLength());
            Assert.False(root.GetProperty("recent")[0].GetProperty("bot").GetBoolean());
            Assert.Equal(player.Username, root.GetProperty("recent")[0].GetProperty("username").GetString());
            Assert.Equal(1, root.GetProperty("recentBots").GetArrayLength());
            var newest = root.GetProperty("recentBots")[0];
            Assert.True(newest.GetProperty("bot").GetBoolean());
            Assert.Equal($"name{bot.Test.Id}", newest.GetProperty("displayName").GetString());
            Assert.Equal(11, newest.GetProperty("contributed").GetInt64());
        }

        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetBotsAsync(MiniPokerMachine.Gid, false, actor, "smokeadmin", Ip, Ct));
        Assert.False(await h.Db.ScalarAsync<bool>($"SELECT enabled FROM game.slot_bots WHERE game_id = {MiniPokerMachine.Gid}"));
        using (var off = JsonDocument.Parse(await h.Admin.BoardAsync(SlotMachines.KimCuongAnyTwoGid, today, today, Ct)))
        {
            Assert.False(off.RootElement.GetProperty("botsOn").GetBoolean());
        }

        Assert.Equal(
            "slot.bots.set game:199 | slot.bots.set game:199",
            await h.Db.ScalarAsync<string>("SELECT string_agg(action || ' ' || target, ' | ' ORDER BY id) FROM audit.event WHERE action LIKE 'slot.bots.%'"));

        // Public sign-up open: turning them on is refused and audited, nothing switched. Turning them off is the brake, and
        // a brake is never refused.
        await using var open = await Harness.CreateAsync(fixture, signUpOpen: true);
        var other = await open.InsertAdminAsync();
        Assert.Equal(SlotOrderResult.Disabled, await open.Admin.SetBotsAsync(MiniPokerMachine.Gid, true, other, "smokeadmin", Ip, Ct));
        Assert.Equal(0L, await open.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_bots"));
        Assert.Equal(1L, await open.Db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'slot.bots.refused'"));
        Assert.Equal(SlotOrderResult.Ok, await open.Admin.SetBotsAsync(MiniPokerMachine.Gid, false, other, "smokeadmin", Ip, Ct));
        Assert.False(await open.Db.ScalarAsync<bool>($"SELECT enabled FROM game.slot_bots WHERE game_id = {MiniPokerMachine.Gid}"));
    }

    [Fact]
    public async Task The_watch_shows_who_plays_now_with_their_day_and_leaves_the_bots_out()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var a = await h.PlayerAsync();
        var b = await h.PlayerAsync();
        var c = await h.PlayerAsync();
        var bot = await h.BotAsync();
        await h.LabelAsync(c, 6);

        // Noon in Vietnam: every spin below is of one business day, whatever the clock of the run.
        var now = Vietnam(2026, 11, 5, 12, 0, 0);
        var mine = new List<long>();
        foreach (var seconds in new[] { 120, 90, 60 })
        {
            var spun = (await h.SpinAsync(a, MiniPokerMachine.Gid)).Taken!;
            await h.SpunAtAsync(spun.SpinId, now.AddSeconds(-seconds));
            mine.Add(spun.SpinId);
        }

        // b spun ten minutes ago: of the day, not playing now. The bot spun fifteen seconds ago: counted, never listed.
        await h.SpunAtAsync((await h.SpinAsync(b, MiniPokerMachine.Gid)).Taken!.SpinId, now.AddMinutes(-10));
        await h.SpunAtAsync((await h.SpinAsync(c, SlotMachines.KimCuongAnyTwoGid)).Taken!.SpinId, now.AddSeconds(-30));
        await h.SpunAtAsync((await h.BotSpinAsync(bot, MiniPokerMachine.Gid, contribution: 11)).Taken!.SpinId, now.AddSeconds(-15));

        using var watch = JsonDocument.Parse(await h.Admin.WatchAsync(null, now, new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 5), Ct));
        var root = watch.RootElement;
        var live = root.GetProperty("live");
        Assert.Equal(1, live.GetProperty("botsActive").GetInt32());
        var botsByGame = live.GetProperty("botsByGame").EnumerateObject().ToDictionary(g => g.Name, g => g.Value.GetInt32());
        Assert.Equal(new Dictionary<string, int> { ["199"] = 1 }, botsByGame);
        var players = live.GetProperty("players").EnumerateArray().ToList();
        Assert.Equal([c.Test.Id, a.Test.Id], players.Select(p => p.GetProperty("playerId").GetInt64()));
        Assert.True(players[0].GetProperty("test").GetBoolean());
        Assert.Equal(SlotMachines.KimCuongAnyTwoGid, players[0].GetProperty("gameId").GetInt16());

        var row = players[1];
        Assert.False(row.GetProperty("test").GetBoolean());
        Assert.Equal(MiniPokerMachine.Gid, row.GetProperty("gameId").GetInt16());
        Assert.Equal(3, row.GetProperty("spins").GetInt32());
        var bet = await h.Db.ScalarAsync<long>($"SELECT sum(total_bet)::bigint FROM game.slot_spin WHERE player_id = {a.Test.Id}");
        var paid = await h.Db.ScalarAsync<long>($"SELECT sum(won + jackpot_won)::bigint FROM game.slot_spin WHERE player_id = {a.Test.Id}");
        Assert.Equal(bet, row.GetProperty("bet").GetInt64());
        Assert.Equal(paid, row.GetProperty("paid").GetInt64());
        Assert.Equal(paid - bet, row.GetProperty("net").GetInt64());
        Assert.Equal(Enumerable.Reverse(mine), row.GetProperty("recent").EnumerateArray().Select(s => s.GetProperty("id").GetInt64()));

        // Today game by game: the people's spins, the bot's left out; every game with a pool listed, those nobody spun too — the six
        // V732 took away among them while their pools stay (step 4 drops them).
        var today = root.GetProperty("todayByGame").EnumerateArray().ToDictionary(g => g.GetProperty("gameId").GetInt16());
        Assert.Equal(WithPools, today.Keys);
        Assert.Equal(4, today[MiniPokerMachine.Gid].GetProperty("spins").GetInt32());
        Assert.Equal(2, today[MiniPokerMachine.Gid].GetProperty("players").GetInt32());
        Assert.Equal(
            await h.Db.ScalarAsync<long>($"SELECT sum(total_bet - won - jackpot_won)::bigint FROM game.slot_spin WHERE game_id = {MiniPokerMachine.Gid} AND player_id IN ({a.Test.Id}, {b.Test.Id})"),
            today[MiniPokerMachine.Gid].GetProperty("houseNet").GetInt64());
        Assert.Equal(1, today[SlotMachines.KimCuongAnyTwoGid].GetProperty("spins").GetInt32());
        Assert.Equal(0, today[219].GetProperty("spins").GetInt32());
        Assert.Equal(0, today[SlotMachines.ThanTaiWildPopsGid].GetProperty("spins").GetInt32());

        // The tiles: every game with a pool, by gid, its switch — none for the six V732 took away — its jackpots.
        var games = root.GetProperty("games").EnumerateArray().ToList();
        Assert.Equal(WithPools, games.Select(g => g.GetProperty("gameId").GetInt16()));
        Assert.True(games[0].GetProperty("open").GetBoolean());
        Assert.Equal(3, games[0].GetProperty("jackpots").GetArrayLength());
        foreach (var gone in games.Skip(1).Take(6))
        {
            Assert.False(gone.GetProperty("open").GetBoolean());
            Assert.Equal(3, gone.GetProperty("jackpots").GetArrayLength());
        }

        // Mèo Tài Lộc (605) as V860 brings it to every database: closed, its five jackpots (V860_meotailoc.sql:43-45).
        Assert.False(games[7].GetProperty("open").GetBoolean());
        Assert.Equal(5, games[7].GetProperty("jackpots").GetArrayLength());

        // Tây Du Ký (606) as V870 brings it: closed, its three jackpots.
        Assert.False(games[8].GetProperty("open").GetBoolean());
        Assert.Equal(3, games[8].GetProperty("jackpots").GetArrayLength());

        // Kim Cương AnyTwo (2202), opened by the harness: its three jackpots (V571_kimcuong_anytwo.sql:22-24).
        Assert.True(games[9].GetProperty("open").GetBoolean());
        Assert.Equal(3, games[9].GetProperty("jackpots").GetArrayLength());

        // Thần Tài WildPops (2204) as V608 brings it to every database: closed, its three jackpots (V608_thantai_wild_pops.sql:25-27).
        Assert.False(games[10].GetProperty("open").GetBoolean());
        Assert.Equal(3, games[10].GetProperty("jackpots").GetArrayLength());

        // The readers are admin_board_reader's, run by the backoffice and by no runtime role.
        Assert.Equal(
            "admin_slot_games:admin_board_reader:definer|admin_slot_live:admin_board_reader:definer|admin_slot_period:admin_board_reader:definer",
            await h.Db.ScalarAsync<string>(
                """
                SELECT string_agg(p.proname || ':' || r.rolname || ':' || CASE WHEN p.prosecdef THEN 'definer' ELSE 'invoker' END, '|' ORDER BY p.proname)
                  FROM pg_proc AS p JOIN pg_roles AS r ON r.oid = p.proowner
                 WHERE p.pronamespace = 'game'::regnamespace AND p.proname IN ('admin_slot_games', 'admin_slot_live', 'admin_slot_period')
                """));
        Assert.False(await h.Db.ScalarAsync<bool>(
            "SELECT bool_or(has_function_privilege('platform_app', p.oid, 'EXECUTE')) FROM pg_proc AS p WHERE p.pronamespace = 'game'::regnamespace AND p.proname IN ('admin_slot_games', 'admin_slot_live', 'admin_slot_period')"));
    }

    [Fact]
    public async Task The_period_counts_each_business_day_by_the_calendar_and_a_rolled_up_day_once()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var a = await h.PlayerAsync();
        var b = await h.PlayerAsync();
        var bot = await h.BotAsync();

        // Every spin of the game pays nothing: what the house keeps of each is its bet, 100.
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetAutoLoseAsync(MiniPokerMachine.Gid, 10_000, actor, "smokeadmin", Ip, Ct));

        // 2 November is rolled up: five spins of a's that left the house 2,000, two of b's that won 5,000. A raw spin of that day
        // still there (not yet deleted) is never counted again.
        await h.RollUpAsync(new DateOnly(2026, 11, 2), (a, 5, 1_000, 3_000), (b, 2, 5_000, 0));
        await h.SpunAtAsync((await h.SpinAsync(a, MiniPokerMachine.Gid)).Taken!.SpinId, Vietnam(2026, 11, 2, 12, 0, 0));

        // Thirty seconds either side of midnight in Vietnam: two business days. The bot's spin is never the people's.
        await h.SpunAtAsync((await h.SpinAsync(a, MiniPokerMachine.Gid)).Taken!.SpinId, Vietnam(2026, 11, 3, 23, 59, 30));
        await h.SpunAtAsync((await h.SpinAsync(a, MiniPokerMachine.Gid)).Taken!.SpinId, Vietnam(2026, 11, 4, 0, 0, 30));
        await h.SpunAtAsync((await h.BotSpinAsync(bot, MiniPokerMachine.Gid, contribution: 11)).Taken!.SpinId, Vietnam(2026, 11, 4, 0, 1, 0));

        using var watch = JsonDocument.Parse(await h.Admin.WatchAsync(
            MiniPokerMachine.Gid, Vietnam(2026, 11, 5, 12, 0, 0), new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 4), Ct));
        var period = watch.RootElement.GetProperty("period");
        Assert.Equal("2026-11-02", period.GetProperty("rolledUpDay").GetString());

        var days = period.GetProperty("days").EnumerateArray().ToList();
        Assert.Equal(["2026-11-02", "2026-11-03", "2026-11-04"], days.Select(d => d.GetProperty("day").GetString()));
        Assert.True(days[0].GetProperty("rolled").GetBoolean());
        Assert.Equal(7, days[0].GetProperty("spins").GetInt32());
        Assert.Equal(2, days[0].GetProperty("players").GetInt32());
        Assert.Equal(2_000 - 5_000, days[0].GetProperty("houseNet").GetInt64());
        Assert.Equal(JsonValueKind.Null, days[0].GetProperty("bet").ValueKind);
        Assert.Equal(JsonValueKind.Null, days[0].GetProperty("paid").ValueKind);
        foreach (var day in days.Skip(1))
        {
            Assert.False(day.GetProperty("rolled").GetBoolean());
            Assert.Equal(1, day.GetProperty("spins").GetInt32());
            Assert.Equal(100, day.GetProperty("bet").GetInt64());
            Assert.Equal(0, day.GetProperty("paid").GetInt64());
            Assert.Equal(100, day.GetProperty("houseNet").GetInt64());
        }

        var totals = period.GetProperty("totals");
        Assert.Equal(9, totals.GetProperty("spins").GetInt32());
        Assert.Equal(2, totals.GetProperty("players").GetInt32());
        Assert.Equal(200, totals.GetProperty("bet").GetInt64());
        Assert.Equal(2_000 - 5_000 + 200, totals.GetProperty("houseNet").GetInt64());
        Assert.Equal(1, period.GetProperty("games").GetArrayLength());

        // Each person, the best for them first: b won 5,000 (rolled up only: no bet, no last spin); a lost the 2,000 rolled up
        // and the 200 since, bet 200 on the days not rolled up, last spun just after midnight. The bot is nobody's.
        var people = period.GetProperty("players").EnumerateArray().ToList();
        Assert.Equal([b.Test.Id, a.Test.Id], people.Select(p => p.GetProperty("playerId").GetInt64()));
        Assert.Equal(5_000, people[0].GetProperty("net").GetInt64());
        Assert.Equal(2, people[0].GetProperty("spins").GetInt32());
        Assert.Equal(JsonValueKind.Null, people[0].GetProperty("bet").ValueKind);
        Assert.Equal(JsonValueKind.Null, people[0].GetProperty("lastAt").ValueKind);
        Assert.Equal(-2_200, people[1].GetProperty("net").GetInt64());
        Assert.Equal(7, people[1].GetProperty("spins").GetInt32());
        Assert.Equal(200, people[1].GetProperty("bet").GetInt64());
        Assert.Equal(0, people[1].GetProperty("paid").GetInt64());
        Assert.Equal(Vietnam(2026, 11, 4, 0, 0, 30), people[1].GetProperty("lastAt").GetDateTimeOffset());
        Assert.Equal([MiniPokerMachine.Gid], people[1].GetProperty("games").EnumerateArray().Select(g => g.GetInt16()));
    }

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
            Store = new SlotSpinStore(db.App, db.Ledger, TimeProvider.System, new CryptoRandomSource(), configuration);
            Players = new TaiXiuWorld(db);
        }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public SlotAdmin Admin { get; }

        private SlotSpinStore Store { get; }

        private TaiXiuWorld Players { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture, bool signUpOpen)
        {
            var harness = new Harness(await fixture.CreateDatabaseAsync(), signUpOpen);
            var switches = new GameSwitchStore(harness.Db.App);
            await switches.SetAsync(MiniPokerMachine.Gid, open: true, "the tests", null, Ct);
            await switches.SetAsync(SlotMachines.KimCuongAnyTwoGid, open: true, "the tests", null, Ct);
            return harness;
        }

        /// <summary>Opens a game the migrations leave closed (a big slot's switch closes with the migration that brings it).</summary>
        public async Task OpenAsync(short game) =>
            Assert.NotNull(await new GameSwitchStore(Db.App).SetAsync(game, open: true, "the tests", null, Ct));

        public async Task<Player> PlayerAsync()
        {
            var player = await Players.PlayerAsync(10_000_000, Ct);
            return new Player(await Db.ScalarAsync<string>($"SELECT username FROM identity.player WHERE id = {player.Id}"), player);
        }

        public async Task<SlotSpinResult> SpinAsync(Player player, short game)
        {
            var spin = new SlotSpinOrder(await Store.NextSpinIdAsync(Ct), Guid.NewGuid(), game, player.Test.Id, player.Test.LoginId, 100, OneLine);
            return await Store.SpinAsync(spin, Ct);
        }

        /// <summary>A bot of the card reserve: a player of kind 2.</summary>
        public async Task<Player> BotAsync()
        {
            var bot = await PlayerAsync();
            await using var kind = Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 2 WHERE id = {bot.Test.Id}");
            Assert.Equal(1, await kind.ExecuteNonQueryAsync(Ct));
            return bot;
        }

        public async Task<SlotSpinResult> BotSpinAsync(Player bot, short game, long contribution)
        {
            var spin = new SlotSpinOrder(await Store.NextSpinIdAsync(Ct), Guid.NewGuid(), game, bot.Test.Id, bot.Test.LoginId, 100, OneLine, new SlotBotTerms(contribution));
            var result = await Store.SpinAsync(spin, Ct);
            Assert.NotNull(result.Taken);
            return result;
        }

        /// <summary>Moves a spin to a moment of the test's choosing: the watch reads only the moments it is given.</summary>
        public async Task SpunAtAsync(long spinId, DateTimeOffset at)
        {
            await using var move = Db.Admin.CreateCommand(
                string.Create(CultureInfo.InvariantCulture, $"UPDATE game.slot_spin SET created_at = '{at.UtcDateTime:yyyy-MM-ddTHH:mm:ss}Z' WHERE id = {spinId}"));
            Assert.Equal(1, await move.ExecuteNonQueryAsync(Ct));
        }

        public async Task LabelAsync(Player player, short label)
        {
            await using var set = Db.Admin.CreateCommand($"UPDATE identity.player SET label = {label} WHERE id = {player.Test.Id}");
            Assert.Equal(1, await set.ExecuteNonQueryAsync(Ct));
        }

        /// <summary>
        /// A business day rolled up as the compactor does it (report.roll_up_day): its day row and its players' rows in one
        /// transaction, a mini slot's position being its spins' net — "lost" what the house kept, "won" what it paid over the bets.
        /// </summary>
        public async Task RollUpAsync(DateOnly day, params (Player Who, int Spins, long Won, long Lost)[] rows)
        {
            var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
            var values = string.Join(", ", rows.Select(r => string.Create(
                CultureInfo.InvariantCulture,
                $"({r.Who.Test.Id}, {MiniPokerMachine.Gid}, '{day:yyyy-MM-dd}', {r.Spins}, 0, {r.Lost}, 0, 0, {r.Won}, {r.Lost}, 0, 0)")));
            await using var connection = await Db.Admin.OpenConnectionAsync(Ct);
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var rollup = new NpgsqlCommand(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"INSERT INTO report.rollup_day (business_day, day_from, day_until, positions, rolled_by) VALUES ('{day:yyyy-MM-dd}', '{calendar.StartOf(day).UtcDateTime:yyyy-MM-ddTHH:mm:ss}Z', '{calendar.StartOf(day.AddDays(1)).UtcDateTime:yyyy-MM-ddTHH:mm:ss}Z', {rows.Length}, 'the tests')"),
                connection,
                transaction))
            {
                await rollup.ExecuteNonQueryAsync(Ct);
            }

            await using (var positions = new NpgsqlCommand(
                "INSERT INTO report.player_day (player_id, game_id, business_day, rounds, voided_rounds, staked, voided, refunded, won, lost, rake, table_stake) VALUES " + values,
                connection,
                transaction))
            {
                await positions.ExecuteNonQueryAsync(Ct);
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
    }
}
