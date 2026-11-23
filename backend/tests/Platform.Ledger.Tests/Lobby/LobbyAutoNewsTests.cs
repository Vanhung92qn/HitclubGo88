using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Backoffice;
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
        var now = new DateTimeOffset(2026, 11, 23, 5, 0, 0, TimeSpan.Zero);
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

    // ---------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------

    private static Platform.Core.Time.BusinessCalendar BusinessCalendarOf() =>
        Platform.Core.Time.BusinessCalendar.FromTimeZoneId(Platform.Core.Time.BusinessCalendar.DefaultTimeZoneId);

    private static LobbyAutoNewsService Service(TestDatabase db, DateTimeOffset now) =>
        new(new LobbyNews(db.App), new LobbyAutoNewsStore(db.App), new FakeTimeProvider(now), NullLogger<LobbyAutoNewsService>.Instance);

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
        await LobbyNews.PublishAutoAsync(connection, transaction, title, "nội dung", null, "auto", autoRetractAt, Ct);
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
}
