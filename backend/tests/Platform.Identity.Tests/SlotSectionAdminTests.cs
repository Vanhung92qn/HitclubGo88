using System.Text.Json;
using Games.Slots;
using Games.Slots.MiniPoker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin's Slot section (docs/THIET-KE-ADMIN-SLOT.md; V470–, <see cref="SlotSectionAdmin"/>), as backoffice_app over a real database
/// with the games' own stores: its reads tell what the raw rows say, never a bot as a person; and they belong to admin_board_reader, run
/// by backoffice_app alone, which reads no session's state nor step directly.
/// </summary>
public sealed class SlotSectionAdminTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly int[] OneLine = [0];

    [Fact]
    public async Task The_sections_reads_belong_to_admin_board_reader_and_backoffice_app_alone_runs_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal(
            "slot_admin_ahead:admin_board_reader,slot_admin_jackpots:admin_board_reader,slot_admin_live:admin_board_reader,slot_admin_operations:admin_board_reader,"
            + "slot_admin_overview:admin_board_reader,slot_admin_player:admin_board_reader,slot_admin_players:admin_board_reader,"
            + "slot_admin_plays:admin_board_reader,slot_admin_session:admin_board_reader,slot_admin_spin:admin_board_reader,slot_admin_stats:admin_board_reader",
            await db.ScalarAsync<string>(
                """
                SELECT string_agg(p.proname || ':' || r.rolname, ',' ORDER BY p.proname)
                  FROM pg_proc AS p JOIN pg_roles AS r ON r.oid = p.proowner
                 WHERE p.pronamespace = 'game'::regnamespace AND p.prosecdef AND p.proname LIKE 'slot\_admin\_%'
                """));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_proc AS p
             WHERE p.pronamespace = 'game'::regnamespace AND p.proname LIKE 'slot\_admin\_%' AND p.prosecdef
               AND (has_function_privilege('platform_app', p.oid, 'EXECUTE') OR NOT has_function_privilege('backoffice_app', p.oid, 'EXECUTE'))
            """));

        // The helper that hides what an open session drew ahead: no definer of its own, run inside the reader's functions alone.
        Assert.False(await db.ScalarAsync<bool>("SELECT prosecdef FROM pg_proc WHERE oid = 'game.slot_admin_seen(jsonb)'::regprocedure"));
        Assert.True(await db.ScalarAsync<bool>("SELECT has_function_privilege('admin_board_reader', 'game.slot_admin_seen(jsonb)', 'EXECUTE')"));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_function_privilege('backoffice_app', 'game.slot_admin_seen(jsonb)', 'EXECUTE')"));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_function_privilege('platform_app', 'game.slot_admin_seen(jsonb)', 'EXECUTE')"));
    }

    /// <summary>
    /// Kim Cương spun by a person and by a bot: its tile tells today's money as the raw rows add it up (the bot's apart), and the live list
    /// shows the person alone.
    /// </summary>
    [Fact]
    public async Task The_overview_and_live_tell_today_as_the_rows_do()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var spinner = await h.PlayerAsync();
        for (var i = 0; i < 6; i++)
        {
            Assert.NotNull((await h.SpinAsync(spinner, SlotMachines.KimCuongAnyTwoGid)).Taken);
        }

        var bot = await h.BotAsync();
        await h.ExecAsync($"INSERT INTO game.slot_bots (game_id, enabled, changed_by) VALUES ({SlotMachines.KimCuongAnyTwoGid}, true, 'the tests')");
        await h.BotSpinAsync(bot, SlotMachines.KimCuongAnyTwoGid, contribution: 11);

        using var overview = JsonDocument.Parse(await h.Section.OverviewAsync(Ct));
        var tiles = overview.RootElement.GetProperty("games").EnumerateArray().ToDictionary(t => t.GetProperty("gameId").GetInt32());
        // Every game with a pool: Mini Poker, Kim Cương AnyTwo (2202, V571), Thần Tài WildPops (2204, V608), Mèo Tài Lộc (605, V860) and
        // Tây Du Ký (606, V870), The Witcher (620, V960), Ăn Khế Trả Vàng (624, V1025), Sơn Tinh Thuỷ Tinh (625, V1030), Nhịp Điệu Sân Cỏ
        // (631, V1060), and the sixteen V732 took the switches of, whose pools stay until step 4 — closed. The harness opens 199 and 2202.
        // A cc30 version is ONE tile however many pools it keeps.
        Assert.Equal(25, tiles.Count);
        Assert.True(tiles[199].GetProperty("open").GetBoolean());
        Assert.True(tiles[2202].GetProperty("open").GetBoolean());
        Assert.False(tiles[2204].GetProperty("open").GetBoolean());
        Assert.False(tiles[606].GetProperty("open").GetBoolean());
        Assert.False(tiles[620].GetProperty("open").GetBoolean());
        Assert.False(tiles[624].GetProperty("open").GetBoolean());
        Assert.False(tiles[625].GetProperty("open").GetBoolean());
        Assert.False(tiles[631].GetProperty("open").GetBoolean());
        Assert.False(tiles[421].GetProperty("open").GetBoolean());
        Assert.False(tiles[202].GetProperty("open").GetBoolean());

        var kimCuong = tiles[SlotMachines.KimCuongAnyTwoGid];
        Assert.Equal("spin", kimCuong.GetProperty("family").GetString());
        var people = kimCuong.GetProperty("people");
        var raw = await h.Db.ScalarAsync<string>(
            $"""
            SELECT count(*) || ' ' || sum(CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END) || ' ' || sum(s.won + s.bonus_won + s.jackpot_won)
              FROM game.slot_spin AS s JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
             WHERE s.game_id = {SlotMachines.KimCuongAnyTwoGid}
            """);
        Assert.Equal(raw, $"{people.GetProperty("plays").GetInt64()} {people.GetProperty("bet").GetInt64()} {people.GetProperty("paid").GetInt64()}");
        Assert.Equal(1, people.GetProperty("players").GetInt32());
        Assert.Equal(1, kimCuong.GetProperty("bots").GetProperty("plays").GetInt32());
        Assert.Equal(1, kimCuong.GetProperty("playing").GetInt32());
        Assert.Equal(3, kimCuong.GetProperty("pools").GetProperty("count").GetInt32());

        using var live = JsonDocument.Parse(await h.Section.LiveAsync(Ct));
        var players = live.RootElement.GetProperty("live").GetProperty("players").EnumerateArray().ToList();
        var mine = Assert.Single(players);
        Assert.Equal(spinner.Test.Id, mine.GetProperty("playerId").GetInt64());
        Assert.Equal(1, live.RootElement.GetProperty("live").GetProperty("botsByGame").GetProperty("2202").GetInt32());
        Assert.Equal(6, mine.GetProperty("recent").GetArrayLength());
        Assert.Equal(6, mine.GetProperty("day").GetProperty("plays").GetInt32());
    }

    /// <summary>
    /// The history (V471): a page of today's spins filtered by game, player and pop; one spin as its row says.
    /// </summary>
    [Fact]
    public async Task The_history_lists_the_plays_and_replays_a_spin()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var spinner = await h.PlayerAsync();
        var spins = new List<long>();
        for (var i = 0; i < 3; i++)
        {
            spins.Add((await h.SpinAsync(spinner, SlotMachines.KimCuongAnyTwoGid)).Taken!.SpinId);
        }

        var other = await h.PlayerAsync();
        Assert.NotNull((await h.SpinAsync(other, MiniPokerMachine.Gid)).Taken);
        var today = h.Section.Today;

        using (var all = JsonDocument.Parse(await h.Section.PlaysAsync(today, today, null, null, null, null, false, false, null, 0, 50, Ct)))
        {
            var page = all.RootElement.GetProperty("page");
            Assert.Equal(4, page.GetProperty("total").GetInt32());
            var lines = page.GetProperty("lines").EnumerateArray().ToList();
            Assert.Equal(["spin", "spin", "spin", "spin"], lines.Select(l => l.GetProperty("family").GetString()));
            Assert.Equal(spins.AsEnumerable().Reverse(), lines.Skip(1).Select(l => l.GetProperty("id").GetInt64()));
            Assert.Equal(MiniPokerMachine.Gid, lines[0].GetProperty("gameId").GetInt16());
        }

        using (var mine = JsonDocument.Parse(await h.Section.PlaysAsync(today, today, [SlotMachines.KimCuongAnyTwoGid], spinner.Username, 100, 1, false, false, null, 0, 50, Ct)))
        {
            Assert.Equal(3, mine.RootElement.GetProperty("page").GetProperty("total").GetInt32());
        }

        using (var none = JsonDocument.Parse(await h.Section.PlaysAsync(today, today, [SlotMachines.KimCuongAnyTwoGid], other.Username, null, null, false, false, null, 0, 50, Ct)))
        {
            Assert.Equal(0, none.RootElement.GetProperty("page").GetProperty("total").GetInt32());
        }

        using (var spin = JsonDocument.Parse((await h.Section.SpinAsync(spins[0], Ct))!))
        {
            Assert.Equal(
                await h.Db.ScalarAsync<string>($"SELECT array_to_string(symbols, ',') FROM game.slot_spin WHERE id = {spins[0]}"),
                string.Join(',', spin.RootElement.GetProperty("symbols").EnumerateArray().Select(x => x.GetInt32())));
            Assert.Equal(JsonValueKind.Null, spin.RootElement.GetProperty("gamble").ValueKind);
        }

        Assert.Null(await h.Section.SpinAsync(-1, Ct));
    }

    /// <summary>
    /// The statistics (V473) of a span: a built past day read from its summary, today from its raw rows, each the sum of its raw rows; and the
    /// players of today, the most put in first, one of them game by game.
    /// </summary>
    [Fact]
    public async Task The_statistics_read_a_built_day_from_its_summary_and_today_from_its_rows_and_both_are_the_rows_sums()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var past = await h.PlayerAsync();
        for (var i = 0; i < 3; i++)
        {
            Assert.NotNull((await h.SpinAsync(past, SlotMachines.KimCuongAnyTwoGid)).Taken);
        }

        var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
        var today = h.Section.Today;
        var day = today.AddDays(-3);
        var at = (calendar.StartOf(day) + TimeSpan.FromHours(3)).UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        await h.ExecAsync($"UPDATE game.slot_spin SET created_at = '{at}'");
        var pastBet = await h.Db.ScalarAsync<long>("SELECT sum(total_bet)::bigint FROM game.slot_spin");
        var pastPaid = await h.Db.ScalarAsync<long>("SELECT sum(won + bonus_won + jackpot_won)::bigint FROM game.slot_spin");
        var builder = new SlotDayBuilder(h.Db.App, calendar, TimeProvider.System, NullLogger<SlotDayBuilder>.Instance);
        Assert.NotNull(await builder.BuildAsync(day, calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), Ct));

        var now = await h.PlayerAsync();
        for (var i = 0; i < 2; i++)
        {
            Assert.NotNull((await h.SpinAsync(now, SlotMachines.KimCuongAnyTwoGid)).Taken);
        }

        var nowBet = await h.Db.ScalarAsync<long>($"SELECT sum(total_bet)::bigint FROM game.slot_spin WHERE player_id = {now.Test.Id}");
        var nowPaid = await h.Db.ScalarAsync<long>($"SELECT sum(won + bonus_won + jackpot_won)::bigint FROM game.slot_spin WHERE player_id = {now.Test.Id}");

        using var stats = JsonDocument.Parse(await h.Section.StatsAsync(day, today, [SlotMachines.KimCuongAnyTwoGid], Ct));
        var days = stats.RootElement.GetProperty("stats").GetProperty("days").EnumerateArray().ToDictionary(d => d.GetProperty("day").GetString()!);
        var built = days[day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)];
        Assert.Equal("built", built.GetProperty("kind").GetString());
        Assert.Equal((3, pastBet, pastPaid), (built.GetProperty("people").GetProperty("plays").GetInt32(), built.GetProperty("people").GetProperty("bet").GetInt64(), built.GetProperty("people").GetProperty("paid").GetInt64()));
        var raw = days[today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)];
        Assert.Equal("raw", raw.GetProperty("kind").GetString());
        Assert.Equal((2, nowBet, nowPaid), (raw.GetProperty("people").GetProperty("plays").GetInt32(), raw.GetProperty("people").GetProperty("bet").GetInt64(), raw.GetProperty("people").GetProperty("paid").GetInt64()));
        var game = stats.RootElement.GetProperty("stats").GetProperty("games").EnumerateArray().Single(g => !g.GetProperty("bot").GetBoolean());
        Assert.Equal((5, pastBet + nowBet), (game.GetProperty("plays").GetInt32(), game.GetProperty("bet").GetInt64()));

        using var players = JsonDocument.Parse(await h.Section.PlayersAsync(today, today, null, 0, 50, Ct));
        var lines = players.RootElement.GetProperty("page").GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal([now.Test.Id], lines.Select(l => l.GetProperty("playerId").GetInt64()));
        Assert.Equal(nowBet, lines[0].GetProperty("bet").GetInt64());

        using var one = JsonDocument.Parse((await h.Section.PlayerAsync(now.Test.Id, today, today, Ct))!);
        Assert.Equal([(int)SlotMachines.KimCuongAnyTwoGid], one.RootElement.GetProperty("games").EnumerateArray().Select(g => g.GetProperty("gameId").GetInt32()));
        Assert.Null(await h.Section.PlayerAsync(-1, today, today, Ct));
    }

    /// <summary>
    /// The operations (V474) tell an operator's order waiting and no session open; the jackpots tell every pool there is.
    /// </summary>
    [Fact]
    public async Task The_operations_tell_the_order_waiting_and_the_jackpots_every_pool()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var waiter = await h.PlayerAsync();
        await h.ExecAsync($"INSERT INTO game.slot_force (game_id, player_id, symbols, created_by) VALUES ({SlotMachines.KimCuongAnyTwoGid}, {waiter.Test.Id}, NULL, 'the tests')");

        using (var operations = JsonDocument.Parse(await h.Section.OperationsAsync(Ct)))
        {
            var ops = operations.RootElement.GetProperty("operations");
            Assert.Equal(0, ops.GetProperty("sessions").GetProperty("open").GetInt32());
            Assert.Equal([waiter.Username], ops.GetProperty("orders").EnumerateArray().Select(o => o.GetProperty("username").GetString()));
        }

        using (var jackpots = JsonDocument.Parse(await h.Section.JackpotsAsync(h.Section.Today, h.Section.Today, Ct)))
        {
            Assert.Equal(
                await h.Db.ScalarAsync<long>("SELECT (SELECT count(*) FROM game.slot_pool) + (SELECT count(*) FROM game.cc30_slot_pool)"),
                jackpots.RootElement.GetProperty("jackpots").GetProperty("pools").GetArrayLength());
        }
    }

    private sealed record Player(string Username, TestPlayer Test);

    private sealed class Harness : IAsyncDisposable
    {
        private Harness(TestDatabase db)
        {
            Db = db;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
                .Build();
            var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
            Section = new SlotSectionAdmin(Backoffice, calendar, TimeProvider.System);
            Spins = new SlotSpinStore(db.App, db.Ledger, TimeProvider.System, new CryptoRandomSource(), configuration);
            Players = new TaiXiuWorld(db);
        }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public SlotSectionAdmin Section { get; }

        private SlotSpinStore Spins { get; }

        private TaiXiuWorld Players { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture)
        {
            var harness = new Harness(await fixture.CreateDatabaseAsync());
            var switches = new GameSwitchStore(harness.Db.App);
            await switches.SetAsync(MiniPokerMachine.Gid, open: true, "the tests", null, Ct);
            await switches.SetAsync(SlotMachines.KimCuongAnyTwoGid, open: true, "the tests", null, Ct);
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
            await ExecAsync($"UPDATE identity.player SET kind = 2 WHERE id = {bot.Test.Id}");
            return bot;
        }

        public async Task<SlotSpinResult> SpinAsync(Player player, short game) =>
            await Spins.SpinAsync(new SlotSpinOrder(await Spins.NextSpinIdAsync(Ct), Guid.NewGuid(), game, player.Test.Id, player.Test.LoginId, 100, OneLine), Ct);

        public async Task BotSpinAsync(Player bot, short game, long contribution)
        {
            var spin = new SlotSpinOrder(await Spins.NextSpinIdAsync(Ct), Guid.NewGuid(), game, bot.Test.Id, bot.Test.LoginId, 100, OneLine, new SlotBotTerms(contribution));
            Assert.NotNull((await Spins.SpinAsync(spin, Ct)).Taken);
        }

        /// <summary>A statement as the cluster's admin, that must touch a row.</summary>
        public async Task ExecAsync(string sql)
        {
            await using var command = Db.Admin.CreateCommand(sql);
            Assert.True(await command.ExecuteNonQueryAsync(Ct) >= 1);
        }

        public async ValueTask DisposeAsync()
        {
            await Backoffice.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
