using Games.Slots;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The automatic lobby news (News &amp; Mail lane, Phase 2b/2d/2e; V481) against real PostgreSQL: a jackpot pop becomes one news
/// exactly once (its marker), the admin's news is always kept in the 20-slot window at read time, automatic news self-retracts, the
/// jackpot news is thresholded, time-windowed, rate-limited and off by default, and an order that fails too many times is refused.
/// </summary>
public sealed class LobbyAutoNewsTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---------------------------------------------------------------------------------------------------
    // 2d — admin news always kept, automatic news self-retracts
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_admin_news_fills_the_window_first_and_the_automatic_news_fills_the_rest()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var news = new LobbyNews(db.App);

        for (var i = 0; i < 15; i++)
        {
            await news.PublishAsync($"admin {i}", "nội dung", null, "owner", Ct);
        }

        for (var i = 0; i < 10; i++)
        {
            await PublishAutoAsync(db, $"auto {i}", DateTimeOffset.UtcNow.AddHours(12));
        }

        var shown = await news.ReadShownAsync(Ct);
        Assert.Equal(20, shown.Count);
        Assert.Equal(15, shown.Count(n => n.Title.StartsWith("admin", StringComparison.Ordinal))); // every admin item is kept
        Assert.Equal(5, shown.Count(n => n.Title.StartsWith("auto", StringComparison.Ordinal)));    // the rest are the newest automatic
    }

    [Fact]
    public async Task Twenty_admin_news_leave_no_room_for_automatic_news()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var news = new LobbyNews(db.App);
        for (var i = 0; i < 20; i++)
        {
            await news.PublishAsync($"admin {i}", "nội dung", null, "owner", Ct);
        }

        await PublishAutoAsync(db, "auto khuyến mãi", DateTimeOffset.UtcNow.AddHours(12));

        var shown = await news.ReadShownAsync(Ct);
        Assert.Equal(20, shown.Count);
        Assert.DoesNotContain(shown, n => n.Title.StartsWith("auto", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Expired_automatic_news_is_swept_and_leaves_the_view()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var news = new LobbyNews(db.App);
        // The real clock, not a fixed date: the shown list also hides expired items by the database's own clock (clock_timestamp()),
        // so a fixed "now" turned this test red once the real day passed it.
        var now = DateTimeOffset.UtcNow;
        await PublishAutoAsync(db, "auto cũ", now.AddHours(-1));   // already due
        await PublishAutoAsync(db, "auto mới", now.AddHours(1));   // still live

        Assert.Equal(1, await news.RetractExpiredAutoAsync(now, Ct));

        var shown = await news.ReadShownAsync(Ct);
        Assert.DoesNotContain(shown, n => n.Title == "auto cũ");
        Assert.Contains(shown, n => n.Title == "auto mới");
    }

    // ---------------------------------------------------------------------------------------------------
    // 2b — jackpot news
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_pop_becomes_one_jackpot_news_and_never_a_second_one()
    {
        // The marker is the exactly-once guarantee: dropping its PK turns the re-run assertion RED.
        await using var db = await fixture.CreateDatabaseAsync();
        var now = new DateTimeOffset(2026, 11, 23, 5, 0, 0, TimeSpan.Zero);
        await SetSettingsAsync(db, jackpotOn: true, perHour: 6);
        await PopAsync(db, code: 16, amount: 2_000_000_000, decidedAt: now.AddHours(-1)); // Bầu Cua

        var service = Service(db, now);
        Assert.Equal(1, await service.PassAsync(Ct));
        Assert.Equal(0, await service.PassAsync(Ct)); // the marker stops a second news.

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.news WHERE auto_retract_at IS NOT NULL"));
        Assert.Equal("Nổ hũ lớn!|Bầu Cua vừa nổ hũ 2 tỷ! Chúc mừng người chơi may mắn.",
            await db.ScalarAsync<string>("SELECT title || '|' || content FROM lobby.news WHERE auto_retract_at IS NOT NULL"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_jackpot_news"));
    }

    /// <summary>
    /// The Hitclub and Go88 jackpots' pops are news too, naming the game as its client shows it (the lead, 2026-12-18): their codes were
    /// unknown, so a pop of theirs — Go88's Tài Xỉu popped three times — had no news.
    /// </summary>
    [Theory]
    [InlineData(100, "Tài Xỉu")]
    [InlineData(601, "Bát Môn")]
    [InlineData(602, "Tam Quốc Đại Chiến")]
    [InlineData(2012, "Bầu Cua")]
    [InlineData(2506, "Aviator")]
    public async Task A_hitclub_and_go88_jackpots_pop_is_news_naming_its_game(int code, string game)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var now = new DateTimeOffset(2026, 12, 18, 21, 0, 0, TimeSpan.Zero);
        await SetSettingsAsync(db, jackpotOn: true, perHour: 6);
        await PopAsync(db, code, amount: 2_000_000_000, decidedAt: now.AddHours(-1));

        Assert.Equal(1, await Service(db, now).PassAsync(Ct));
        Assert.Equal($"Nổ hũ lớn!|{game} vừa nổ hũ 2 tỷ! Chúc mừng người chơi may mắn.",
            await db.ScalarAsync<string>("SELECT title || '|' || content FROM lobby.news WHERE auto_retract_at IS NOT NULL"));
    }

    [Fact]
    public async Task Jackpot_news_is_off_by_default_and_respects_the_threshold_window_and_rate()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var now = new DateTimeOffset(2026, 11, 23, 5, 0, 0, TimeSpan.Zero);
        await PopAsync(db, code: 16, amount: 2_000_000_000, decidedAt: now.AddHours(-1));

        // Off by default.
        Assert.Equal(0, await Service(db, now).PassAsync(Ct));

        // On, but a higher threshold and a stale + a below-threshold pop are ignored.
        await SetSettingsAsync(db, jackpotOn: true, perHour: 6, threshold: 100_000_000);
        await PopAsync(db, code: 12, amount: 40_000_000, decidedAt: now.AddHours(-1));  // below threshold
        await PopAsync(db, code: 506, amount: 1_000_000_000, decidedAt: now.AddDays(-2)); // stale
        Assert.Equal(1, await Service(db, now).PassAsync(Ct)); // only the 2 tỷ Bầu Cua, which is ≥ 100M and recent
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_jackpot_news"));
    }

    [Fact]
    public async Task The_per_hour_rate_limits_how_many_jackpot_news_a_pass_publishes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var now = new DateTimeOffset(2026, 11, 23, 5, 0, 0, TimeSpan.Zero);
        await SetSettingsAsync(db, jackpotOn: true, perHour: 2);
        await PopAsync(db, code: 16, amount: 500_000_000, decidedAt: now.AddMinutes(-3));
        await PopAsync(db, code: 506, amount: 600_000_000, decidedAt: now.AddMinutes(-2));
        await PopAsync(db, code: 12, amount: 700_000_000, decidedAt: now.AddMinutes(-1));

        Assert.Equal(2, await Service(db, now).PassAsync(Ct)); // only two this hour.
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_jackpot_news"));
    }

    // ---------------------------------------------------------------------------------------------------
    // 2c-A — virtual jackpot news (the pops each game's own history popup shows)
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_virtual_pop_becomes_one_jackpot_news_and_never_a_second()
    {
        // The marker (game.lobby_virtual_jackpot_news) is the exactly-once guarantee: dropping its PK turns the re-run assertion RED.
        await using var db = await fixture.CreateDatabaseAsync();
        var names = await SeedCrowdNamesAsync(db, 30);
        const short gid = 199; // Mini Poker — its pools are the migrations' own.
        await EnableOnlyBoardAsync(db, gid);
        var pools = await PoolsAsync(db, gid);
        Assert.NotEmpty(pools);
        await SetSettingsAsync(db, jackpotOn: true, perHour: 20, threshold: 1); // not tied to the pools' seeds

        // A virtual pop is a deterministic function of (game, day): find one the way the history popup builds it, and set now just after.
        var pop = VirtualPopInDay(gid, pools, names);
        var now = pop.At.AddMinutes(5); // inside the 1 h window.

        var service = Service(db, now);
        var published = await service.PassAsync(Ct);
        Assert.True(published >= 1);
        Assert.Equal(0, await service.PassAsync(Ct)); // the marker stops a second news for the same pops.

        // Every automatic news here is a virtual jackpot news (source 2), none a real one (source 1), and one names the game.
        Assert.Equal((long)published, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.news WHERE source = 2"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.news WHERE source = 1"));
        Assert.Equal((long)published, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_virtual_jackpot_news"));
        Assert.True(await db.ScalarAsync<long>("SELECT count(*) FROM lobby.news WHERE content LIKE '%Mini Poker%'") >= 1);
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.lobby_virtual_jackpot_news WHERE game_id = {gid} AND pop_key = {pop.At.UtcTicks}"));
    }

    [Fact]
    public async Task The_admin_preview_says_each_items_source()
    {
        // Items live by the real clock: the preview hides expired automatic items by the database's own clock.
        await using var db = await fixture.CreateDatabaseAsync();
        await new LobbyNews(db.App).PublishAsync("tin admin", "nội dung", null, "owner", Ct);
        await using (var connection = await db.App.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            var until = DateTimeOffset.UtcNow.AddHours(12);
            await LobbyNews.PublishAutoAsync(connection, transaction, "nổ hũ thật", "c", null, "auto-jackpot", until, LobbyAutoNewsStore.RealJackpotSource, Ct);
            await LobbyNews.PublishAutoAsync(connection, transaction, "nổ hũ ảo", "c", null, "auto-jackpot", until, LobbyAutoNewsStore.VirtualJackpotSource, Ct);
            await transaction.CommitAsync(Ct);
        }

        var list = (await AdminListAsync(db)).Replace(" ", "", StringComparison.Ordinal);
        Assert.Contains("\"title\":\"tinadmin\"", list, StringComparison.Ordinal);
        foreach (var source in new[] { "\"source\":0", "\"source\":1", "\"source\":2" })
        {
            Assert.Contains(source, list, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task No_virtual_news_above_the_threshold_or_with_the_board_off()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var names = await SeedCrowdNamesAsync(db, 30);
        const short gid = 199;
        await EnableOnlyBoardAsync(db, gid);
        var pop = VirtualPopInDay(gid, await PoolsAsync(db, gid), names);
        var now = pop.At.AddMinutes(5);

        // The board is on and the pops are recent, but the threshold is above every amount: nothing announced.
        await SetSettingsAsync(db, jackpotOn: true, perHour: 20, threshold: 1_000_000_000_000);
        Assert.Equal(0, await Service(db, now).PassAsync(Ct));

        // Any amount clears the threshold, but every board is off: nothing to read.
        await SetSettingsAsync(db, jackpotOn: true, perHour: 20, threshold: 1);
        await using (var off = db.Admin.CreateCommand("UPDATE game.slot_virtual_board SET enabled = false"))
        {
            await off.ExecuteNonQueryAsync(Ct);
        }

        Assert.Equal(0, await Service(db, now).PassAsync(Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_virtual_jackpot_news"));
    }

    [Fact]
    public async Task The_source_never_disagrees_with_auto_retract_at()
    {
        // The admin badge and getTopNews's admin-first pick read the same truth (V482's CHECK): dropping it turns both asserts RED.
        await using var db = await fixture.CreateDatabaseAsync();

        // An automatic (self-retracting) item tagged as an admin one.
        var automaticAsAdmin = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var connection = await db.App.OpenConnectionAsync(Ct);
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await LobbyNews.PublishAutoAsync(connection, transaction, "t", "c", null, "auto", DateTimeOffset.UtcNow.AddHours(1), 0, Ct);
        });
        Assert.Equal(PostgresErrorCodes.CheckViolation, automaticAsAdmin.SqlState);

        // An admin item (kept forever) tagged as a virtual jackpot one.
        await using var command = db.App.CreateCommand("INSERT INTO lobby.news (title, content, published_by, source) VALUES ('t', 'c', 'owner', 2)");
        var adminAsVirtual = await Assert.ThrowsAsync<PostgresException>(async () => await command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, adminAsVirtual.SqlState);
    }

    // ---------------------------------------------------------------------------------------------------
    // 2e — an order refused after too many failures
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task An_order_is_refused_after_the_attempt_limit()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LobbyPostingStore(db.App, BusinessCalendarOf(), NullLogger<LobbyPostingStore>.Instance);
        var id = await OrderAsync(db);

        for (var i = 1; i < LobbyPostingStore.MostAttempts; i++)
        {
            Assert.False(await store.RecordFailureAsync(id, "lỗi", Ct)); // still waiting, attempts climbing
        }

        Assert.True(await store.RecordFailureAsync(id, "đã dừng vì lỗi lặp lại", Ct)); // the limit: refused
        Assert.Equal($"3 {LobbyPostingStore.MostAttempts} đã dừng vì lỗi lặp lại",
            await db.ScalarAsync<string>($"SELECT status || ' ' || attempts || ' ' || note FROM game.lobby_post_order WHERE id = {id}"));
        Assert.False(await store.RecordFailureAsync(id, "lỗi", Ct)); // already ended: nothing changes
    }

    [Fact]
    public async Task The_admin_saves_the_auto_news_settings_through_its_function()
    {
        // The admin host's own path (backoffice_app → the SECURITY DEFINER setter of news_mail_writer, with its audit row): the one the
        // page's "Lưu cài đặt" takes. A setter whose role cannot read the row it updates fails here, not on the owner's first click.
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var actor = await AdminUserAsync(db);

        Assert.True(await new LobbyPostingAdmin(backoffice).SetAutoNewsSettingsAsync(true, 60_000_000, 4, true, 24, actor, "owner", null, Ct));
        Assert.Equal("t 60000000 4 t 24 admin:owner", await db.ScalarAsync<string>(
            "SELECT jackpot_news_on::text::char || ' ' || jackpot_threshold || ' ' || jackpot_per_hour || ' ' || golden_board_on::text::char || ' ' || auto_retract_hours || ' ' || updated_by FROM game.lobby_auto_news_settings"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'lobby.auto_news.settings'"));
    }

    // ---------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static BusinessCalendar BusinessCalendarOf() => Calendar;

    private static LobbyAutoNewsService Service(TestDatabase db, DateTimeOffset now)
    {
        var time = new FakeTimeProvider(now);
        var golden = new LobbyGoldenBoardStore(db.App, new Platform.Infrastructure.Games.TaiXiu.TaiXiuRankingStore(db.App), new GameHistory(db.App));
        return new(new LobbyNews(db.App), new LobbyAutoNewsStore(db.App), new SlotVirtualBoards(db.App, time, Calendar), golden, Calendar, time,
            NullLogger<LobbyAutoNewsService>.Instance);
    }

    private static NpgsqlDataSource Backoffice(TestDatabase db) => NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));

    private static async Task<long> OrderAsync(TestDatabase db)
    {
        await using var backoffice = Backoffice(db);
        var actor = await AdminUserAsync(db);
        var ordered = await new LobbyPostingAdmin(backoffice).OrderPublishNewsAsync(Guid.NewGuid(), "t", "c", null, actor, "owner", null, Ct);
        return ordered.Id!.Value;
    }

    private static async Task PublishAutoAsync(TestDatabase db, string title, DateTimeOffset autoRetractAt)
    {
        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await LobbyNews.PublishAutoAsync(connection, transaction, title, "nội dung", null, "auto", autoRetractAt, LobbyAutoNewsStore.RealJackpotSource, Ct);
        await transaction.CommitAsync(Ct);
    }

    private static async Task SetSettingsAsync(TestDatabase db, bool jackpotOn, int perHour, long threshold = 50_000_000)
    {
        await using var command = db.Admin.CreateCommand(
            "UPDATE game.lobby_auto_news_settings SET jackpot_news_on = $1, jackpot_per_hour = $2, jackpot_threshold = $3 WHERE only_row");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = jackpotOn });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = perHour });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = threshold });
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static long _round;

    private static async Task PopAsync(TestDatabase db, int code, long amount, DateTimeOffset decidedAt)
    {
        await using (var pool = db.Admin.CreateCommand(
            "INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, updated_at) VALUES ($1, $2, 1, 0, now()) ON CONFLICT (game_id) DO NOTHING"))
        {
            pool.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)code });
            pool.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = amount });
            await pool.ExecuteNonQueryAsync(Ct);
        }

        await using var pop = db.Admin.CreateCommand(
            """
            INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, amount, results)
            VALUES ($1, $4, 1, 0, $3, 'test', 2, $3, $2, ARRAY[1,2,3]::smallint[])
            """);
        pop.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)code });
        pop.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = amount });
        pop.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = decidedAt });
        pop.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = Interlocked.Increment(ref _round) });
        await pop.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<long> AdminUserAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand(
            """
            WITH made AS (
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret)
                VALUES ('owner', 'Owner', repeat('h', 20), decode(repeat('00', 40), 'hex'))
                ON CONFLICT (username) DO NOTHING
                RETURNING id)
            SELECT id FROM made UNION ALL SELECT id FROM backoffice.admin_user WHERE username = 'owner' LIMIT 1
            """);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    // The crowd's names (kind 3), in the order of their ids — the same order SlotVirtualBoards reads, so the computed pops line up.
    private static async Task<string[]> SeedCrowdNamesAsync(TestDatabase db, int count)
    {
        var names = new string[count];
        for (var i = 0; i < count; i++)
        {
            var id = 6_000_000_001L + i;
            names[i] = "khach" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            await using var command = db.Admin.CreateCommand(
                """
                INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
                VALUES ($1, 3, 'crowd' || $1, 'khach' || $1, repeat('h', 20), $2, text2ltree($1::text))
                """);
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = id });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = Invite(i) });
            await command.ExecuteNonQueryAsync(Ct);
        }

        return names;
    }

    // Only this game's virtual board on (the migrations seed every slot's pools and boards): no other slot adds news to the window.
    private static async Task EnableOnlyBoardAsync(TestDatabase db, short gid)
    {
        await using (var others = db.Admin.CreateCommand("UPDATE game.slot_virtual_board SET enabled = (game_id = $1)"))
        {
            others.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gid });
            await others.ExecuteNonQueryAsync(Ct);
        }

        await using var mine = db.Admin.CreateCommand(
            "INSERT INTO game.slot_virtual_board (game_id, enabled, changed_by) VALUES ($1, true, 'test') ON CONFLICT (game_id) DO UPDATE SET enabled = true");
        mine.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gid });
        await mine.ExecuteNonQueryAsync(Ct);
    }

    // A game's pools as SlotVirtualBoards reads them: by stake, each one's place its index.
    private static async Task<List<VirtualPool>> PoolsAsync(TestDatabase db, short gid)
    {
        await using var command = db.Admin.CreateCommand($"SELECT stake, seed FROM game.slot_pool WHERE game_id = {gid} ORDER BY stake");
        var pools = new List<VirtualPool>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            pools.Add(new VirtualPool(reader.GetInt64(0), reader.GetInt64(1), pools.Count));
        }

        return pools;
    }

    // The latest virtual pop of the day before 20:00 local, built the same way the game's own history popup builds it (a pop's
    // instant is a deterministic function of game, stake and day — it does not depend on the names).
    private static VirtualWin VirtualPopInDay(short gid, IReadOnlyList<VirtualPool> pools, string[] names)
    {
        var machine = SlotMachines.Of(gid)!;
        var day = Calendar.BusinessDayOf(new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero));
        VirtualName[] crowd = [.. names.Select((name, i) => new VirtualName(6_000_000_001L + i, name, DateTimeOffset.MinValue))];
        var pops = pools.SelectMany(pool => SlotVirtualBoard.Pops(machine, pool, crowd, day, Calendar.StartOf));
        return pops.Where(pop => pop.At <= Calendar.StartOf(day).AddHours(20)).MaxBy(pop => pop.At)!;
    }

    private static async Task<string> AdminListAsync(TestDatabase db)
    {
        await using var backoffice = Backoffice(db);
        return await new LobbyPostingAdmin(backoffice).NewsInViewAsync(Ct);
    }

    private static string Invite(int i) => "cd" + i.ToString("000000", System.Globalization.CultureInfo.InvariantCulture).Replace('0', 'b').Replace('1', 'c');
}
