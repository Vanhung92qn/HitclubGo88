using System.Globalization;
using System.Net;
using System.Text.Json;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.KhungLong;
using Games.Slots.MiniPoker;
using Games.Slots.Witcher;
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

        Assert.Equal(SlotOrderResult.Refused, await h.Admin.SetGambleLoseAsync(SlotMachines.ThanTaiWildPopsGid, 10_001, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.SetGambleLoseAsync(SlotMachines.ThanTaiWildPopsGid, -1, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.SetGambleLoseAsync(MiniPokerMachine.Gid, 5_000, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetGambleLoseAsync(SlotMachines.ThanTaiWildPopsGid, 2_500, actor, "smokeadmin", Ip, Ct));

        Assert.Equal(2_500, await h.Db.ScalarAsync<int>($"SELECT gamble_lose_bp FROM game.slot_lever WHERE game_id = {SlotMachines.ThanTaiWildPopsGid}"));
        Assert.Equal(0, await h.Db.ScalarAsync<int>($"SELECT auto_lose_bp FROM game.slot_lever WHERE game_id = {SlotMachines.ThanTaiWildPopsGid}"));
        Assert.Equal("slot.gamblelose.set game:2204", await h.Db.ScalarAsync<string>("SELECT string_agg(action || ' ' || target, ' | ' ORDER BY id) FROM audit.event WHERE action LIKE 'slot.%'"));
        using var board = JsonDocument.Parse(await h.Admin.BoardAsync(SlotMachines.ThanTaiWildPopsGid, new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 5), Ct));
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
        Assert.Equal(SlotOrderResult.Disabled, await open.Admin.SetGambleLoseAsync(SlotMachines.ThanTaiWildPopsGid, 5_000, other, "smokeadmin", Ip, Ct));
        Assert.Equal(0L, await open.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_lever"));
        Assert.Equal("slot.gamblelose.refused game:2204", await open.Db.ScalarAsync<string>("SELECT string_agg(action || ' ' || target, ' | ' ORDER BY id) FROM audit.event WHERE action LIKE 'slot.%'"));
    }

    /// <summary>
    /// A slot's virtual jackpot history and top (docs/THIET-KE-SLOT-LON.md §19, VH3): on from V350 (2202 and 2204 from V996, 606 from V871, 605 from V862,
    /// the thirteen of the cc30 family with a jackpot from V1129) for every slot game; off and on again by a superadmin, audited, the board
    /// telling it as virtualOn; turning it on refused while public sign-up is open, as a lever; its setter result_setter's, its read
    /// admin_board_reader's, neither the runtime role's.
    /// </summary>
    [Fact]
    public async Task A_slot_s_virtual_board_switches_off_and_on_and_its_board_says_so()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var day = new DateOnly(2026, 11, 8);
        Assert.Equal(24L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_virtual_board WHERE enabled"));
        Assert.Equal(
            Cc30Slots.All.Where(slot => slot.Jackpots.Tiers.Count > 0).Select(slot => slot.GameId).Order(),
            await h.Db.ScalarAsync<short[]>("SELECT array_agg(v.game_id ORDER BY v.game_id) FROM game.slot_virtual_board AS v WHERE v.enabled AND v.game_id IN (SELECT p.game_id FROM game.cc30_slot_pool AS p)"));

        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetVirtualBoardAsync(SlotMachines.ThanTaiWildPopsGid, false, actor, "smokeadmin", Ip, Ct));
        using (var board = JsonDocument.Parse(await h.Admin.BoardAsync(SlotMachines.ThanTaiWildPopsGid, day, day, Ct)))
        {
            Assert.False(board.RootElement.GetProperty("virtualOn").GetBoolean());
            Assert.True(board.RootElement.TryGetProperty("pools", out _));
        }

        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetVirtualBoardAsync(SlotMachines.ThanTaiWildPopsGid, true, actor, "smokeadmin", Ip, Ct));
        using (var board = JsonDocument.Parse(await h.Admin.BoardAsync(SlotMachines.ThanTaiWildPopsGid, day, day, Ct)))
        {
            Assert.True(board.RootElement.GetProperty("virtualOn").GetBoolean());
        }

        Assert.Equal("admin:smokeadmin", await h.Db.ScalarAsync<string>($"SELECT changed_by FROM game.slot_virtual_board WHERE game_id = {SlotMachines.ThanTaiWildPopsGid}"));
        Assert.Equal(
            "slot.virtual.set game:2204 | slot.virtual.set game:2204",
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

        // A version of the cc30 family with a jackpot, the same, its own page telling it; one without a jackpot has no such history.
        var family = new Cc30SlotAdmin(h.Backoffice, new ConfigurationBuilder().Build());
        foreach (var on in new[] { false, true })
        {
            Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetVirtualBoardAsync(WitcherGame.Gid, on, actor, "smokeadmin", Ip, Ct));
            using var page = JsonDocument.Parse(await family.BoardAsync(WitcherGame.Gid, DateTimeOffset.UtcNow, day, day, Ct));
            Assert.Equal(on, page.RootElement.GetProperty("virtualOn").GetBoolean());
        }

        Assert.Equal("admin:smokeadmin", await h.Db.ScalarAsync<string>($"SELECT changed_by FROM game.slot_virtual_board WHERE game_id = {WitcherGame.Gid}"));
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.SetVirtualBoardAsync(KhungLongGame.Gid, true, actor, "smokeadmin", Ip, Ct));

        await using var open = await Harness.CreateAsync(fixture, signUpOpen: true);
        var other = await open.InsertAdminAsync();
        Assert.Equal(SlotOrderResult.Ok, await open.Admin.SetVirtualBoardAsync(SlotMachines.ThanTaiWildPopsGid, false, other, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Disabled, await open.Admin.SetVirtualBoardAsync(SlotMachines.ThanTaiWildPopsGid, true, other, "smokeadmin", Ip, Ct));
        Assert.False(await open.Db.ScalarAsync<bool>($"SELECT enabled FROM game.slot_virtual_board WHERE game_id = {SlotMachines.ThanTaiWildPopsGid}"));
    }

    [Fact]
    public async Task A_big_slot_s_bots_switch_on_and_off_as_a_mini_slot_s()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();

        // Since the second batch (docs/THIET-KE-SLOT-LON.md §19, BS4) the bots spin a big slot too.
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetBotsAsync(SlotMachines.ThanTaiWildPopsGid, true, actor, "smokeadmin", Ip, Ct));
        Assert.True(await h.Db.ScalarAsync<bool>($"SELECT enabled FROM game.slot_bots WHERE game_id = {SlotMachines.ThanTaiWildPopsGid}"));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetBotsAsync(SlotMachines.ThanTaiWildPopsGid, false, actor, "smokeadmin", Ip, Ct));
        Assert.False(await h.Db.ScalarAsync<bool>($"SELECT enabled FROM game.slot_bots WHERE game_id = {SlotMachines.ThanTaiWildPopsGid}"));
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
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetGambleLoseAsync(SlotMachines.ThanTaiWildPopsGid, 10_000, actor, "smokeadmin", Ip, Ct));
        var lostWin = await h.SpinAsync(a, Aces, AllLines);
        Assert.False(await h.GambleOnceAsync(a));

        // Noon in Vietnam, every row a minute before it: one business day, whatever the clock of the run.
        var now = Vietnam(2026, 11, 5, 12, 0, 0);
        await h.MovedToAsync(a, now.AddMinutes(-1));

        using var watch = JsonDocument.Parse(await h.Admin.WatchAsync(SlotMachines.ThanTaiWildPopsGid, now, new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 5), Ct));
        var root = watch.RootElement;

        // What left the wallet: a paid spin of 25 lines, one of ten, two wins gambled; what came back: the lines, the bonus round,
        // the stopped gamble. The free spins bet nothing.
        const long Bet = 2_500 + 1_000 + 15_000 + 15_000;
        var paid = 15_000 + bonus + 15_000 + 29_700;
        var player = Assert.Single(root.GetProperty("live").GetProperty("players").EnumerateArray());
        Assert.Equal(SlotMachines.ThanTaiWildPopsGid, player.GetProperty("gameId").GetInt16());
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
        var today = root.GetProperty("todayByGame").EnumerateArray().Single(g => g.GetProperty("gameId").GetInt16() == SlotMachines.ThanTaiWildPopsGid);
        Assert.Equal(6, today.GetProperty("spins").GetInt32());
        Assert.Equal(Bet, today.GetProperty("bet").GetInt64());
        Assert.Equal(paid, today.GetProperty("paid").GetInt64());
        Assert.Equal(Bet - paid, today.GetProperty("houseNet").GetInt64());
        var period = root.GetProperty("period").GetProperty("totals");
        Assert.Equal(Bet - paid, period.GetProperty("houseNet").GetInt64());

        // The tile: the free spin left, no gamble playing, the lever as set.
        var tile = root.GetProperty("games").EnumerateArray().Single(g => g.GetProperty("gameId").GetInt16() == SlotMachines.ThanTaiWildPopsGid);
        Assert.Equal(1, tile.GetProperty("freeSpinsHeld").GetInt32());
        Assert.Equal(0, tile.GetProperty("gamblesPlaying").GetInt32());
        Assert.Equal(10_000, tile.GetProperty("gambleLoseBp").GetInt32());
        Assert.False(tile.GetProperty("botsOn").GetBoolean());

        // The board: the spins by source, free spins and bonus rounds apart; the gambles, the lever's pick among them.
        using var board = JsonDocument.Parse(await h.Admin.BoardAsync(SlotMachines.ThanTaiWildPopsGid, new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 5), Ct));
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
            Store = new SlotSpinStore(db.App, db.Ledger, TimeProvider.System, new CryptoRandomSource(), configuration);
            Gambles = new SlotGambleStore(db.App, db.Ledger, TimeProvider.System, new Wins(), configuration, TimeSpan.Zero);
            Players = new TaiXiuWorld(db);
        }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public SlotAdmin Admin { get; }

        private SlotSpinStore Store { get; }

        private SlotGambleStore Gambles { get; }

        private TaiXiuWorld Players { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture, bool signUpOpen)
        {
            var harness = new Harness(await fixture.CreateDatabaseAsync(), signUpOpen);
            await new GameSwitchStore(harness.Db.App).SetAsync(SlotMachines.ThanTaiWildPopsGid, open: true, "the tests", null, Ct);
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
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Smallint, Value = SlotMachines.ThanTaiWildPopsGid });
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint, Value = player.Test.Id });
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Smallint, Value = symbols });
                await order.ExecuteNonQueryAsync(Ct);
            }

            var spin = new SlotSpinOrder(await Store.NextSpinIdAsync(Ct), Guid.NewGuid(), SlotMachines.ThanTaiWildPopsGid, player.Test.Id, player.Test.LoginId, 100, lines);
            return (await Store.SpinAsync(spin, Ct)).Taken!;
        }

        /// <summary>One pick of the latest spin's win: whether it won.</summary>
        public async Task<bool> GambleOnceAsync(Player player) =>
            (await Gambles.PickAsync(new SlotGambleOrder(await Gambles.NextGambleIdAsync(Ct), player.Test.Id, player.Test.LoginId, SlotMachines.ThanTaiWildPopsGid), Ct)).Picked!.Won;

        /// <summary>One pick, won, then a stop: what the stop paid.</summary>
        public async Task<long?> GambleOnceAndStopAsync(Player player)
        {
            Assert.True(await GambleOnceAsync(player));
            return await Gambles.CollectAsync(player.Test.Id, SlotMachines.ThanTaiWildPopsGid, SlotGambleCollector.Player, Ct);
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
    }
}
