using System.Net;
using System.Text.Json;
using Games.Slots;
using Games.Slots.KimCuong;
using Games.Slots.MiniPoker;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Core.Ledger;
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
        Assert.Equal(SlotOrderResult.Refused, await h.Admin.OrderAsync(KimCuongMachine.Gid, player.Username, Queens, actor, "smokeadmin", Ip, Ct));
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

    [Fact]
    public async Task The_auto_lose_is_set_within_its_range_and_a_spin_obeys_it()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var player = await h.PlayerAsync();

        Assert.Equal(SlotOrderResult.Refused, await h.Admin.SetAutoLoseAsync(KimCuongMachine.Gid, 10_001, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetAutoLoseAsync(KimCuongMachine.Gid, 10_000, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(10_000, await h.Db.ScalarAsync<int>($"SELECT auto_lose_bp FROM game.slot_lever WHERE game_id = {KimCuongMachine.Gid}"));

        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(0, (await h.SpinAsync(player, KimCuongMachine.Gid)).Taken!.Paid);
        }

        Assert.Equal(SlotOrderResult.Ok, await h.Admin.SetAutoLoseAsync(KimCuongMachine.Gid, 0, actor, "smokeadmin", Ip, Ct));
        var plain = (await h.SpinAsync(player, KimCuongMachine.Gid)).Taken!;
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
        using (var off = JsonDocument.Parse(await h.Admin.BoardAsync(KimCuongMachine.Gid, today, today, Ct)))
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
            await switches.SetAsync(KimCuongMachine.Gid, open: true, "the tests", null, Ct);
            return harness;
        }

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
            var spin = new SlotSpinOrder(await Store.NextSpinIdAsync(Ct), Guid.NewGuid(), game, bot.Test.Id, bot.Test.LoginId, 100, OneLine, new SlotBotTerms(contribution, Pop: false));
            var result = await Store.SpinAsync(spin, Ct);
            Assert.NotNull(result.Taken);
            return result;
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
