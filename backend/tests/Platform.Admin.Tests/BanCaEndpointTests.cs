using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// Bắn Cá's admin page names its version (V591, step B2b), over HTTP through the real admin host and database: every route — the board,
/// the section's reads, every lever and the cancel — answers 400 when the query's <c>game</c> is absent, empty, unreadable or not a
/// version of Bắn Cá, and writes nothing (never a default to Thiềm Thừ, whose levers a forgetful call would move unseen). A version's
/// lever moves its own room alone; a lever on a room's one jackpot (pot 0) the version does not have (Hải Thần's room 4, whose two
/// jackpots are its gods', V605) answers 404 <c>no_room</c> — never a 409 "nothing", which still means there was nothing to do.
/// </summary>
public sealed class BanCaEndpointTests(PostgresFixture fixture)
{
    private const string Board = "/api/admin/ban-ca";

    private static readonly string[] Reads =
        [Board, "/api/admin/ban-ca/day", "/api/admin/ban-ca/sessions", "/api/admin/ban-ca/sessions/1", "/api/admin/ban-ca/stats", "/api/admin/ban-ca/players"];

    private static readonly (HttpMethod Method, string Path, object? Body)[] Writes =
    [
        (HttpMethod.Post, "/api/admin/ban-ca/rtp", new { room = 3, rtpBp = 9_000 }),
        (HttpMethod.Post, "/api/admin/ban-ca/pop", new { room = 3, playerId = 1 }),
        (HttpMethod.Delete, "/api/admin/ban-ca/pop?room=3", null),
        (HttpMethod.Post, "/api/admin/ban-ca/virtual", new { room = 3, enabled = false }),
        (HttpMethod.Post, "/api/admin/ban-ca/bots", new { enabled = false, mostPerDesk = 1 }),
    ];

    /// <summary>What a query's <c>game</c> may be and is refused: absent, empty, not a number, a number that is no version of Bắn Cá.</summary>
    private static readonly string?[] NoVersion = [null, "", "abc", "401", "0", "-400"];

    // The lab's sign-up closed: the levers act.
    private static readonly Dictionary<string, string?> Settings = new() { ["Identity:RegistrationOpen"] = "false" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_version_of_Ban_Ca_every_route_answers_400_and_writes_nothing()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System, Settings);
        using var client = await admin.SignedInAsync(Ct);

