using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Api.ClientConfig;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Lobby;

namespace Platform.Identity.Tests;

/// <summary>
/// The lobby's banners and customer-care links through the real API (V530, V531; the owner 2026-11-27): fetchBanner lists the banners
/// shown now with the picture URL and click command the client reads (<see cref="BannerClient"/>); a picture is served only under the name
/// fetchBanner gave — the id and hash as the table holds them now — cached for good; the default banner the client asks before any login is
/// the first banner shown, revalidated by its hash; user/vip says the player's VIP label; get-bid carries the links, the VIP one falling back
/// to the plain one, and a links read that fails closes the links, never get-bid.
/// </summary>
public sealed class LobbyBannerEndpointTests(PostgresFixture fixture)
{
    private const string Origin = "https://lab.example";
    private const string Placeholder =
        "iVBORw0KGgoAAAANSUhEUgAAAEAAAAAgCAIAAAAt/+nTAAAAN0lEQVR42u3PMQ0AAAgDsMnZiX91aOAkaVIDTTuvRUBAQEBAQEBAQEBAQEBAQEBAQEBAQEDgGlir/gA9qmiXLQAAAABJRU5ErkJggg==";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Fetch_banner_lists_the_banners_shown_now_in_order_and_each_picture_is_served_as_named()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "banner001");
        await using var backoffice = Backoffice(api.Db);

        var withdraw = BannerPictures.Png(516, 846, 10);
        var game = BannerPictures.Jpeg(516, 846);
        var phone = BannerPictures.Png(516, 846, 30);
        var w = await AddAsync(backoffice, withdraw, BannerImageType.Png, BannerAction.Withdrawal);
        var g = await AddAsync(backoffice, game, BannerImageType.Jpeg, BannerAction.Game, gameId: 8);
        await AddAsync(backoffice, BannerPictures.Png(516, 846, 20), BannerImageType.Png, BannerAction.Link, link: "https://a.vn", starts: DateTimeOffset.UtcNow.AddDays(1));
        await AddAsync(backoffice, BannerPictures.Png(516, 846, 21), BannerImageType.Png, BannerAction.Deposit, enabled: false);
        var p = await AddAsync(backoffice, phone, BannerImageType.Png, BannerAction.PhoneActivation);

        using var listed = JsonDocument.Parse(await GetAsync(client, "/gw/sa/?command=fetchBanner", access));
        Assert.Equal(0, listed.RootElement.GetProperty("status").GetInt32());
        var items = listed.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
            .Select(item => (Image: item.GetProperty("image").GetString()!, Url: item.GetProperty("url").GetString()!))
            .ToList();
        Assert.Equal(
            [
                (Origin + "/api100/gameapi/public/banner/" + w + "-" + Hex16(withdraw) + ".png", "banner_cashout_"),
                (Origin + "/api100/gameapi/public/banner/" + g + "-" + Hex16(game) + ".jpg", "banner_game_08_"),
                (Origin + "/api100/gameapi/public/banner/banner_activate-" + p + "-" + Hex16(phone) + ".png", "banner_activate"),
            ],
            items);
        Assert.Equal(["cashout", "game", "activate"], items.Select(item => BannerClient.Of(BannerClient.NameOf(item.Image, item.Url)).Branch));
        Assert.True(BannerClient.Drops(items[2].Image, "", 100_001));

        // Each picture, with no login: its bytes, its type, cached for good.
        foreach (var (item, bytes, type) in new[] { (items[0], withdraw, "image/png"), (items[1], game, "image/jpeg"), (items[2], phone, "image/png") })
        {
            using var response = await client.GetAsync(new Uri(item.Image).PathAndQuery, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(type, response.Content.Headers.ContentType!.MediaType);
            Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl!.ToString());
            Assert.Equal("\"" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\"", response.Headers.ETag!.Tag);
            Assert.Equal(bytes, await response.Content.ReadAsByteArrayAsync(Ct));
        }
    }

    [Fact]
    public async Task A_picture_is_found_only_by_the_id_and_hash_the_table_holds_now()
    {
        // Dropping ReadImageTypeAsync's check lets the cache answer a replaced picture's old name: the first 404 below turns RED.
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        await using var backoffice = Backoffice(api.Db);
        var first = BannerPictures.Png(516, 846, 1);
        var id = await AddAsync(backoffice, first, BannerImageType.Png, BannerAction.Nothing);
        var path = "/api100/gameapi/public/banner/" + id + "-" + Hex16(first) + ".png";
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, path)); // read once: now kept in memory

        foreach (var wrong in new[]
                 {
                     "/api100/gameapi/public/banner/" + id + "-0000000000000000.png",
                     "/api100/gameapi/public/banner/" + id + "-" + Hex16(first) + ".jpg",
                     "/api100/gameapi/public/banner/" + (id + 1) + "-" + Hex16(first) + ".png",
                     "/api100/gameapi/public/banner/" + id + "-" + Hex16(first).ToUpperInvariant() + ".png",
                     "/api100/gameapi/public/banner/" + id + ".png",
                 })
        {
            using var response = await client.GetAsync(wrong, Ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        }

        // A new picture: the old name is gone at once, though its bytes are still in memory; the new one is served.
        var second = BannerPictures.Png(516, 846, 2);
        await ScalarAsync(backoffice, "SELECT game.admin_set_lobby_banner_image($1, $2, 1::smallint, 516, 846, 'admin:owner')", Bigint(id), Bytes(second));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(client, path));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, "/api100/gameapi/public/banner/" + id + "-" + Hex16(second) + ".png"));

        // Removed: gone.
        await ScalarAsync(backoffice, "SELECT game.admin_delete_lobby_banner($1)", Bigint(id));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(client, "/api100/gameapi/public/banner/" + id + "-" + Hex16(second) + ".png"));
    }

    [Fact]
    public async Task The_default_banner_is_the_first_shown_and_an_unchanged_one_is_a_304()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        await using var backoffice = Backoffice(api.Db);
        const string Path = "/rs/static/sun_default_banner/banner0.png";

        // None shown: the release's placeholder, as before any banner.
        var (status, bytes, tag) = await DefaultAsync(client, Path, null);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(Convert.FromBase64String(Placeholder), bytes);
        Assert.Equal(HttpStatusCode.NotModified, (await DefaultAsync(client, Path, tag)).Status);

        // The first SHOWN: an off banner first is passed over.
        await AddAsync(backoffice, BannerPictures.Png(516, 846, 5), BannerImageType.Png, BannerAction.Nothing, enabled: false);
        var picture = BannerPictures.Jpeg(516, 846);
        await AddAsync(backoffice, picture, BannerImageType.Jpeg, BannerAction.Deposit);
        Assert.Equal(HttpStatusCode.OK, (await DefaultAsync(client, Path, tag)).Status); // the placeholder's tag no longer matches
        (status, bytes, tag) = await DefaultAsync(client, Path, null);
        Assert.Equal(picture, bytes);
        Assert.Equal("\"" + Convert.ToHexStringLower(SHA256.HashData(picture)) + "\"", tag);
        Assert.Equal(HttpStatusCode.NotModified, (await DefaultAsync(client, Path, tag)).Status);
        using (var response = await client.GetAsync(Path, Ct))
        {
            Assert.Equal("no-cache", response.Headers.CacheControl!.ToString());
            Assert.Equal("image/jpeg", response.Content.Headers.ContentType!.MediaType);
        }

        // Only the names the client's brands ask.
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, "/rs/static/sun_default_banner/banner6.png"));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(client, "/rs/static/sun_default_banner/banner7.png"));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(client, "/rs/static/sun_default_banner/banner0.jpg"));
    }

    [Fact]
    public async Task The_default_banner_a_failed_read_leaves_is_the_placeholder_never_stored()
    {
        // The login screen keeps a picture when the table cannot be read (the review's finding 6): the placeholder, with no ETag and no-store.
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        await using (var app = api.Db.App.CreateCommand("SELECT current_user"))
        await using (var revoke = api.Db.Admin.CreateCommand())
        {
            revoke.CommandText = "REVOKE ALL ON game.lobby_banner FROM " + (string)(await app.ExecuteScalarAsync(Ct))!;
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        using var response = await client.GetAsync("/rs/static/sun_default_banner/banner0.png", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        Assert.Null(response.Headers.ETag);
        Assert.Equal(Convert.FromBase64String(Placeholder), await response.Content.ReadAsByteArrayAsync(Ct));
    }

    [Fact]
    public async Task User_vip_says_the_players_vip_label_and_an_unknown_token_is_told_to_refresh()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var vip = await SignUpAsync(client, "banner002");
        var plain = await SignUpAsync(client, "banner003");
        await using (var label = api.Db.Admin.CreateCommand("UPDATE identity.player SET label = 7 WHERE username = 'banner002'"))
        {
            Assert.Equal(1, await label.ExecuteNonQueryAsync(Ct));
        }

        // LobbyViewController.ts:498: JSON.parse(r).data.result[0].is_vip.
        Assert.Equal("""{"status":0,"data":{"result":[{"is_vip":true}]}}""", await GetAsync(client, "/api100/gameapi/public/user/vip", vip));
        Assert.Equal("""{"status":0,"data":{"result":[{"is_vip":false}]}}""", await GetAsync(client, "/api100/gameapi/public/user/vip", plain));
        Assert.StartsWith("""{"status":500,""", await GetAsync(client, "/api100/gameapi/public/user/vip", null), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, null, "", "")]
    [InlineData("https://chat.example.com/live", null, "https://chat.example.com/live", "https://chat.example.com/live")]
    [InlineData("https://chat.example.com/live", "https://vip.example.com/", "https://chat.example.com/live", "https://vip.example.com/")]
    [InlineData(null, "https://vip.example.com/", "", "https://vip.example.com/")]
    public async Task Get_bid_carries_the_support_links_the_vip_one_falling_back_to_the_plain_one(string? chat, string? vipChat, string liveChatUrl, string vipLiveChatUrl)
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        await using (var backoffice = Backoffice(api.Db))
        {
            await ScalarAsync(backoffice, "SELECT game.admin_set_lobby_support($1, $2, 'admin:owner')", Text(chat), Text(vipChat));
        }

        var closed = System.Text.Encoding.UTF8.GetString(new BootReplies(PublicOrigin.Parse(Origin)).GetBid.Body.Span);
        Assert.Contains("\"liveChatUrl\":\"\",\"vipLiveChatUrl\":\"\"", closed, StringComparison.Ordinal);
        var expected = closed.Replace(
            "\"liveChatUrl\":\"\",\"vipLiveChatUrl\":\"\"",
            "\"liveChatUrl\":" + JsonSerializer.Serialize(liveChatUrl) + ",\"vipLiveChatUrl\":" + JsonSerializer.Serialize(vipLiveChatUrl),
            StringComparison.Ordinal);
        Assert.Equal(expected, await GetBidAsync(api.CreateClient()));
    }

    [Fact]
    public async Task A_links_read_that_fails_leaves_get_bid_whole_with_no_link_and_one_warning()
    {
        var logs = new CapturedLogs();
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), logs);
        await using (var backoffice = Backoffice(api.Db))
        {
            await ScalarAsync(backoffice, "SELECT game.admin_set_lobby_support('https://chat.example.com/', NULL, 'admin:owner')");
        }

        await using (var revoke = api.Db.Admin.CreateCommand("SELECT current_user"))
        {
            await using var app = api.Db.App.CreateCommand("SELECT current_user");
            var role = (string)(await app.ExecuteScalarAsync(Ct))!;
            revoke.CommandText = "REVOKE ALL ON game.lobby_support FROM " + role;
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        var client = api.CreateClient();
        var closed = System.Text.Encoding.UTF8.GetString(new BootReplies(PublicOrigin.Parse(Origin)).GetBid.Body.Span);
        Assert.Equal(closed, await GetBidAsync(client));
        Assert.Equal(closed, await GetBidAsync(client));
        var line = Assert.Single(logs.Messages, m => m.Contains("could not read the customer-care links", StringComparison.Ordinal));
        Assert.Contains("(PostgresException, SQLSTATE 42501)", line, StringComparison.Ordinal);
        Assert.DoesNotContain("lobby_support", line, StringComparison.Ordinal);
    }

    private static NpgsqlDataSource Backoffice(TestDatabase db) => NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));

    private static async Task<long> AddAsync(
        NpgsqlDataSource backoffice, byte[] image, BannerImageType type, BannerAction action, string? link = null, short? gameId = null,
        bool enabled = true, DateTimeOffset? starts = null)
    {
        var picture = BannerImages.Read(image).Picture!;
        var id = (long)(await ScalarAsync(
            backoffice, "SELECT game.admin_add_lobby_banner($1, $2, $3, $4, 'admin:owner')",
            Bytes(image), new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)type },
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = picture.Width },
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = picture.Height }))!;
        await ScalarAsync(
            backoffice, "SELECT game.admin_update_lobby_banner($1, $2, $3, $4, $5, $6, NULL, 'admin:owner')",
            Bigint(id), new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)action }, Text(link),
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (object?)gameId ?? DBNull.Value },
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = enabled },
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)starts ?? DBNull.Value });
        return id;
    }

    private static async Task<object?> ScalarAsync(NpgsqlDataSource source, string sql, params NpgsqlParameter[] parameters)
    {
        await using var command = source.CreateCommand(sql);
        command.Parameters.AddRange(parameters);
        return await command.ExecuteScalarAsync(Ct);
    }

    private static string Hex16(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes))[..16];

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Bytes(byte[] value) => new() { NpgsqlDbType = NpgsqlDbType.Bytea, Value = value };

    private static NpgsqlParameter Text(string? value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)value ?? DBNull.Value };

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Ct);
        return response.StatusCode;
    }

    private static async Task<(HttpStatusCode Status, byte[] Bytes, string? Tag)> DefaultAsync(HttpClient client, string path, string? ifNoneMatch)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (ifNoneMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        }

        using var response = await client.SendAsync(request, Ct);
        return (response.StatusCode, await response.Content.ReadAsByteArrayAsync(Ct), response.Headers.ETag?.Tag);
    }

    private static async Task<string> GetBidAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/gw/acs?command=get-bid&distId=default&versionId=1&platformId=4&appId=web", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    private static async Task<string> SignUpAsync(HttpClient client, string username)
    {
        using var response = await client.PostAsJsonAsync("/id", new { command = "register", username, password = "secret123", displayName = username + "x" }, Ct);
        using var reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return reply.RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    private static async Task<string> GetAsync(HttpClient client, string path, string? accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (accessToken is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", accessToken);
        }

        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }
}
