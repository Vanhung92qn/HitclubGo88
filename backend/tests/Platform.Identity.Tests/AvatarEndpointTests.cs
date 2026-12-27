using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Core.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The avatar endpoints over the real API (the owner, 2026-11-16, ChangeAvatarPopup.ts): getAvatars is the catalog of 20 at the top level
/// (no token), updateAvatar stores the authenticated player's pick (Authorization header, 1..20), and the choice then rides in the player's
/// session (cmd 100). The database constraint rejects an id out of range.
/// </summary>
public sealed class AvatarEndpointTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetAvatars_is_the_catalog_of_twenty_with_status_and_items_at_the_top_level_and_needs_no_token()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);

        using var reply = await ReadAsync(await api.CreateClient().GetAsync("/id?command=getAvatars", Ct));

        var root = reply.RootElement;
        Assert.Equal(0, root.GetProperty("status").GetInt32());
        var items = root.GetProperty("items");
        Assert.Equal(AvatarUrls.Count, items.GetArrayLength());
        Assert.Equal((1, "/rs/static/avatar/avatar_01.png"), (items[0].GetProperty("id").GetInt32(), items[0].GetProperty("url").GetString()));
        Assert.Equal((20, "/rs/static/avatar/avatar_20.png"), (items[19].GetProperty("id").GetInt32(), items[19].GetProperty("url").GetString()));
    }

    [Fact]
    public async Task UpdateAvatar_stores_the_authenticated_players_pick_and_the_session_then_carries_it()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await RegisterAsync(client, "avatar0001", "avatarshow1");

        Assert.Equal(0, await StatusOfAsync(client, "/id?command=updateAvatar&id=7", access));

        // Stored, and carried in the session the next cmd 100 reads (AuthenticateAccessTokenAsync).
        Assert.Equal((short)7, await api.Db.ScalarAsync<short>("SELECT avatar_id FROM identity.player WHERE username = 'avatar0001'"));
        var session = await api.Services.GetRequiredService<IIdentityService>().AuthenticateAccessTokenAsync(access, Ct);
        Assert.Equal((short?)7, session!.AvatarId);
        Assert.Equal("/rs/static/avatar/avatar_07.png", AvatarUrls.UrlFor(session.PlayerId, session.AvatarId));

        // A second pick replaces the first.
        Assert.Equal(0, await StatusOfAsync(client, "/id?command=updateAvatar&id=20", access));
        Assert.Equal((short)20, await api.Db.ScalarAsync<short>("SELECT avatar_id FROM identity.player WHERE username = 'avatar0001'"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("21")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("")]
    public async Task UpdateAvatar_refuses_an_id_out_of_range_and_changes_nothing(string id)
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await RegisterAsync(client, "avatar0002", "avatarshow2");

        Assert.Equal(1, await StatusOfAsync(client, $"/id?command=updateAvatar&id={id}", access));

        Assert.Equal(DBNull.Value, await api.Db.ScalarAsync<object>("SELECT avatar_id FROM identity.player WHERE username = 'avatar0002'"));
    }

    [Fact]
    public async Task UpdateAvatar_without_a_live_token_changes_nothing()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        await RegisterAsync(client, "avatar0003", "avatarshow3");

        Assert.Equal(1, await StatusOfAsync(client, "/id?command=updateAvatar&id=5", null));
        Assert.Equal(1, await StatusOfAsync(client, "/id?command=updateAvatar&id=5", "not-a-token"));

        Assert.Equal(DBNull.Value, await api.Db.ScalarAsync<object>("SELECT avatar_id FROM identity.player WHERE username = 'avatar0003'"));
    }

    [Fact]
    public async Task The_constraint_rejects_an_avatar_id_out_of_range()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        await RegisterAsync(client, "avatar0004", "avatarshow4");

        var refused = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            // 61: one past the atlas the generation-B clients hold (V820 widened ck_player_avatar to 1..60).
            await using var bad = api.Db.Admin.CreateCommand("UPDATE identity.player SET avatar_id = 61 WHERE username = 'avatar0004'");
            await bad.ExecuteNonQueryAsync(Ct);
        });
        Assert.Equal(("23514", "ck_player_avatar"), (refused.SqlState, refused.ConstraintName));
    }

    private static async Task<string> RegisterAsync(HttpClient client, string username, string displayName)
    {
        using var reply = await ReadAsync(await client.PostAsJsonAsync(
            "/id",
            new { command = "register", username, password = "secret123", displayName, platformId = 5, deviceId = "d-1", hash = "x", timestamp = "1" },
            Ct));
        Assert.Equal(0, reply.RootElement.GetProperty("status").GetInt32());
        return reply.RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    private static async Task<int> StatusOfAsync(HttpClient client, string path, string? access)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (access is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", access);
        }

        using var reply = await ReadAsync(await client.SendAsync(request, Ct));
        return reply.RootElement.GetProperty("status").GetInt32();
    }

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    }
}
