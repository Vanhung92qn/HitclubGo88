using System.Globalization;
using System.Net;
using System.Text.Json;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.Cleopatra;
using Games.Slots.Witcher;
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
/// The cc30 slot family's panel (docs/cong/go88/THIET-KE-SLOT-WITCHER.md §8; V282, <see cref="Cc30SlotAdmin"/>), as backoffice_app over
/// a real database with the game's own session store: an order applies to exactly one paid spin and is spent; a new one replaces the one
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

        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(WitcherGame.Gid, player.Username, WitcherOrders.FreeGame, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(WitcherGame.Gid, player.Username, WitcherOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal("1:3 2:1", await h.Db.ScalarAsync<string>("SELECT string_agg(row_number || ':' || status, ' ') FROM (SELECT status, row_number() OVER (ORDER BY id) FROM game.cc30_slot_force) AS x"));

        // The paid spin takes the order waiting: it is spent, the session's outcome came from it.
        var forced = await h.SpinAsync(player, "50");
        Assert.True(forced.Finished);
        Assert.Equal((short)2, await h.Db.ScalarAsync<short>($"SELECT status FROM game.cc30_slot_force WHERE applied_session_id = {forced.SessionId}"));
        Assert.Equal((short)OutcomeSource.Forced, await h.Db.ScalarAsync<short>($"SELECT outcome_from FROM game.cc30_slot_session WHERE id = {forced.SessionId}"));

        // Spent: the next paid spin is the game's own, and no order names it.
        var next = await h.SpinAsync(player, "50");
        Assert.Equal((short)OutcomeSource.Drawn, await h.Db.ScalarAsync<short>($"SELECT outcome_from FROM game.cc30_slot_session WHERE id = {next.SessionId}"));
        Assert.Equal(0L, await h.Db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_force WHERE applied_session_id = {next.SessionId}"));
        await h.PlayOutAsync(player);

        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(WitcherGame.Gid, player.Username, WitcherOrders.Jackpot, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));
        Assert.True(await h.Admin.CancelOrderAsync(WitcherGame.Gid, player.Username, actor, Ip, Ct));
        Assert.False(await h.Admin.CancelOrderAsync(WitcherGame.Gid, player.Username, actor, Ip, Ct));
        Assert.Equal(
            "cc30slot.order.set game:620 | cc30slot.order.set game:620 | cc30slot.order.set game:620 | cc30slot.order.cancel game:620",
            await h.Db.ScalarAsync<string>("SELECT string_agg(action || ' ' || target, ' | ' ORDER BY id) FROM audit.event WHERE action LIKE 'cc30slot.%'"));
    }

    [Fact]
    public async Task What_the_version_cannot_lay_a_name_of_nobody_or_of_a_bot_and_an_open_sign_up_are_refused()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();
        var bot = await h.BotAsync();

        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(WitcherGame.Gid, player.Username, 9, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(WitcherGame.Gid, player.Username, WitcherOrders.Jackpot, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(WitcherGame.Gid, player.Username, WitcherOrders.FreeGame, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(999, player.Username, WitcherOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.SetAutoLoseAsync(WitcherGame.Gid, 10_001, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.NoSuchPlayer, await h.Admin.OrderAsync(WitcherGame.Gid, "nobody", WitcherOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.NoSuchPlayer, await h.Admin.OrderAsync(WitcherGame.Gid, bot.Username, WitcherOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(0L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_force"));

        await using var open = await Harness.CreateAsync(fixture, signUpOpen: true);
        var other = await open.InsertAdminAsync();
        var theirs = await open.PlayerAsync();
        Assert.Equal(SlotOrderResult.Disabled, await open.Admin.OrderAsync(WitcherGame.Gid, theirs.Username, WitcherOrders.Nothing, null, other, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Disabled, await open.Admin.SetAutoLoseAsync(WitcherGame.Gid, 5_000, other, "smokeadmin", Ip, Ct));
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
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(WitcherGame.Gid, a.Username, WitcherOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        var lost = await h.SpinAsync(a, "50");
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(WitcherGame.Gid, b.Username, WitcherOrders.Jackpot, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));
        var popped = await h.SpinAsync(b, "30");
        Assert.Equal(JackpotTier.Grand, popped.JackpotTier);
        var drawn = await h.SpinAsync(a, "10");
        await h.PlayOutAsync(a);
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetAutoLoseAsync(WitcherGame.Gid, 2_500, actor, "smokeadmin", Ip, Ct));

        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        using var page = JsonDocument.Parse(await h.Admin.BoardAsync(WitcherGame.Gid, DateTimeOffset.UtcNow, today.AddDays(-1), today, Ct));
        var board = page.RootElement.GetProperty("board");
        Assert.True(board.GetProperty("open").GetBoolean());
        Assert.Equal(2_500, board.GetProperty("autoLoseBp").GetInt32());
        var pools = board.GetProperty("pools").EnumerateArray().ToList();
        // The Witcher's ONE pool, which every bet level plays for (WitcherGame.PoolLevel, V961).
        var pool = Assert.Single(pools);
        // Its GRAND: 10,000 coins of 50 at the least, and what the three spins fed it on top - a pop brought it back to the seed.
        Assert.Equal((WitcherGame.PoolLevel, (int)JackpotTier.Grand), (pool.GetProperty("betLevel").GetInt32(), pool.GetProperty("tier").GetInt32()));
        Assert.InRange(pool.GetProperty("amount").GetInt64(), 500_000, 500_010);
        var sources = board.GetProperty("bySource").EnumerateArray().ToDictionary(s => s.GetProperty("source").GetInt32(), s => s);
        Assert.Equal(2, sources[(int)OutcomeSource.Forced].GetProperty("sessions").GetInt32());
        Assert.Equal(1, sources[(int)OutcomeSource.Forced].GetProperty("pops").GetInt32());
        Assert.Equal(popped.JackpotWon + popped.Boost, sources[(int)OutcomeSource.Forced].GetProperty("jackpotWon").GetInt64());
        Assert.Equal(1, sources[(int)OutcomeSource.Drawn].GetProperty("sessions").GetInt32());

        var days = board.GetProperty("days").EnumerateArray().ToList();
        Assert.Equal([today.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)], days.Select(d => d.GetProperty("day").GetString()));
        Assert.Equal((3, 2, 100_000L + 10_000 + 1_000), (days[1].GetProperty("sessions").GetInt32(), days[1].GetProperty("players").GetInt32(), days[1].GetProperty("bet").GetInt64()));
        Assert.Equal([(a.Username, 2), (b.Username, 1)], board.GetProperty("players").EnumerateArray().Select(p => (p.GetProperty("username").GetString()!, p.GetProperty("sessions").GetInt32())));
        Assert.Equal(new[] { a.Username, b.Username }.Order(StringComparer.Ordinal), board.GetProperty("live").EnumerateArray().Select(p => p.GetProperty("username").GetString()!).Order(StringComparer.Ordinal));
        Assert.Equal([2, 2], board.GetProperty("orders").EnumerateArray().Select(o => o.GetProperty("status").GetInt32()));
        Assert.Equal(
            [drawn.SessionId, lost.SessionId],
            board.GetProperty("recent").EnumerateArray().Select(r => r.GetProperty("id").GetInt64()).Where(id => id == drawn.SessionId || id == lost.SessionId));
        Assert.Equal(today, DateOnly.ParseExact(page.RootElement.GetProperty("today").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// 🔴 A gamble round is a session of the game as well, but it is not a spin of the machine: it stakes a win the machine has
    /// already paid and hands it all back over any number of rounds (100%), so counting rounds in with the spins drags the
    /// version's return towards 100% and buries the 95% the reels really pay. V1057 keeps them apart: the machine's figures
    /// (bySource, days, players) read the spins alone, the rounds get a block of their own, and every recent line says which it
    /// is. A version with no gamble reads exactly as it did, which the Witcher's board above still shows.
    /// </summary>
    [Fact]
    public async Task The_board_leaves_a_gamble_round_out_of_the_machine_and_counts_it_in_a_block_of_its_own()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false, CleopatraGame.Gid);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();
        // The one order whose win is certain, so the round below always has something to stake: the pop pays the whole GRAND.
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(CleopatraGame.Gid, player.Username, CleopatraOrders.Jackpot, (short)JackpotTier.Grand, actor, "smokeadmin", Ip, Ct));
        var paid = await h.SpinAsync(player, "10");
        var played = await h.PlayOutAsync(player);
        Assert.NotEmpty(played);
        Assert.True(played[^1].SessionWon > 0, "the ordered pop left the session with nothing to gamble");
        var round = await h.GambleAsync(player, CleopatraGame.LeftHand);
        var spinBet = await h.Db.ScalarAsync<long>($"SELECT total_bet FROM game.cc30_slot_session WHERE id = {paid.SessionId}");
        var spinWon = await h.Db.ScalarAsync<long>($"SELECT won FROM game.cc30_slot_session WHERE id = {paid.SessionId}");
        var stake = await h.Db.ScalarAsync<long>($"SELECT total_bet FROM game.cc30_slot_session WHERE id = {round.SessionId}");
        var paidBack = await h.Db.ScalarAsync<long>($"SELECT won FROM game.cc30_slot_session WHERE id = {round.SessionId}");
        Assert.True(stake > 0);

        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        using var page = JsonDocument.Parse(await h.Admin.BoardAsync(CleopatraGame.Gid, DateTimeOffset.UtcNow, today.AddDays(-1), today, Ct));
        var board = page.RootElement.GetProperty("board");

        // The round, counted on its own.
        var gamble = board.GetProperty("gamble");
        Assert.Equal(
            (1, stake, paidBack),
            (gamble.GetProperty("rounds").GetInt32(), gamble.GetProperty("bet").GetInt64(), gamble.GetProperty("won").GetInt64()));

        // The machine: the paid spin alone, wherever the figure is read. The round's stake never joins the amount wagered, so the
        // return the panel draws stays the reels' own.
        var sources = board.GetProperty("bySource").EnumerateArray().ToList();
        Assert.Equal(1, sources.Sum(x => x.GetProperty("sessions").GetInt32()));
        Assert.Equal(spinBet, sources.Sum(x => x.GetProperty("bet").GetInt64()));
        Assert.Equal(spinWon, sources.Sum(x => x.GetProperty("won").GetInt64()));
        var day = board.GetProperty("days").EnumerateArray().Last();
        Assert.Equal((1, 1, spinBet), (day.GetProperty("sessions").GetInt32(), day.GetProperty("players").GetInt32(), day.GetProperty("bet").GetInt64()));
        var who = Assert.Single(board.GetProperty("players").EnumerateArray().ToList());
        Assert.Equal((player.Username, 1, spinBet), (who.GetProperty("username").GetString(), who.GetProperty("sessions").GetInt32(), who.GetProperty("bet").GetInt64()));

        // Both sessions are still listed, each saying what it is: the page names the round rather than calling it a bet level.
        var recent = board.GetProperty("recent").EnumerateArray()
            .ToDictionary(r => r.GetProperty("id").GetInt64(), r => r.GetProperty("gamble").GetBoolean());
        Assert.Equal(new Dictionary<long, bool> { [paid.SessionId] = false, [round.SessionId] = true }, recent);
    }

    /// <summary>
    /// The levers of the versions the caller names, in one read (V962): what the family's page and the Auto thua page open with. A
    /// board is a whole game's; this is the little that a list of versions needs, and the only read of the switch and the lever
    /// backoffice_app has.
    /// </summary>
    [Fact]
    public async Task The_levers_tell_each_versions_switch_auto_lose_waiting_orders_and_pool()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetAutoLoseAsync(WitcherGame.Gid, 2_500, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(WitcherGame.Gid, player.Username, WitcherOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));

        using var before = JsonDocument.Parse(await h.Admin.LeversAsync([WitcherGame.Gid], Ct));
        var line = Assert.Single(before.RootElement.EnumerateArray());
        Assert.Equal(WitcherGame.Gid, line.GetProperty("gameId").GetInt16());
        Assert.True(line.GetProperty("open").GetBoolean());
        Assert.Equal(2_500, line.GetProperty("autoLoseBp").GetInt32());
        Assert.Equal(1, line.GetProperty("waitingOrders").GetInt32());
        // The one pool holds its seed before a spin has fed it: what a player is shown is what a pop would pay.
        Assert.Equal(500_000, line.GetProperty("pool").GetInt64());

        // The spin spends the order and feeds the pool its 1 % of the 100,000 staked.
        Assert.True((await h.SpinAsync(player, "50")).Finished);
        using var after = JsonDocument.Parse(await h.Admin.LeversAsync([WitcherGame.Gid], Ct));
        var spent = Assert.Single(after.RootElement.EnumerateArray());
        Assert.Equal(0, spent.GetProperty("waitingOrders").GetInt32());
        Assert.Equal(501_000, spent.GetProperty("pool").GetInt64());

        // A gid of no version of the family: a line of its own with everything off, never a missing one (the page reads by gid).
        using var unknown = JsonDocument.Parse(await h.Admin.LeversAsync([999], Ct));
        var none = Assert.Single(unknown.RootElement.EnumerateArray());
        Assert.Equal((999, false, 0, 0, 0L), (
            none.GetProperty("gameId").GetInt16(),
            none.GetProperty("open").GetBoolean(),
            none.GetProperty("autoLoseBp").GetInt32(),
            none.GetProperty("waitingOrders").GetInt32(),
            none.GetProperty("pool").GetInt64()));
    }

    /// <summary>
    /// The steps of a few sessions in one read (V963): what the page draws the grids from. The version reads its own shown back
    /// (ICc30Slot.ReadGrid) - the browser is sent cells, never that JSON - and an OPEN session answers without what its player has
    /// not seen yet, so an operator cannot read ahead of the free spins still to come.
    /// </summary>
    [Fact]
    public async Task The_steps_read_gives_every_session_its_grids_and_hides_what_an_open_one_has_not_shown()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();
        var slot = Cc30Slots.Of(WitcherGame.Gid)!;

        // One session that finishes on its paid spin, one that opens the free game and is left open.
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(WitcherGame.Gid, player.Username, WitcherOrders.Nothing, null, actor, "smokeadmin", Ip, Ct));
        var shut = await h.SpinAsync(player, "10");
        Assert.True(shut.Finished);
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.OrderAsync(WitcherGame.Gid, player.Username, WitcherOrders.FreeGame, null, actor, "smokeadmin", Ip, Ct));
        var open = await h.SpinAsync(player, "10");
        Assert.False(open.Finished);

        using var paid = JsonDocument.Parse(await h.Admin.StepsAsync(WitcherGame.Gid, [shut.SessionId, open.SessionId], 1, Ct));
        var sessions = paid.RootElement.EnumerateArray().ToDictionary(x => x.GetProperty("id").GetInt64(), x => x);
        Assert.Equal([open.SessionId, shut.SessionId], sessions.Keys.Order().Reverse());
        foreach (var (id, session) in sessions)
        {
            var step = Assert.Single(session.GetProperty("steps").EnumerateArray());
            Assert.Equal((1, (short)PlayCommand.NormalSpin), (step.GetProperty("version").GetInt32(), step.GetProperty("command").GetInt16()));

            // The shown reads back into a grid of the five reels of three the player saw.
            var grid = slot.ReadGrid(step.GetProperty("shown").GetRawText())!;
            Assert.Equal((5, 3, false), (grid.Reels, grid.Rows, grid.Free));
            Assert.Equal(15, grid.Cells.Count);

            // The finished session shows the session after it; the open one does not (game.slot_admin_seen).
            Assert.Equal(id == shut.SessionId, step.GetProperty("shown").TryGetProperty("After", out _));
        }

        // All of the open session: its paid spin and the free spins it has played, in order.
        await h.PlayOutAsync(player);
        using var whole = JsonDocument.Parse(await h.Admin.StepsAsync(WitcherGame.Gid, [open.SessionId], Cc30SlotAdmin.MostSteps, Ct));
        var steps = Assert.Single(whole.RootElement.EnumerateArray()).GetProperty("steps").EnumerateArray().ToList();
        Assert.Equal(1 + WitcherSpin.FreeSpins, steps.Count);
        Assert.Equal(Enumerable.Range(1, steps.Count), steps.Select(x => x.GetProperty("version").GetInt32()));
        Assert.Equal(
            [false, .. Enumerable.Repeat(true, WitcherSpin.FreeSpins)],
            steps.Select(x => slot.ReadGrid(x.GetProperty("shown").GetRawText())!.Free));

        // A game that did not play the session reads nothing of it, and past the thirtieth id nothing is read at all.
        Assert.Equal("[]", await h.Admin.StepsAsync(999, [open.SessionId], 1, Ct));
        Assert.Equal("[]", await h.Admin.StepsAsync(WitcherGame.Gid, [.. Enumerable.Repeat(0L, Cc30SlotAdmin.MostSessions), open.SessionId], 1, Ct));
    }

    [Fact]
    public async Task The_panels_functions_belong_to_their_nologin_roles_and_to_backoffice_app_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal(
            "admin_cancel_cc30_slot_orders:result_setter,admin_cc30_slot_board:admin_board_reader,admin_cc30_slot_levers:admin_board_reader,"
                + "admin_cc30_slot_steps:admin_board_reader,admin_order_cc30_slot_spin:result_setter,admin_set_cc30_slot_auto_lose:result_setter",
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

        /// <summary>The version the harness spins: the Witcher unless said.</summary>
        public short GameId { get; }

        public NpgsqlDataSource Backoffice { get; }

        public Cc30SlotAdmin Admin { get; }

        private Cc30SlotSessionStore Store { get; }

        private TaiXiuWorld Players { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture, bool signUpOpen, short gameId = WitcherGame.Gid)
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
            var order = new Cc30SpinOrder(await Store.NextSessionIdAsync(Ct), Guid.NewGuid(), GameId, player.Test.Id, player.Test.LoginId, betId, "9985---" + Guid.NewGuid().ToString("D"));
            var result = await Store.SpinAsync(order, Ct);
            return result.Played ?? throw new Xunit.Sdk.XunitException($"The paid spin was refused: {result.Refusal}.");
        }

        /// <summary>A gamble round on the player's newest session of the game: a whole session of its own (V1055).</summary>
        public async Task<Cc30SlotPlayed> GambleAsync(Player player, int option)
        {
            var order = new Cc30GambleOrder(await Store.NextSessionIdAsync(Ct), Guid.NewGuid(), GameId, player.Test.Id, player.Test.LoginId, option, "9985---" + Guid.NewGuid().ToString("D"));
            var result = await Store.GambleAsync(order, Ct);
            return result.Played ?? throw new Xunit.Sdk.XunitException($"The gamble round was refused: {result.Refusal}.");
        }

        /// <summary>The player's open session to its end: the Witcher's free spins take no argument.</summary>
        public async Task<List<Cc30SlotPlayed>> PlayOutAsync(Player player)
        {
            var steps = new List<Cc30SlotPlayed>();
            while (await Store.OpenSessionOfAsync(player.Test.Id, GameId, Ct) is { } open)
            {
                var result = await Store.AdvanceAsync(new Cc30StepOrder(GameId, player.Test.Id, "9985---" + Guid.NewGuid().ToString("D"), open.Next, 0), Ct);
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
