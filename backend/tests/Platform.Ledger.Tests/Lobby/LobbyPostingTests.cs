using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The admin's news and mail (V480; docs/HOP-DONG-TAI-KHOAN-SANH.md §3) against real PostgreSQL, as the real roles: the admin host
/// (backoffice_app) writes an order or a schedule through a SECURITY DEFINER function and NEVER the lobby schema; the worker (the
/// runtime role) carries it out through LobbyNews/LobbyMailbox in ONE transaction, with the order answered in it. A mail send is one
/// mail per (order, player) by its UNIQUE delivery marker (resumable, never twice); a scheduled publish is one news per (schedule,
/// slot) by its UNIQUE fire marker, keeping only one shown copy; a missed fire past its grace is recorded skipped, not backfilled.
/// </summary>
public sealed class LobbyPostingTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // ---------------------------------------------------------------------------------------------------
    // News: publish, retract, idempotency, the boundary
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_publish_order_puts_one_news_in_view_and_the_order_says_done()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new LobbyPostingAdmin(backoffice);
        var actor = await AdminUserAsync(db);

        var ordered = await admin.OrderPublishNewsAsync(Guid.NewGuid(), "GÓC CẢNH BÁO", "Nội dung tin", "https://x", actor, "owner", null, Ct);
        Assert.Equal(LobbyPostResultKind.Ordered, ordered.Result);
        var id = ordered.Id!.Value;

        await DrainOrdersAsync(Store(db));

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.news WHERE retracted_at IS NULL"));
        Assert.Equal("GÓC CẢNH BÁO|Nội dung tin|https://x|admin:owner",
            await db.ScalarAsync<string>("SELECT title || '|' || content || '|' || url || '|' || published_by FROM lobby.news"));
        var newsId = await db.ScalarAsync<long>("SELECT id FROM lobby.news");
        Assert.Equal($"2 {newsId}", await OrderRowAsync(db, id));
        // Audited.
        Assert.Equal("lobby.news.publish", await db.ScalarAsync<string>("SELECT action FROM audit.event WHERE action = 'lobby.news.publish'"));
    }

    [Fact]
    public async Task The_same_request_is_one_order_and_another_content_is_a_conflict()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new LobbyPostingAdmin(backoffice);
        var actor = await AdminUserAsync(db);
        var request = Guid.NewGuid();

        var first = await admin.OrderPublishNewsAsync(request, "Tiêu đề", "Nội dung", null, actor, "owner", null, Ct);
        var again = await admin.OrderPublishNewsAsync(request, "Tiêu đề", "Nội dung", null, actor, "owner", null, Ct);
        Assert.Equal(first.Id, again.Id); // the same order.

        var conflict = await admin.OrderPublishNewsAsync(request, "Tiêu đề KHÁC", "Nội dung", null, actor, "owner", null, Ct);
        Assert.Equal(LobbyPostResultKind.Conflict, conflict.Result);
        Assert.Null(conflict.Id);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_post_order"));
    }

    [Fact]
    public async Task A_retract_order_hides_the_news_and_a_news_not_in_view_ends_with_a_note()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new LobbyPostingAdmin(backoffice);
        var actor = await AdminUserAsync(db);
        var store = Store(db);

        var published = await admin.OrderPublishNewsAsync(Guid.NewGuid(), "Tin", "Nội dung", null, actor, "owner", null, Ct);
        await DrainOrdersAsync(store);
        var newsId = await db.ScalarAsync<long>("SELECT id FROM lobby.news");

        var retract = await admin.OrderRetractNewsAsync(Guid.NewGuid(), newsId, actor, "owner", null, Ct);
        await DrainOrdersAsync(store);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.news WHERE retracted_at IS NULL"));
        Assert.Equal("2 ", await OrderRowAsync(db, retract.Id!.Value));

        // Retracting it again is carried out with a note (nothing in view), not an error.
        var twice = await admin.OrderRetractNewsAsync(Guid.NewGuid(), newsId, actor, "owner", null, Ct);
        await DrainOrdersAsync(store);
        Assert.Equal("2 ", await OrderRowAsync(db, twice.Id!.Value));
        Assert.Equal("Tin không còn hiển thị (đã thu hồi hoặc không tồn tại).",
            await db.ScalarAsync<string>($"SELECT note FROM game.lobby_post_order WHERE id = {twice.Id!.Value}"));
    }

    [Fact]
    public async Task The_news_in_view_is_the_newest_twenty()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new LobbyPostingAdmin(backoffice);
        var actor = await AdminUserAsync(db);
        var store = Store(db);
        for (var i = 1; i <= 22; i++)
        {
            await admin.OrderPublishNewsAsync(Guid.NewGuid(), $"tin {i}", "nội dung", null, actor, "owner", null, Ct);
            await DrainOrdersAsync(store);
        }

        Assert.Equal(22L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.news WHERE retracted_at IS NULL"));
        // The client's list and the admin preview both cap at twenty (a twenty-first breaks the popup).
        Assert.Equal(20, (await new LobbyNews(db.App).ReadShownAsync(Ct)).Count);
    }

    [Fact]
    public async Task The_admin_host_cannot_write_the_lobby_directly()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);

        // backoffice_app may EXECUTE the functions, but has no grant on the lobby schema itself (V030: it never touches the lobby).
        await using var news = backoffice.CreateCommand("INSERT INTO lobby.news (title, content, published_by) VALUES ('x', 'y', 'owner')");
        var denied = await Assert.ThrowsAsync<PostgresException>(() => news.ExecuteNonQueryAsync(Ct));
        Assert.Equal("42501", denied.SqlState); // insufficient_privilege

        await using var mail = backoffice.CreateCommand("INSERT INTO game.lobby_post_order (request_id, kind, title, content, created_by) VALUES (gen_random_uuid(), 1, 'x', 'y', 'owner')");
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => mail.ExecuteNonQueryAsync(Ct))).SqlState);
    }

    // ---------------------------------------------------------------------------------------------------
    // Mail: a list, all the people, exactly once
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_list_mail_reaches_each_named_player_once_and_reports_names_no_player_has()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new LobbyPostingAdmin(backoffice);
        var actor = await AdminUserAsync(db);
        var players = new TaiXiuWorld(db);
        var (a, b) = (await players.PlayerAsync(0, Ct), await players.PlayerAsync(0, Ct));

        var ordered = await admin.OrderSendMailAsync(
            Guid.NewGuid(), "Thông báo", "Nội dung thư", LobbyPostingStore.AudienceList, [$"user{a.Id}", $"user{b.Id}", "nobody123"], actor, "owner", null, Ct);
        await DrainOrdersAsync(Store(db));

        Assert.Equal(1L, await MailCountAsync(db, a.Id));
        Assert.Equal(1L, await MailCountAsync(db, b.Id));
        Assert.Equal("Hệ thống|Thông báo|Nội dung thư|admin:owner",
            await db.ScalarAsync<string>($"SELECT sender || '|' || title || '|' || content || '|' || sent_by FROM lobby.mail WHERE player_id = {a.Id}"));
        var id = ordered.Id!.Value;
        Assert.Equal("2 ", await OrderRowAsync(db, id));
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lobby_mail_delivery WHERE order_id = {id} AND mail_id IS NOT NULL"));
        Assert.Equal("nobody123", await db.ScalarAsync<string>($"SELECT array_to_string(not_found, ',') FROM game.lobby_post_order WHERE id = {id}"));
    }

    [Fact]
    public async Task A_mail_to_all_reaches_the_people_but_never_a_bot_or_a_crowd_name()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new LobbyPostingAdmin(backoffice);
        var actor = await AdminUserAsync(db);
        var players = new TaiXiuWorld(db);
        var (a, b) = (await players.PlayerAsync(0, Ct), await players.PlayerAsync(0, Ct));
        var bot = await OtherKindAsync(db, 7_000_000_001, 2, "bbbbbbbb");
        var crowd = await OtherKindAsync(db, 7_000_000_002, 3, "cccccccc");

        var ordered = await admin.OrderSendMailAsync(Guid.NewGuid(), "Khuyến mãi", "Nội dung", LobbyPostingStore.AudienceAll, null, actor, "owner", null, Ct);
        await DrainOrdersAsync(Store(db));

        Assert.Equal(1L, await MailCountAsync(db, a.Id));
        Assert.Equal(1L, await MailCountAsync(db, b.Id));
        Assert.Equal(0L, await MailCountAsync(db, bot));
        Assert.Equal(0L, await MailCountAsync(db, crowd));
        Assert.Equal("2 ", await OrderRowAsync(db, ordered.Id!.Value));
    }

    [Fact]
    public async Task A_send_run_again_delivers_no_duplicate_mail()
    {
        // The delivery marker is the exactly-once guarantee: dropping its UNIQUE (order_id, player_id) turns this test RED.
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new LobbyPostingAdmin(backoffice);
        var actor = await AdminUserAsync(db);
        var players = new TaiXiuWorld(db);
        var (a, b) = (await players.PlayerAsync(0, Ct), await players.PlayerAsync(0, Ct));
        var store = Store(db);

        var ordered = await admin.OrderSendMailAsync(Guid.NewGuid(), "Thư", "Nội dung", LobbyPostingStore.AudienceAll, null, actor, "owner", null, Ct);
        await DrainOrdersAsync(store);
        var id = ordered.Id!.Value;

        // A crash where the mail committed but the order was never finalized: the worker finds it to carry out again.
        await ExecuteAsync(db, $"UPDATE game.lobby_post_order SET status = 1, done_at = NULL WHERE id = {id}");
        await DrainOrdersAsync(store);

        Assert.Equal(1L, await MailCountAsync(db, a.Id)); // not two.
        Assert.Equal(1L, await MailCountAsync(db, b.Id));
        Assert.Equal("2 ", await OrderRowAsync(db, id));
    }

    // ---------------------------------------------------------------------------------------------------
    // Recalling a mail send (V832)
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_recall_hides_every_mail_of_its_send_and_leaves_the_other_mails_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new LobbyPostingAdmin(backoffice);
        var actor = await AdminUserAsync(db);
        var players = new TaiXiuWorld(db);
        var (a, b) = (await players.PlayerAsync(0, Ct), await players.PlayerAsync(0, Ct));
        var store = Store(db);

        var sent = await admin.OrderSendMailAsync(Guid.NewGuid(), "Nhầm", "Gửi nhầm", LobbyPostingStore.AudienceAll, null, actor, "owner", null, Ct);
        var kept = await admin.OrderSendMailAsync(Guid.NewGuid(), "Giữ", "Thư khác", LobbyPostingStore.AudienceAll, null, actor, "owner", null, Ct);
        await DrainOrdersAsync(store);
        Assert.Equal(2L, await ShownMailCountAsync(db, a.Id));

        var recall = await admin.OrderRecallMailAsync(Guid.NewGuid(), sent.Id!.Value, actor, "owner", null, Ct);
        Assert.Equal(LobbyPostResultKind.Ordered, recall.Result);
        await DrainOrdersAsync(store);

        // The send's mail is hidden from both players; the other send's is untouched, and nothing is deleted outright.
        Assert.Equal(1L, await ShownMailCountAsync(db, a.Id));
        Assert.Equal(1L, await ShownMailCountAsync(db, b.Id));
        Assert.Equal(2L, await MailCountAsync(db, a.Id));
        Assert.Equal("Giữ", await db.ScalarAsync<string>($"SELECT title FROM lobby.mail WHERE player_id = {a.Id} AND deleted_at IS NULL"));
        Assert.Equal(2L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.lobby_mail_delivery WHERE order_id = {sent.Id!.Value} AND recalled_at IS NOT NULL"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.lobby_mail_delivery WHERE order_id = {kept.Id!.Value} AND recalled_at IS NOT NULL"));
        Assert.Equal("2 ", await OrderRowAsync(db, recall.Id!.Value));
    }

    [Fact]
    public async Task A_recall_run_again_hides_nothing_twice_and_a_mail_the_player_deleted_keeps_its_instant()
    {
        // recalled_at on the delivery marker is the exactly-once guarantee, as the marker itself is for the send.
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new LobbyPostingAdmin(backoffice);
        var actor = await AdminUserAsync(db);
        var players = new TaiXiuWorld(db);
        var a = await players.PlayerAsync(0, Ct);
        var store = Store(db);

        var sent = await admin.OrderSendMailAsync(Guid.NewGuid(), "Nhầm", "Gửi nhầm", LobbyPostingStore.AudienceAll, null, actor, "owner", null, Ct);
        await DrainOrdersAsync(store);

        // The player deleted it first: the recall must not move the instant it already has.
        await ExecuteAsync(db, $"UPDATE lobby.mail SET deleted_at = timestamptz '2020-01-02 03:04:05+07' WHERE player_id = {a.Id}");
        var recall = await admin.OrderRecallMailAsync(Guid.NewGuid(), sent.Id!.Value, actor, "owner", null, Ct);
        await DrainOrdersAsync(store);
        var marked = await RecalledAtAsync(db, sent.Id!.Value, a.Id);

        // Carried out again after a crash before the order was finalized: the marker is already there, so nothing is touched.
        await ExecuteAsync(db, $"UPDATE game.lobby_post_order SET status = 1, done_at = NULL WHERE id = {recall.Id!.Value}");
        await DrainOrdersAsync(store);

        Assert.Equal(
            "2020-01-02 03:04:05+07",
            await db.ScalarAsync<string>($"SELECT to_char(deleted_at AT TIME ZONE 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD HH24:MI:SS') || '+07' FROM lobby.mail WHERE player_id = {a.Id}"));
        Assert.Equal(marked, await RecalledAtAsync(db, sent.Id!.Value, a.Id));
    }

    [Fact]
    public async Task A_recall_lights_down_the_bell_and_the_same_request_is_one_order_while_a_recall_of_a_news_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new LobbyPostingAdmin(backoffice);
        var actor = await AdminUserAsync(db);
        var players = new TaiXiuWorld(db);
        var a = await players.PlayerAsync(0, Ct);
        var store = Store(db);
        var badges = new LobbyBadges(db.App);

        var sent = await admin.OrderSendMailAsync(Guid.NewGuid(), "Nhầm", "Gửi nhầm", LobbyPostingStore.AudienceAll, null, actor, "owner", null, Ct);
        await DrainOrdersAsync(store);
        Assert.Equal(1, (await badges.ReadAsync([a.Id], Ct))[a.Id].UnreadMail);

        var request = Guid.NewGuid();
        var first = await admin.OrderRecallMailAsync(request, sent.Id!.Value, actor, "owner", null, Ct);
        var again = await admin.OrderRecallMailAsync(request, sent.Id!.Value, actor, "owner", null, Ct);
        Assert.Equal(first.Id, again.Id); // the same request naming the same send is the same order.
        await DrainOrdersAsync(store);

        // The unread mail is hidden: the bell falls by itself, no second kind of event needed.
        Assert.Equal(0, (await badges.ReadAsync([a.Id], Ct))[a.Id].UnreadMail);

        // A news order, or an order that is not there at all, is not a send: nothing written.
        var news = await admin.OrderPublishNewsAsync(Guid.NewGuid(), "Tin", "Nội dung", null, actor, "owner", null, Ct);
        Assert.Equal(LobbyPostResultKind.NoSuchSend, (await admin.OrderRecallMailAsync(Guid.NewGuid(), news.Id!.Value, actor, "owner", null, Ct)).Result);
        Assert.Equal(LobbyPostResultKind.NoSuchSend, (await admin.OrderRecallMailAsync(Guid.NewGuid(), 999_999, actor, "owner", null, Ct)).Result);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_post_order WHERE kind = 4 AND id <> " + first.Id!.Value));
    }

    // ---------------------------------------------------------------------------------------------------
    // Schedules: once, grace, daily repeating (one shown copy)
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_once_schedule_due_within_its_grace_publishes_and_records_the_fire()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new LobbyPostingAdmin(backoffice);
        var actor = await AdminUserAsync(db);
        var store = Store(db);
        var now = new DateTimeOffset(2026, 11, 23, 5, 0, 0, TimeSpan.Zero);

        var plan = new LobbyNewsSchedulePlan("Tin hẹn", "Nội dung", null, 1, now.AddMinutes(-1), null, null, 30);
        var created = await admin.OrderScheduleAsync(Guid.NewGuid(), plan, actor, "owner", null, Ct);
        var scheduleId = created.Id!.Value;

        Assert.Equal(1, await store.FireDueSchedulesAsync(now, Ct));

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.news WHERE retracted_at IS NULL AND title = 'Tin hẹn'"));
        Assert.Equal("1", await db.ScalarAsync<string>($"SELECT outcome::text FROM game.lobby_news_schedule_fire WHERE schedule_id = {scheduleId}"));
        Assert.False(await db.ScalarAsync<bool>($"SELECT active FROM game.lobby_news_schedule WHERE id = {scheduleId}")); // a once schedule is spent.
        // Firing again does nothing (the slot is recorded).
        Assert.Equal(0, await store.FireDueSchedulesAsync(now, Ct));
    }

    [Fact]
    public async Task A_once_schedule_missed_past_its_grace_is_skipped_not_published()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new LobbyPostingAdmin(backoffice);
        var actor = await AdminUserAsync(db);
        var store = Store(db);
        var now = new DateTimeOffset(2026, 11, 23, 5, 0, 0, TimeSpan.Zero);

        var plan = new LobbyNewsSchedulePlan("Lỡ giờ", "Nội dung", null, 1, now.AddMinutes(-45), null, null, 30);
        var created = await admin.OrderScheduleAsync(Guid.NewGuid(), plan, actor, "owner", null, Ct);

        Assert.Equal(1, await store.FireDueSchedulesAsync(now, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.news WHERE title = 'Lỡ giờ'"));
        Assert.Equal("2", await db.ScalarAsync<string>($"SELECT outcome::text FROM game.lobby_news_schedule_fire WHERE schedule_id = {created.Id!.Value}"));
        Assert.False(await db.ScalarAsync<bool>($"SELECT active FROM game.lobby_news_schedule WHERE id = {created.Id!.Value}"));
    }

    [Fact]
    public async Task A_daily_schedule_keeps_only_one_shown_copy_retracting_the_previous()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new LobbyPostingAdmin(backoffice);
        var actor = await AdminUserAsync(db);
        var store = Store(db);

        var now = new DateTimeOffset(2026, 11, 23, 5, 0, 0, TimeSpan.Zero); // VN 12:00.
        var vnNow = TimeZoneInfo.ConvertTime(now, Calendar.TimeZone);
        var minute = (short)((vnNow.Hour * 60) + vnNow.Minute - 1); // a minute ago, local.
        var created = await admin.OrderScheduleAsync(Guid.NewGuid(), new LobbyNewsSchedulePlan("Bảng vàng", "Hôm nay", null, 2, null, minute, null, 30), actor, "owner", null, Ct);
        var scheduleId = created.Id!.Value;

        Assert.Equal(1, await store.FireDueSchedulesAsync(now, Ct));
        Assert.Equal(0, await store.FireDueSchedulesAsync(now, Ct)); // the same day fires once.
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.news WHERE retracted_at IS NULL AND title = 'Bảng vàng'"));

        // The next day: a new copy, and the previous one retracted — one shown copy, never the window filled.
        Assert.Equal(1, await store.FireDueSchedulesAsync(now.AddDays(1), Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.news WHERE retracted_at IS NULL AND title = 'Bảng vàng'"));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.news WHERE title = 'Bảng vàng'"));
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lobby_news_schedule_fire WHERE schedule_id = {scheduleId} AND outcome = 1"));
        Assert.True(await db.ScalarAsync<bool>($"SELECT active FROM game.lobby_news_schedule WHERE id = {scheduleId}")); // still repeating.
    }

    // ---------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------

    private static LobbyPostingStore Store(TestDatabase db) => new(db.App, Calendar, NullLogger<LobbyPostingStore>.Instance);

    private static NpgsqlDataSource Backoffice(TestDatabase db) => NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));

    // Carries out every waiting order until none remains (a mail send continues across passes).
    private static async Task DrainOrdersAsync(LobbyPostingStore store)
    {
        for (var pass = 0; pass < 100; pass++)
        {
            var orders = await store.ReadToCarryOutAsync(20, Ct);
            if (orders.Count == 0)
            {
                return;
            }

            var progressed = false;
            foreach (var order in orders)
            {
                if (await store.CarryOutAsync(order, Ct) != LobbyPostResult.NotWaiting)
                {
                    progressed = true;
                }
            }

            if (!progressed)
            {
                return;
            }
        }

        Assert.Fail("Orders did not drain.");
    }

    private static Task<long> MailCountAsync(TestDatabase db, long playerId) =>
        db.ScalarAsync<long>($"SELECT count(*) FROM lobby.mail WHERE player_id = {playerId}");

    /// <summary>When a delivery was marked recalled, to the microsecond, as text: a second pass must not move it.</summary>
    private static Task<string> RecalledAtAsync(TestDatabase db, long sendOrderId, long playerId) =>
        db.ScalarAsync<string>(
            $"SELECT to_char(recalled_at AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS.US') FROM game.lobby_mail_delivery"
            + $" WHERE order_id = {sendOrderId} AND player_id = {playerId}");

    /// <summary>The mails the player's inbox still shows: what a recall takes away (nothing is ever deleted outright).</summary>
    private static Task<long> ShownMailCountAsync(TestDatabase db, long playerId) =>
        db.ScalarAsync<long>($"SELECT count(*) FROM lobby.mail WHERE player_id = {playerId} AND deleted_at IS NULL");

    private static Task<string> OrderRowAsync(TestDatabase db, long id) =>
        db.ScalarAsync<string>($"SELECT status || ' ' || coalesce(news_id::text, '') FROM game.lobby_post_order WHERE id = {id}");

    private static async Task<long> OtherKindAsync(TestDatabase db, long id, short kind, string invite)
    {
        await using var command = db.Admin.CreateCommand(
            """
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            VALUES ($1, $2, 'user' || $1, 'name' || $1, repeat('h', 20), $3, text2ltree($1::text))
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = id });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = kind });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = invite });
        await command.ExecuteNonQueryAsync(Ct);
        return id;
    }

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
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
