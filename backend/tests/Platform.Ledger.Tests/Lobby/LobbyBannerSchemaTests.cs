using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The lobby's banners, event news and customer-care links (V530, V531, V834; the owner 2026-11-27) against real PostgreSQL, through the functions the
/// admin host calls as backoffice_app: a banner is added off at the end, at most 10; moved, changed, given a new picture, removed;
/// the database computes the picture's sha256; the table's CHECKs refuse what the client could not show or would read another way,
/// even past the admin host's own checks; and no role touches the tables beyond what it needs.
/// </summary>
public sealed class LobbyBannerSchemaTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const short Png = 1;
    private const short Jpeg = 2;

    [Fact]
    public async Task A_banner_is_added_off_at_the_end_and_the_database_hashes_its_picture()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var picture = BannerPictures.Png(516, 846);

        var first = await AddAsync(backoffice, picture, Png, 516, 846);
        var second = await AddAsync(backoffice, BannerPictures.Jpeg(516, 846), Jpeg, 516, 846);

        await using (var read = db.Admin.CreateCommand("SELECT position, enabled, action, image_hash FROM game.lobby_banner WHERE id = $1"))
        {
            read.Parameters.Add(Bigint(first));
            await using var row = await read.ExecuteReaderAsync(Ct);
            Assert.True(await row.ReadAsync(Ct));
            Assert.Equal(1, row.GetInt32(0));
            Assert.False(row.GetBoolean(1));
            Assert.Equal((short)0, row.GetInt16(2));
            Assert.Equal(SHA256.HashData(picture), (byte[])row[3]);
        }

        Assert.Equal(2, await db.ScalarAsync<int>($"SELECT position FROM game.lobby_banner WHERE id = {second}"));

        // A new picture: a new hash, as the bytes say.
        var other = BannerPictures.Png(516, 846, shade: 200);
        Assert.True(await ScalarAsync<bool>(
            backoffice, "SELECT game.admin_set_lobby_banner_image($1, $2, $3, $4, $5, 'admin:owner')",
            Bigint(first), Bytes(other), Smallint(Png), Int(516), Int(846)));
        Assert.Equal(
            Convert.ToHexStringLower(SHA256.HashData(other)),
            await db.ScalarAsync<string>($"SELECT encode(image_hash, 'hex') FROM game.lobby_banner WHERE id = {first}"));
        Assert.False(await ScalarAsync<bool>(
            backoffice, "SELECT game.admin_set_lobby_banner_image($1, $2, $3, $4, $5, 'admin:owner')",
            Bigint(999_999), Bytes(other), Smallint(Png), Int(516), Int(846)));
    }

    [Fact]
    public async Task An_eleventh_banner_is_never_written()
    {
        // Dropping the add function's cap of 10 turns this RED.
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var picture = BannerPictures.Png(258, 423);
        for (var i = 0; i < 10; i++)
        {
            await AddAsync(backoffice, picture, Png, 258, 423);
        }

        var full = await Assert.ThrowsAsync<PostgresException>(() => AddAsync(backoffice, picture, Png, 258, 423));
        Assert.Equal("BNR01", full.SqlState);
        Assert.Equal(10L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_banner"));
    }

    [Fact]
    public async Task Banners_move_change_and_go_and_the_pages_list_carries_no_bytes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var a = await AddAsync(backoffice, BannerPictures.Png(258, 423, 1), Png, 258, 423);
        var b = await AddAsync(backoffice, BannerPictures.Png(258, 423, 2), Png, 258, 423);
        var c = await AddAsync(backoffice, BannerPictures.Png(258, 423, 3), Png, 258, 423);

        // c up twice: first; a third time it is already first. a down past the end: refused.
        Assert.True(await MoveAsync(backoffice, c, up: true));
        Assert.True(await MoveAsync(backoffice, c, up: true));
        Assert.False(await MoveAsync(backoffice, c, up: true));
        Assert.True(await MoveAsync(backoffice, a, up: false));
        Assert.False(await MoveAsync(backoffice, a, up: false));
        Assert.Equal([c, b, a], await OrderAsync(db));

        // b opens game 422 from now on; c a link, inside a window that has not begun.
        Assert.True(await UpdateAsync(backoffice, b, action: 2, link: null, game: 422, enabled: true, starts: null, ends: null));
        Assert.True(await UpdateAsync(
            backoffice, c, action: 1, link: "https://cskh.example.com/chat?x=1", game: null, enabled: true,
            starts: DateTimeOffset.UtcNow.AddDays(1), ends: DateTimeOffset.UtcNow.AddDays(2)));
        Assert.False(await UpdateAsync(backoffice, 999_999, action: 0, link: null, game: null, enabled: true, starts: null, ends: null));

        using var list = JsonDocument.Parse(await ScalarAsync<string>(backoffice, "SELECT game.admin_lobby_banners()::text"));
        var rows = list.RootElement.EnumerateArray().ToList();
        Assert.Equal([c, b, a], rows.Select(row => row.GetProperty("id").GetInt64()));
        Assert.False(rows[0].GetProperty("showing").GetBoolean()); // on, but its window has not begun
        Assert.True(rows[1].GetProperty("showing").GetBoolean());
        Assert.False(rows[2].GetProperty("showing").GetBoolean()); // off
        Assert.Equal(422, rows[1].GetProperty("gameId").GetInt32());
        Assert.All(rows, row => Assert.False(row.TryGetProperty("image", out _)));

        // The page's preview reads one picture.
        await using (var image = backoffice.CreateCommand("SELECT image, image_type, image_hash FROM game.admin_lobby_banner_image($1)"))
        {
            image.Parameters.Add(Bigint(b));
            await using var row = await image.ExecuteReaderAsync(Ct);
            Assert.True(await row.ReadAsync(Ct));
            Assert.Equal(BannerPictures.Png(258, 423, 2), (byte[])row[0]);
            Assert.Equal(Png, row.GetInt16(1));
        }

        // Removed once, saying what it was.
        using (var was = JsonDocument.Parse(await ScalarAsync<string>(backoffice, "SELECT game.admin_delete_lobby_banner($1)::text", Bigint(b))))
        {
            Assert.Equal(2, was.RootElement.GetProperty("action").GetInt32());
            Assert.Equal(422, was.RootElement.GetProperty("gameId").GetInt32());
        }

        Assert.Null(await ScalarAsync<string?>(backoffice, "SELECT game.admin_delete_lobby_banner($1)::text", Bigint(b)));
        Assert.Equal([c, a], await OrderAsync(db));
    }

    [Fact]
    public async Task The_table_refuses_what_the_client_could_not_show_or_would_read_another_way()
    {
        // Each refusal is one CHECK of V530: dropping it turns its line RED.
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var png = BannerPictures.Png(258, 423);

        // ck_lobby_banner_type: bytes that are not what their type says.
        await RefusedAsync(() => AddAsync(backoffice, BannerPictures.Jpeg(258, 423), Png, 258, 423));
        await RefusedAsync(() => AddAsync(backoffice, png, Jpeg, 258, 423));
        await RefusedAsync(() => AddAsync(backoffice, "<html>"u8.ToArray(), Png, 258, 423));
        // ck_lobby_banner_size: past 2 MB.
        var big = new byte[(2 * 1024 * 1024) + 1];
        png.CopyTo(big, 0);
        await RefusedAsync(() => AddAsync(backoffice, big, Png, 258, 423));
        // ck_lobby_banner_sides.
        await RefusedAsync(() => AddAsync(backoffice, png, Png, 99, 423));
        await RefusedAsync(() => AddAsync(backoffice, png, Png, 258, 2049));

        var id = await AddAsync(backoffice, png, Png, 258, 423);
        // ck_lobby_banner_link: a link exactly for action 1, https, a host, printable ASCII, at most 500.
        foreach (var link in new[] { "http://example.com", "https://", "https://exa mple.com", "https://example.com/a b", "https://example.com/\u0001",
                     "https://ví-dụ.vn", "javascript:alert(1)", "https://example.com/" + new string('a', 481) })
        {
            await RefusedAsync(() => UpdateAsync(backoffice, id, action: 1, link: link, game: null, enabled: true, starts: null, ends: null));
        }

        await RefusedAsync(() => UpdateAsync(backoffice, id, action: 1, link: null, game: null, enabled: true, starts: null, ends: null));
        await RefusedAsync(() => UpdateAsync(backoffice, id, action: 0, link: "https://example.com", game: null, enabled: true, starts: null, ends: null));
        // ck_lobby_banner_game: a game exactly for action 2, 1..999.
        await RefusedAsync(() => UpdateAsync(backoffice, id, action: 2, link: null, game: null, enabled: true, starts: null, ends: null));
        await RefusedAsync(() => UpdateAsync(backoffice, id, action: 2, link: null, game: 1000, enabled: true, starts: null, ends: null));
        await RefusedAsync(() => UpdateAsync(backoffice, id, action: 3, link: null, game: 8, enabled: true, starts: null, ends: null));
        // ck_lobby_banner_action, ck_lobby_banner_window.
        await RefusedAsync(() => UpdateAsync(backoffice, id, action: 6, link: null, game: null, enabled: true, starts: null, ends: null));
        var now = DateTimeOffset.UtcNow;
        await RefusedAsync(() => UpdateAsync(backoffice, id, action: 0, link: null, game: null, enabled: true, starts: now, ends: now));

        // What the client can follow is written: the longest link, a port, a query, the last game id.
        Assert.True(await UpdateAsync(backoffice, id, action: 1, link: "https://example.com:8443/" + new string('a', 475), game: null, enabled: true, starts: null, ends: null));
        Assert.True(await UpdateAsync(backoffice, id, action: 2, link: null, game: 999, enabled: true, starts: now, ends: now.AddMinutes(1)));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_banner"));
    }

    [Fact]
    public async Task The_generation_B_tap_is_written_and_its_argument_belongs_to_the_taps_that_take_one()
    {
        // Each refusal is ck_lobby_banner_tap of V831: dropping that CHECK turns its line RED.
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var png = BannerPictures.Png(508, 794);
        var id = await AddAsync(backoffice, png, Png, 508, 794);

        // A banner starts at tap 0 with no argument, and every tap that takes none keeps none.
        Assert.Equal((short)0, await db.ScalarAsync<short>($"SELECT tap FROM game.lobby_banner WHERE id = {id}"));
        Assert.True(await TapAsync(backoffice, id, tap: 5, argument: null, enabled: true, starts: null, ends: null));
        Assert.False(await TapAsync(backoffice, 999_999, tap: 5, argument: null, enabled: true, starts: null, ends: null));

        // A link (tap 1), a lobby tile (2) and a setting (17) each carry theirs, in the shapes the clients read.
        Assert.True(await TapAsync(backoffice, id, tap: 1, argument: "https://example.com:8443/a?b=1", enabled: true, starts: null, ends: null));
        Assert.True(await TapAsync(backoffice, id, tap: 2, argument: "gp-slot-aztec", enabled: true, starts: null, ends: null));
        Assert.True(await TapAsync(backoffice, id, tap: 2, argument: "qs_txgo-101", enabled: true, starts: null, ends: null));
        Assert.True(await TapAsync(backoffice, id, tap: 17, argument: "passcode", enabled: true, starts: null, ends: null));

        // An argument where the tap takes none, and none where it needs one.
        await RefusedAsync(() => TapAsync(backoffice, id, tap: 5, argument: "passcode", enabled: true, starts: null, ends: null));
        await RefusedAsync(() => TapAsync(backoffice, id, tap: 0, argument: "https://example.com", enabled: true, starts: null, ends: null));
        await RefusedAsync(() => TapAsync(backoffice, id, tap: 1, argument: null, enabled: true, starts: null, ends: null));
        await RefusedAsync(() => TapAsync(backoffice, id, tap: 2, argument: null, enabled: true, starts: null, ends: null));
        await RefusedAsync(() => TapAsync(backoffice, id, tap: 17, argument: null, enabled: true, starts: null, ends: null));
        // The link's rule is the banner link's: http, a space, a control character, past 500.
        foreach (var link in new[] { "http://example.com", "https://exa mple.com", "https://example.com/\u0001", "https://example.com/" + new string('a', 481) })
        {
            await RefusedAsync(() => TapAsync(backoffice, id, tap: 1, argument: link, enabled: true, starts: null, ends: null));
        }

        // A tile id or a setting key with a space, a slash or a dot is nothing the clients could read.
        foreach (var argument in new[] { "vgmn 100", "vgmn/100", "vgmn.100", "_vgmn_100", "" })
        {
            await RefusedAsync(() => TapAsync(backoffice, id, tap: 2, argument: argument, enabled: true, starts: null, ends: null));
        }

        await RefusedAsync(() => TapAsync(backoffice, id, tap: 17, argument: "pass code", enabled: true, starts: null, ends: null));
        // No tap past the last the clients know, and the window still holds.
        await RefusedAsync(() => TapAsync(backoffice, id, tap: 18, argument: null, enabled: true, starts: null, ends: null));
        var now = DateTimeOffset.UtcNow;
        await RefusedAsync(() => TapAsync(backoffice, id, tap: 5, argument: null, enabled: true, starts: now, ends: now));

        // The page's list carries the tap, and still no bytes.
        Assert.True(await TapAsync(backoffice, id, tap: 2, argument: "vgmn_100", enabled: true, starts: null, ends: null));
        using var list = JsonDocument.Parse(await ScalarAsync<string>(backoffice, "SELECT game.admin_lobby_banners()::text"));
        var row = list.RootElement.EnumerateArray().Single();
        Assert.Equal(2, row.GetProperty("tap").GetInt32());
        Assert.Equal("vgmn_100", row.GetProperty("tapArg").GetString());
        Assert.True(row.GetProperty("showing").GetBoolean());
        Assert.False(row.TryGetProperty("image", out _));

        // The Api reads the two columns; nothing of the runtime writes them.
        await using (var read = db.App.CreateCommand("SELECT tap, tap_arg FROM game.lobby_banner"))
        {
            await using var only = await read.ExecuteReaderAsync(Ct);
            Assert.True(await only.ReadAsync(Ct));
            Assert.Equal((short)2, only.GetInt16(0));
            Assert.Equal("vgmn_100", only.GetString(1));
        }

        // And it reads them through its own query, the one the generation-B profile is built from (a column renamed under the store, or a
        // grant it does not have, turns this RED where a hand-written SELECT above would not).
        var shown = Assert.Single(await new LobbyBannerStore(db.App).ReadShownAsync(Ct));
        Assert.Equal(id, shown.Id);
        Assert.Equal(BannerTap.Tile, shown.Tap);
        Assert.Equal("vgmn_100", shown.TapArgument);
        Assert.Equal("vgmn_100", shown.GameIdCommand);
        Assert.Equal("admin" + id, shown.Name);
        var hash = Convert.FromHexString(await db.ScalarAsync<string>($"SELECT encode(image_hash, 'hex') FROM game.lobby_banner WHERE id = {id}"));
        Assert.Equal(BannerCommands.FileNameOf(id, hash, BannerImageType.Png, BannerAction.Nothing), shown.FileName);

        await DeniedAsync(db.App, "UPDATE game.lobby_banner SET tap = 0");
        await DeniedAsync(db.App, "SELECT game.admin_set_lobby_banner_tap(1, 0::smallint, NULL, false, NULL, NULL, 'x')");
    }

    [Fact]
    public async Task The_support_links_start_unset_and_change_through_the_admins_function()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_support WHERE chat_url IS NULL AND vip_chat_url IS NULL"));

        using (var was = JsonDocument.Parse(await SetSupportAsync(backoffice, "https://chat.example.com/live", null)))
        {
            Assert.Equal(JsonValueKind.Null, was.RootElement.GetProperty("chatUrl").ValueKind);
        }

        using (var was = JsonDocument.Parse(await SetSupportAsync(backoffice, "https://chat.example.com/live", "https://vip.example.com/")))
        {
            Assert.Equal("https://chat.example.com/live", was.RootElement.GetProperty("chatUrl").GetString());
        }

        using (var now = JsonDocument.Parse(await ScalarAsync<string>(backoffice, "SELECT game.admin_lobby_support()::text")))
        {
            Assert.Equal("https://vip.example.com/", now.RootElement.GetProperty("vipChatUrl").GetString());
            Assert.Equal("admin:owner", now.RootElement.GetProperty("updatedBy").GetString());
        }

        // ck_lobby_support_chat / _vip: the banner's link rule.
        await RefusedAsync(() => SetSupportAsync(backoffice, "http://chat.example.com", null));
        await RefusedAsync(() => SetSupportAsync(backoffice, null, "https://vip example.com"));
        // ck_lobby_support_one: one row, ever.
        await RefusedAsync(async () =>
        {
            await using var second = db.Admin.CreateCommand("INSERT INTO game.lobby_support (id) VALUES (2)");
            await second.ExecuteNonQueryAsync(Ct);
        });
    }

    [Fact]
    public async Task Each_role_does_only_what_it_needs()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);

        // The functions belong to their NOLOGIN roles, which are members of nothing and have no member (a member would inherit the rights).
        Assert.Equal(
            "admin_add_lobby_banner:news_mail_writer,admin_add_lobby_event:news_mail_writer,admin_delete_lobby_banner:news_mail_writer,"
            + "admin_lobby_banner_image:admin_board_reader,"
            + "admin_lobby_banners:admin_board_reader,admin_lobby_support:admin_board_reader,admin_move_lobby_banner:news_mail_writer,"
            + "admin_set_lobby_banner_image:news_mail_writer,admin_set_lobby_banner_tap:news_mail_writer,"
            + "admin_set_lobby_event:news_mail_writer,admin_set_lobby_event_image:news_mail_writer,"
            + "admin_set_lobby_support:news_mail_writer,admin_update_lobby_banner:news_mail_writer",
            await db.ScalarAsync<string>(
                """
                SELECT string_agg(p.proname || ':' || r.rolname, ',' ORDER BY p.proname)
                  FROM pg_proc AS p JOIN pg_roles AS r ON r.oid = p.proowner
                 WHERE p.pronamespace = 'game'::regnamespace AND p.prosecdef
                   AND (p.proname LIKE '%lobby_banner%' OR p.proname LIKE '%lobby_support%' OR p.proname LIKE '%lobby_event%')
                """));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_roles
             WHERE rolname IN ('news_mail_writer', 'admin_board_reader')
               AND (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls)
            """));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_auth_members
             WHERE member IN ('news_mail_writer'::regrole, 'admin_board_reader'::regrole)
                OR roleid IN ('news_mail_writer'::regrole, 'admin_board_reader'::regrole)
            """));

        // The admin host touches neither table directly.
        foreach (var sql in new[]
                 {
                     "SELECT count(*) FROM game.lobby_banner", "DELETE FROM game.lobby_banner",
                     "SELECT count(*) FROM game.lobby_support", "UPDATE game.lobby_support SET chat_url = NULL",
                 })
        {
            await DeniedAsync(backoffice, sql);
        }

        // The Api reads both and writes neither.
        await AddAsync(backoffice, BannerPictures.Png(258, 423), Png, 258, 423);
        await using (var read = db.App.CreateCommand("SELECT count(*) FROM game.lobby_banner, game.lobby_support"))
        {
            Assert.Equal(1L, (long)(await read.ExecuteScalarAsync(Ct))!);
        }

        foreach (var sql in new[]
                 {
                     "UPDATE game.lobby_banner SET enabled = true", "DELETE FROM game.lobby_banner",
                     "INSERT INTO game.lobby_banner (position, image, image_type, width, height, created_by) VALUES (9, '\\x89504e470d0a1a0a', 1, 258, 423, 'x')",
                     "UPDATE game.lobby_support SET chat_url = 'https://x.example.com'",
                 })
        {
            await DeniedAsync(db.App, sql);
        }

        // Nobody but backoffice_app EXECUTEs the admin's functions: not the runtime.
        await DeniedAsync(db.App, "SELECT game.admin_set_lobby_support('https://x.example.com', NULL, 'x')");
        await DeniedAsync(db.App, "SELECT game.admin_lobby_banners()");
        await DeniedAsync(db.App, "SELECT game.admin_set_lobby_event(1, 'x', 0::smallint, NULL, false, NULL, NULL, 'x')");
    }

    [Fact]
    public async Task The_event_popups_news_are_their_own_list_in_the_same_table()
    {
        // V834: one table, two lists apart by spot. Each is numbered 1..n on its own, each capped on its own, and a call of one list
        // never reaches the other's row.
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);

        var banner = await AddAsync(backoffice, BannerPictures.Png(516, 846), Png, 516, 846);
        var first = await AddEventAsync(backoffice, BannerPictures.Png(700, 440), Png, 700, 440, "Khuyến mãi");
        var second = await AddEventAsync(backoffice, BannerPictures.Jpeg(706, 441), Jpeg, 706, 441, "Tết");

        Assert.Equal("1:0,1:1,2:1", await db.ScalarAsync<string>(
            "SELECT string_agg(position || ':' || spot, ',' ORDER BY spot, position) FROM game.lobby_banner"));
        Assert.Equal((short)0, await db.ScalarAsync<short>($"SELECT spot FROM game.lobby_banner WHERE id = {banner}"));
        Assert.True(await db.ScalarAsync<bool>($"SELECT title IS NULL AND NOT enabled AND tap = 0 FROM game.lobby_banner WHERE id = {banner}"));

        // Each cap counts its own list: ten banners do not keep an event out, and the other way round.
        for (var i = 0; i < 9; i++)
        {
            await AddAsync(backoffice, BannerPictures.Png(516, 846, shade: (byte)i), Png, 516, 846);
        }

        var full = await Assert.ThrowsAsync<PostgresException>(async () => await AddAsync(backoffice, BannerPictures.Png(516, 846, shade: 99), Png, 516, 846));
        Assert.Equal("BNR01", full.SqlState);
        var third = await AddEventAsync(backoffice, BannerPictures.Png(700, 440, shade: 9), Png, 700, 440, "Thứ ba");
        Assert.Equal(3, await db.ScalarAsync<int>($"SELECT position FROM game.lobby_banner WHERE id = {third}"));

        // The line, what the button opens, the window: written for an event, and never for a banner's id.
        Assert.True(await SetEventAsync(backoffice, second, "Tết Bính Ngọ", 2, "vgmn_100", enabled: true));
        Assert.False(await SetEventAsync(backoffice, banner, "Không", 0, null, enabled: true));
        Assert.True(await db.ScalarAsync<bool>(
            $"SELECT title = 'Tết Bính Ngọ' AND tap = 2 AND tap_arg = 'vgmn_100' AND enabled FROM game.lobby_banner WHERE id = {second}"));

        // And a banner's three writes never reach an event's row.
        Assert.False(await TapAsync(backoffice, first, 5, null, true, null, null));
        Assert.False(await UpdateAsync(backoffice, first, 1, "https://a.example.com", null, true, null, null));
        Assert.False(await ScalarAsync<bool>(
            backoffice, "SELECT game.admin_set_lobby_banner_image($1, $2, $3, $4, $5, 'admin:owner')",
            Bigint(first), Bytes(BannerPictures.Png(700, 440, shade: 7)), Smallint(Png), Int(700), Int(440)));
        Assert.True(await db.ScalarAsync<bool>(
            $"SELECT tap = 0 AND tap_arg IS NULL AND action = 0 AND link IS NULL AND NOT enabled FROM game.lobby_banner WHERE id = {first}"));

        // A move walks the row's own list: the events swap, the banners stay.
        Assert.True(await MoveAsync(backoffice, second, up: true));
        Assert.Equal(
            $"{second},{first},{third}",
            await db.ScalarAsync<string>("SELECT string_agg(id::text, ',' ORDER BY position, id) FROM game.lobby_banner WHERE spot = 1"));
        Assert.False(await MoveAsync(backoffice, second, up: true)); // first of its own list, with ten banners above it in the table
        Assert.Equal(banner, (await OrderAsync(db))[0]);

        // The page's list carries both, the banners first, and the line only where there is one.
        using var page = JsonDocument.Parse(await ScalarAsync<string>(backoffice, "SELECT game.admin_lobby_banners()::text"));
        var rows = page.RootElement.EnumerateArray().ToList();
        Assert.Equal(13, rows.Count);
        Assert.Equal([second, first, third], rows.TakeLast(3).Select(row => row.GetProperty("id").GetInt64()));
        Assert.Equal("Tết Bính Ngọ", rows[^3].GetProperty("title").GetString());
        Assert.Equal(JsonValueKind.Null, rows[0].GetProperty("title").ValueKind);
        Assert.Equal(0, rows[0].GetProperty("spot").GetInt32());
        Assert.Equal(1, rows[^1].GetProperty("spot").GetInt32());
    }

    [Fact]
    public async Task The_table_refuses_an_event_the_popup_could_not_draw_or_could_not_follow()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var picture = BannerPictures.Png(700, 440);

        // A line there must be, and at most thirty characters of it; spaces alone are none.
        await RefusedAsync(() => AddEventAsync(backoffice, picture, Png, 700, 440, ""));
        await RefusedAsync(() => AddEventAsync(backoffice, picture, Png, 700, 440, "   "));
        await RefusedAsync(() => AddEventAsync(backoffice, picture, Png, 700, 440, new string('x', 31)));
        var id = await AddEventAsync(backoffice, picture, Png, 700, 440, new string('x', 30));

        // Only the three taps the popup's button knows; its argument is still a banner's rule (the tile must be one of the lobby's).
        foreach (var (tap, argument) in new (short Tap, string? Argument)[] { (1, "https://a.example.com"), (5, null), (17, "passcode") })
        {
            await RefusedAsync(() => SetEventAsync(backoffice, id, "Tin", tap, argument, enabled: true));
        }

        await RefusedAsync(() => SetEventAsync(backoffice, id, "Tin", 2, null, enabled: true));
        await RefusedAsync(() => SetEventAsync(backoffice, id, "Tin", 0, "vgmn_100", enabled: true));
        Assert.True(await SetEventAsync(backoffice, id, "Tin", 2, "vgmn_100", enabled: true));

        // And a banner never carries a line, whichever call writes it.
        var banner = await AddAsync(backoffice, BannerPictures.Png(516, 846), Png, 516, 846);
        await RefusedAsync(async () => await db.ScalarAsync<long>($"UPDATE game.lobby_banner SET title = 'x' WHERE id = {banner} RETURNING id"));
        await RefusedAsync(async () => await db.ScalarAsync<long>($"UPDATE game.lobby_banner SET spot = 1 WHERE id = {banner} RETURNING id"));
        await RefusedAsync(async () => await db.ScalarAsync<long>($"UPDATE game.lobby_banner SET spot = 2 WHERE id = {id} RETURNING id"));
        await RefusedAsync(async () => await db.ScalarAsync<long>($"UPDATE game.lobby_banner SET action = 1, link = 'https://a.example.com' WHERE id = {id} RETURNING id"));
    }

    private static NpgsqlDataSource Backoffice(TestDatabase db) => NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));

    private static async Task<long> AddAsync(NpgsqlDataSource backoffice, byte[] image, short type, int width, int height) =>
        await ScalarAsync<long>(
            backoffice, "SELECT game.admin_add_lobby_banner($1, $2, $3, $4, 'admin:owner')", Bytes(image), Smallint(type), Int(width), Int(height));

    private static async Task<long> AddEventAsync(NpgsqlDataSource backoffice, byte[] image, short type, int width, int height, string title) =>
        await ScalarAsync<long>(
            backoffice, "SELECT game.admin_add_lobby_event($1, $2, $3, $4, $5, 'admin:owner')",
            Bytes(image), Smallint(type), Int(width), Int(height), new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = title });

    private static Task<bool> SetEventAsync(NpgsqlDataSource backoffice, long id, string title, short tap, string? argument, bool enabled) =>
        ScalarAsync<bool>(
            backoffice, "SELECT game.admin_set_lobby_event($1, $2, $3, $4, $5, NULL, NULL, 'admin:owner')",
            Bigint(id),
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = title },
            Smallint(tap),
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)argument ?? DBNull.Value },
            Bool(enabled));

    private static Task<bool> MoveAsync(NpgsqlDataSource backoffice, long id, bool up) =>
        ScalarAsync<bool>(backoffice, "SELECT game.admin_move_lobby_banner($1, $2, 'admin:owner')", Bigint(id), Bool(up));

    private static Task<bool> TapAsync(
        NpgsqlDataSource backoffice, long id, short tap, string? argument, bool enabled, DateTimeOffset? starts, DateTimeOffset? ends) =>
        ScalarAsync<bool>(
            backoffice, "SELECT game.admin_set_lobby_banner_tap($1, $2, $3, $4, $5, $6, 'admin:owner')",
            Bigint(id), Smallint(tap),
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)argument ?? DBNull.Value },
            Bool(enabled),
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)starts ?? DBNull.Value },
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)ends ?? DBNull.Value });

    private static Task<bool> UpdateAsync(
        NpgsqlDataSource backoffice, long id, short action, string? link, short? game, bool enabled, DateTimeOffset? starts, DateTimeOffset? ends) =>
        ScalarAsync<bool>(
            backoffice, "SELECT game.admin_update_lobby_banner($1, $2, $3, $4, $5, $6, $7, 'admin:owner')",
            Bigint(id), Smallint(action),
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)link ?? DBNull.Value },
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (object?)game ?? DBNull.Value },
            Bool(enabled),
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)starts ?? DBNull.Value },
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)ends ?? DBNull.Value });

    private static Task<string> SetSupportAsync(NpgsqlDataSource backoffice, string? chat, string? vip) =>
        ScalarAsync<string>(
            backoffice, "SELECT game.admin_set_lobby_support($1, $2, 'admin:owner')::text",
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)chat ?? DBNull.Value },
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)vip ?? DBNull.Value });

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource source, string sql, params NpgsqlParameter[] parameters)
    {
        await using var command = source.CreateCommand(sql);
        command.Parameters.AddRange(parameters);
        var answer = await command.ExecuteScalarAsync(Ct);
        return answer is DBNull ? default! : (T)answer!;
    }

    private static async Task<List<long>> OrderAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand("SELECT id FROM game.lobby_banner ORDER BY position, id");
        var ids = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            ids.Add(reader.GetInt64(0));
        }

        return ids;
    }

    private static async Task RefusedAsync(Func<Task> write)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(write);
        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
    }

    private static async Task DeniedAsync(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        var denied = await Assert.ThrowsAsync<PostgresException>(async () => await command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Int(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Bool(bool value) => new() { NpgsqlDbType = NpgsqlDbType.Boolean, Value = value };

    private static NpgsqlParameter Bytes(byte[] value) => new() { NpgsqlDbType = NpgsqlDbType.Bytea, Value = value };
}
