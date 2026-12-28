using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The rooms of the lobby's "Livestream" tile (docs/cong/THIET-KE-SANH-DOI-B.md §6) through the real API of a hitclub portal, on a real
/// database, asked at the URL the profile names (<c>server_vg.live_casino.list</c>) as the scene asks (T585/LiveStreamRoom.ts:94-113).
/// </summary>
public sealed class GenBLiveCasinoTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/ahit")]
    [InlineData("/8go88")]
    public async Task The_scene_gets_the_ten_tables_each_as_its_switch_stands_now(string configName)
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        using var profile = JsonDocument.Parse(await client.GetStringAsync(new Uri(configName + "?key=1", UriKind.Relative), Ct));
        // The object the client keeps whole, read as .list; ".launch" is asked only for a room of another studio, and none is one.
        var casino = profile.RootElement.GetProperty("server_vg").GetProperty("live_casino");
        Assert.Equal("""{"list":"https://lab.example/api/live-casino/list"}""", casino.GetRawText());
        var list = new Uri(casino.GetProperty("list").GetString()!).AbsolutePath;

        // A new database has every game closed: all ten are listed, each under maintenance.
        var closed = await RoomsAsync(client, list);
        Assert.Equal(10, closed.Count);
        Assert.All(closed, room => Assert.Equal(2, room.GetProperty("status").GetInt32()));

        var switches = new GameSwitchStore(api.Db.App);
        foreach (var game in new short[] { 2305, 328 })
        {
            Assert.NotNull(await switches.SetAsync(game, open: true, "the tests", null, Ct));
        }

        var rooms = await RoomsAsync(client, list);
        Assert.Equal(
            ["qs_txgo-101", "lctp_baccarat_77779"],
            rooms.Where(room => room.GetProperty("status").GetInt32() == 1).Select(room => room.GetProperty("game_id").GetString()));
        Assert.Equal(
            """{"game_id":"qs_txgo-101","provider":"inhouse","group":"sicbo","game_name":"T\u00E0i X\u1EC9u Live","icon":"inhouse_tx_live","is_hot":true,"index":1,"status":1}""",
            rooms[0].GetRawText());

        // The two images of ours are served where the rooms name them, as PNGs.
        foreach (var icon in rooms.Select(room => room.GetProperty("icon").GetString()!).Where(icon => icon.StartsWith('/')).ToList())
        {
            using var image = await client.GetAsync(new Uri(icon, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.OK, image.StatusCode);
            Assert.Equal("image/png", image.Content.Headers.ContentType!.MediaType);
        }

        Assert.NotNull(await switches.SetAsync(2305, open: false, "the tests", null, Ct));
        Assert.Equal(2, (await RoomsAsync(client, list))[0].GetProperty("status").GetInt32());
    }

    private static async Task<List<JsonElement>> RoomsAsync(HttpClient client, string path)
    {
        using var reply = JsonDocument.Parse(await client.GetStringAsync(new Uri(path, UriKind.Relative), Ct));
        Assert.Equal("OK", reply.RootElement.GetProperty("status").GetString());
        return [.. reply.RootElement.GetProperty("data").EnumerateArray().Select(room => room.Clone())];
    }

    private async Task<ApiOverDatabase> ApiAsync() =>
        new(
            await fixture.CreateDatabaseAsync(),
            null,
            new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub", ["Identity:RegistrationOpen"] = "false" },
            s => s.AddSingleton<IPortalStampReader>(new HitclubStamp()));

    private sealed class HitclubStamp : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("hitclub");
    }
}
