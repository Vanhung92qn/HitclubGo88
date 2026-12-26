using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// A route's game id past the smallint every store takes it as (<c>{id:int}</c>, cast to short): it would wrap onto another game —
/// 65552 onto 16, 65636 and -65436 onto Tài Xỉu's 100 — and read its board or write its switch, its result, its auto-lose, its jackpot
/// under that game's name. Every handler that hands the id on as it came refuses it as not found, before anything is read or written;
/// Xóc Đĩa's room, read from the query, is held to its game's rooms on its reads as on its writes: six, 2009's ten (V800).
/// </summary>
public sealed class GameIdRangeEndpointTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Each handler that casts the route's id as it came, with a request it would act on.</summary>
    private static readonly (string Method, string Path, object? Body)[] Routes =
    [
        ("POST", "switch", new { open = false, note = "thử" }),
        ("GET", "table", null),
        ("GET", "result", null),
        ("POST", "result", new { die1 = 1, die2 = 2, die3 = 3 }),
        ("DELETE", "result", null),
        ("GET", "auto-lose", null),
        ("POST", "auto-lose", new { percent = 50 }),
        ("GET", "baucua-table", null),
        ("GET", "baucua-day", null),
        ("GET", "baucua-round/1", null),
        ("GET", "baucua-result", null),
        ("POST", "baucua-result", new { die1 = 1, die2 = 2, die3 = 3 }),
        ("DELETE", "baucua-result", null),
        ("GET", "xocdia-table?room=0", null),
        ("GET", "xocdia-result?room=0", null),
        ("POST", "xocdia-result?room=0", new { coin1 = 0, coin2 = 1, coin3 = 0, coin4 = 1 }),
        ("DELETE", "xocdia-result?room=0", null),
        ("POST", "jackpot-pop", new { gate = 0 }),
        ("GET", "baccarat-result", null),
        ("POST", "baccarat-result", new { winner = 1, playerPair = false, bankerPair = false }),
        ("DELETE", "baccarat-result", null),
    ];

    [Fact]
    public async Task A_game_id_past_smallint_is_not_found_on_every_handler_and_nothing_of_the_game_it_wraps_onto_is_read_or_written()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        await admin.StepUpAsync(client, Ct);

        // The game 65636 wraps onto has a switch to write (V012): the refusal is the guard's, not the store's.
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.game_switch WHERE game_id = 100"));
        var before = await StateAsync(db);

        var asked = 0;
        foreach (var id in new long[] { 65552, 65636, -65436, int.MaxValue, int.MinValue })
        {
            Assert.NotEqual(id, (short)id);
            foreach (var (method, path, body) in Routes)
            {
                using var response = await SendAsync(client, admin.Csrf, new HttpMethod(method), $"/api/admin/games/{id}/{path}", body);
                var text = await response.Content.ReadAsStringAsync(Ct);
                Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{method} {id}/{path}: {(int)response.StatusCode} {text}");
                Assert.Equal("not_found", (string)JsonNode.Parse(text)!["error"]!);
                asked++;
            }
        }

        Assert.Equal(Routes.Length * 5, asked);
        Assert.Equal(before, await StateAsync(db));
    }

    [Theory]
    [InlineData("xocdia-table")]
    [InlineData("xocdia-result")]
    public async Task Xoc_Dia_reads_hold_the_room_to_its_games_rooms_as_its_writes_do(string path)
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);

        // 65536 would wrap onto room 0, -1 is no room.
        foreach (var room in new[] { 65536, 6, -1 })
        {
            using var response = await client.GetAsync(new Uri($"/api/admin/games/9/{path}?room={room}", UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var room5 = await client.GetAsync(new Uri($"/api/admin/games/9/{path}?room=5", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, room5.StatusCode);

        // 2009: its six tables and its four house rooms, Long to Phụng (rooms 6 to 9); an eleventh is none.
        foreach (var room in new[] { 0, 6, 9 })
        {
            using var response = await client.GetAsync(new Uri($"/api/admin/games/2009/{path}?room={room}", UriKind.Relative), Ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"2009 room {room}: {(int)response.StatusCode}");
        }

        using var room10 = await client.GetAsync(new Uri($"/api/admin/games/2009/{path}?room=10", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, room10.StatusCode);
    }

    /// <summary>What a wrapped id could have changed: every audit, the switches, the result levers, the jackpot asks.</summary>
    private static Task<string> StateAsync(TestDatabase db) => db.ScalarAsync<string>(
        """
        SELECT concat_ws(' | ',
            (SELECT count(*) FROM audit.event),
            (SELECT string_agg(concat_ws(',', game_id, open, changed_by), ';' ORDER BY game_id) FROM game.game_switch),
            (SELECT count(*) FROM game.result_control),
            (SELECT count(*) FROM game.jackpot_pop))
        """);

    /// <summary>The admin host of a Hitclub portal over <paramref name="db"/>, sign-up closed: every lever would act.</summary>
    private static AdminOverDatabase Hitclub(TestDatabase db) => new(
        db,
        new FakeTimeProvider(DateTimeOffset.UtcNow),
        new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub", ["Identity:RegistrationOpen"] = "false" },
        services: services => services.AddSingleton<IPortalStampReader>(new Stamp("hitclub")));

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string? csrf, HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (csrf is not null)
        {
            request.Headers.Add("X-CSRF-Token", csrf);
        }

        return await client.SendAsync(request, Ct);
    }

    /// <summary>The database stamped as the portal's, as its migrator stamps it (PortalGuard reads it before the host starts).</summary>
    private sealed class Stamp(string portal) : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(portal);
    }
}