        var wrong = new List<string>();
        foreach (var game in NoVersion)
        {
            foreach (var path in Reads)
            {
                using var read = await client.GetAsync(new Uri(WithGame(path, game), UriKind.Relative), Ct);
                await ExpectAsync(read, HttpStatusCode.BadRequest, "bad_request", $"GET {WithGame(path, game)}", wrong);
            }

            foreach (var (method, path, body) in Writes)
            {
                using var write = await SendAsync(client, admin.Csrf, method, WithGame(path, game), body);
                await ExpectAsync(write, HttpStatusCode.BadRequest, "bad_request", $"{method} {WithGame(path, game)}", wrong);
            }
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        Assert.Equal("9600|9600|true|true|0", await db.ScalarAsync<string>(
            """
            SELECT (SELECT rtp_bp FROM game.banca_room WHERE game_id = 400 AND room_kind = 3) || '|'
                   || (SELECT rtp_bp FROM game.banca_room WHERE game_id = 2400 AND room_kind = 3) || '|'
                   || (SELECT enabled FROM game.banca_bot_settings WHERE game_id = 400) || '|'
                   || (SELECT enabled FROM game.banca_bot_settings WHERE game_id = 2400) || '|'
                   || (SELECT count(*) FROM audit.event WHERE action LIKE 'banca.%')
            """));

        // The same routes with a version answer: the check above refused the version, not the route.
        foreach (var game in new[] { "400", "2400" })
        {
            using var read = await client.GetAsync(new Uri(WithGame(Board, game), UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }
    }

    [Fact]
    public async Task A_versions_lever_moves_its_own_room_and_a_rooms_jackpot_it_lacks_answers_404_no_room()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System, Settings);
        using var client = await admin.SignedInAsync(Ct);

        using (var set = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/ban-ca/rtp?game=2400", new { room = 3, rtpBp = 9_100 }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        }

        Assert.Equal(9_100L, (long)JsonNode.Parse(await client.GetStringAsync(WithGame(Board, "2400"), Ct))!["rooms"]![1]!["rtpBp"]!);
        Assert.Equal(9_600L, (long)JsonNode.Parse(await client.GetStringAsync(WithGame(Board, "400"), Ct))!["rooms"]![1]!["rtpBp"]!);

        // Hải Thần's room 4 is a room (V605): its return is the room's, set as any other's.
        using (var set = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/ban-ca/rtp?game=2400", new { room = 4, rtpBp = 9_200 }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        }

        var room4 = JsonNode.Parse(await client.GetStringAsync(WithGame(Board, "2400"), Ct))!["rooms"]![2]!;
        Assert.Equal((4L, 9_200L), (room4["room"]!.GetValue<long>(), room4["rtpBp"]!.GetValue<long>()));

        // But it has no room's one jackpot (pot 0) — its two are its gods' —: every lever of pot 0 there is refused by name, nothing written.
        var wrong = new List<string>();
        foreach (var (method, path, body) in new (HttpMethod, string, object?)[]
        {
            (HttpMethod.Post, "/api/admin/ban-ca/pop?game=2400", new { room = 4, playerId = 1 }),
            (HttpMethod.Delete, "/api/admin/ban-ca/pop?room=4&game=2400", null),
            (HttpMethod.Post, "/api/admin/ban-ca/virtual?game=2400", new { room = 4, enabled = false }),
        })
        {
            using var refused = await SendAsync(client, admin.Csrf, method, path, body);
            await ExpectAsync(refused, HttpStatusCode.NotFound, "no_room", $"{method} {path}", wrong);
        }

        // Thiềm Thừ has room 4: nothing pending to cancel there is still a 409 "nothing".
        using (var nothing = await SendAsync(client, admin.Csrf, HttpMethod.Delete, "/api/admin/ban-ca/pop?room=4&game=400", null))
        {
            await ExpectAsync(nothing, HttpStatusCode.Conflict, "nothing", "DELETE /api/admin/ban-ca/pop?room=4&game=400", wrong);
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        Assert.Equal("banca.rtp.set:game:2400:room:3|banca.rtp.set:game:2400:room:4", await db.ScalarAsync<string>(
            "SELECT string_agg(action || ':' || target, '|' ORDER BY id) FROM audit.event WHERE action LIKE 'banca.%'"));

        // No order, and room 4's boards are its gods' two as V605 left them, off: none of pot 0.
        Assert.Equal("0|39:false:migration V605,79:false:migration V605", await db.ScalarAsync<string>(
            """
            SELECT (SELECT count(*) FROM game.banca_pop_order) || '|'
                   || (SELECT string_agg(pot_kind || ':' || enabled || ':' || changed_by, ',' ORDER BY pot_kind)
                         FROM game.banca_virtual_board WHERE game_id = 2400 AND room_kind = 4)
            """));
    }

    /// <summary>
    /// A jackpot by its pot (V605, step P4d): Hải Thần's room 4's gods' jackpots named by <c>pot</c> — 79, 39 — in the body or, to cancel, the
    /// query: a god's virtual pops turned on, nothing pending to cancel a 409 "nothing". A god's pot in a room without it is 404 "no_room";
    /// a pot that is none is 400, nothing written. Every write is audited to its pot.
    /// </summary>
    [Fact]
    public async Task A_gods_jackpot_is_named_by_its_pot_and_a_pot_that_is_none_answers_400()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System, Settings);
        using var client = await admin.SignedInAsync(Ct);

        using (var on = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/ban-ca/virtual?game=2400", new { room = 4, pot = 39, enabled = true }))
        {
            Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        }

        var wrong = new List<string>();
        using (var nothing = await SendAsync(client, admin.Csrf, HttpMethod.Delete, "/api/admin/ban-ca/pop?room=4&pot=79&game=2400", null))
        {
            await ExpectAsync(nothing, HttpStatusCode.Conflict, "nothing", "DELETE /api/admin/ban-ca/pop?room=4&pot=79&game=2400", wrong);
        }

        foreach (var (method, path, body, status, error) in new (HttpMethod, string, object?, HttpStatusCode, string)[]
        {
            (HttpMethod.Post, "/api/admin/ban-ca/pop?game=2400", new { room = 3, pot = 79, playerId = 1 }, HttpStatusCode.NotFound, "no_room"),
            (HttpMethod.Post, "/api/admin/ban-ca/virtual?game=400", new { room = 4, pot = 39, enabled = true }, HttpStatusCode.NotFound, "no_room"),
            (HttpMethod.Delete, "/api/admin/ban-ca/pop?room=3&pot=39&game=2400", null, HttpStatusCode.NotFound, "no_room"),
            (HttpMethod.Post, "/api/admin/ban-ca/pop?game=2400", new { room = 4, pot = 5, playerId = 1 }, HttpStatusCode.BadRequest, "bad_request"),
            (HttpMethod.Post, "/api/admin/ban-ca/virtual?game=2400", new { room = 4, pot = 1, enabled = true }, HttpStatusCode.BadRequest, "bad_request"),
            (HttpMethod.Delete, "/api/admin/ban-ca/pop?room=4&pot=40&game=2400", null, HttpStatusCode.BadRequest, "bad_request"),
        })
        {
            using var refused = await SendAsync(client, admin.Csrf, method, path, body);
            await ExpectAsync(refused, status, error, $"{method} {path}", wrong);
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        Assert.Equal("banca.virtual.set:game:2400:room:4:pot:39", await db.ScalarAsync<string>(
            "SELECT string_agg(action || ':' || target, '|' ORDER BY id) FROM audit.event WHERE action LIKE 'banca.%'"));
        Assert.Equal("0|39:true,79:false", await db.ScalarAsync<string>(
            """
            SELECT (SELECT count(*) FROM game.banca_pop_order) || '|'
                   || (SELECT string_agg(pot_kind || ':' || enabled, ',' ORDER BY pot_kind)
                         FROM game.banca_virtual_board WHERE game_id = 2400 AND room_kind = 4)
            """));
    }

    private static string WithGame(string path, string? game) =>
        game is null ? path : $"{path}{(path.Contains('?', StringComparison.Ordinal) ? '&' : '?')}game={Uri.EscapeDataString(game)}";

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string? csrf, HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-Token", csrf);
        return await client.SendAsync(request, Ct);
    }

    private static async Task ExpectAsync(HttpResponseMessage response, HttpStatusCode status, string error, string what, List<string> wrong)
    {
        var said = await response.Content.ReadAsStringAsync(Ct);
        if (response.StatusCode != status || said.Length == 0 || (string?)JsonNode.Parse(said)?["error"] != error)
        {
            wrong.Add($"{what}: {(int)response.StatusCode} {said}, {(int)status} {error} expected");
        }
    }
}
