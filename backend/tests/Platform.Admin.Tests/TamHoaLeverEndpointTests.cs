using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Games.TamHoa;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TamHoa;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's levers on Tam Hoa 602 through the REAL endpoints the panel uses — its chỉnh cầu (<c>/api/admin/games/602/tamhoa-*</c>, V792), the
/// shell's auto-lose (<c>/api/admin/games/602/auto-lose</c>, game.result_control) and the shell's jackpot pop on a gate 1..3 — and the game's
/// real store closing the round: through the endpoints, never a row written into the database. 🔴 The board never shows the result drawn at a
/// round's open: an open round shows no result at all, and a steered one the result shown and its source (contract §7).
/// </summary>
public sealed class TamHoaLeverEndpointTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_set_through_the_page_is_laid_by_the_next_close_and_its_result_reaches_the_board_only_then()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        // The gate set is never the one drawn: the board's result is then the set one, never the draw.
        var (drawn, _) = await world.CommitmentAsync(round.Id);
        var set = drawn % 3 + 1;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.TakeAsync(round.Id, player, Ct, (set, 3_000), (drawn, 2_000));

        // Refused before anything is written: another game's id, no CSRF token, no gate, a gate that is none.
        using (var elsewhere = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/601/tamhoa-result", new { result = set }))
        {
            Assert.Equal(HttpStatusCode.NotFound, elsewhere.StatusCode);
        }

        using (var forged = await SendAsync(client, csrf: null, HttpMethod.Post, "/api/admin/games/602/tamhoa-result", new { result = set }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forged.StatusCode);
        }

        foreach (var wrong in new object[] { new { note = "no gate" }, new { result = 0 }, new { result = 4 } })
        {
            using var refused = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/602/tamhoa-result", wrong);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.tamhoa_result_override"));

        using (var written = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/602/tamhoa-result", new { result = set, note = "thử" }))
        {
            Assert.Equal(HttpStatusCode.OK, written.StatusCode);
            var result = JsonNode.Parse(await written.Content.ReadAsStringAsync(Ct))!["result"]!;
            Assert.Equal(set, (int)result["result"]!);
            Assert.Equal("admin:labadmin", (string)result["createdBy"]!);
        }

        // 🔴 Open: no result, no source, no reels — and nothing of the draw anywhere in the board.
        var open = await GetAsync(client, "/api/admin/games/602/tamhoa-table");
        Assert.Null(open["round"]!["result"]);
        Assert.Null(open["round"]!["source"]);
        Assert.Null(open["round"]!["reels"]);
        Assert.Null(open["round"]!["houseNet"]);
        Assert.Equal(set, (int)open["pending"]!["result"]!);
        Assert.Equal(
            $$"""[{"gate":{{Math.Min(set, drawn)}},"stake":{{(set < drawn ? 3_000 : 2_000)}},"players":1},{"gate":{{Math.Max(set, drawn)}},"stake":{{(set < drawn ? 2_000 : 3_000)}},"players":1}]""",
            open["gates"]!.ToJsonString());
        // The gate set: 3,000 x 2.94 back of 5,000 staked. The drawn: 2,000 x 2.94.
        var preview = await GetAsync(client, $"/api/admin/games/602/tamhoa-preview?result={set}");
        Assert.Equal((set, 5_000L, 8_820L, -3_820L), ((int)preview["result"]!, (long)preview["staked"]!, (long)preview["returned"]!, (long)preview["houseNet"]!));
        foreach (var bad in new[] { "0", "4", "a", "" })
        {
            using var refused = await client.GetAsync(new Uri($"/api/admin/games/602/tamhoa-preview?result={bad}", UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal((set, ResultSource.AdminSet), (close.Result!.Value, close.Source!.Value));
        var closed = await GetAsync(client, "/api/admin/games/602/tamhoa-table");
        Assert.Equal((set, (int)ResultSource.AdminSet), ((int)closed["round"]!["result"]!, (int)closed["round"]!["source"]!));
        Assert.Equal(close.Reels!.Symbols, closed["round"]!["reels"]!.AsArray().Select(symbol => (int)symbol!));
        Assert.Equal(-3_820L, (long)closed["round"]!["houseNet"]!);
        Assert.Null(closed["pending"]);

        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(100_000L - 5_000L + 8_820L, await world.BalanceAsync(player.Main, Ct));
        var byNumber = await GetAsync(client, $"/api/admin/games/602/tamhoa-table?counter={round.Counter}");
        Assert.Equal((round.Counter, 3), ((long)byNumber["round"]!["counter"]!, (int)byNumber["round"]!["status"]!));
        var line = Assert.Single(byNumber["history"]!.AsArray())!;
        Assert.Equal((set, (int)ResultSource.AdminSet, 5_000L, 8_820L), ((int)line["result"]!, (int)line["source"]!, (long)line["stake"]!, (long)line["returned"]!));
        using (var zero = await client.GetAsync(new Uri("/api/admin/games/602/tamhoa-table?counter=0", UriKind.Relative), Ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);
        }

        using var clear = await SendAsync(client, admin.Csrf, HttpMethod.Delete, "/api/admin/games/602/tamhoa-result", body: null);
        Assert.False((bool)JsonNode.Parse(await clear.Content.ReadAsStringAsync(Ct))!["cleared"]!);
    }

    /// <summary>
    /// Auto thua at 100 % through the shell's page: the close lays a gate the real player's lone stake is not on — lost whole —, and the round
    /// is marked auto-lose (contract §8.3).
    /// </summary>
    [Fact]
    public async Task Auto_lose_set_through_the_page_makes_the_close_lay_a_gate_the_real_player_loses_on()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.SignUpClosed);

        using (var set = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/602/auto-lose", new { percent = 100 }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        }

        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.TakeAsync(round.Id, player, Ct, (1, 10_000));

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.NotEqual(1, close.Result);
        var board = await GetAsync(client, "/api/admin/games/602/tamhoa-table");
        Assert.Equal(((int)ResultSource.AutoLose, 10_000L), ((int)board["round"]!["source"]!, (long)board["round"]!["houseNet"]!));

        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(90_000L, await world.BalanceAsync(player.Main, Ct));
    }

    /// <summary>
    /// The shell's jackpot pop, the game's switch ON (the lead: a jackpot test runs with it on): a gate 1..3 — 0 and 4 are none —, asked of the
    /// round taking bets, popped by its close on that gate's four coins and marked so on the board; refused while a set result waits.
    /// </summary>
    [Fact]
    public async Task The_shells_jackpot_pop_takes_a_gate_1_to_3_and_the_close_pops_it()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db, jackpot: true);
        using var client = await admin.SignedInAsync(Ct);
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.TakeAsync(round.Id, player, Ct, (3, 10_000));

        foreach (var gate in new[] { 0, 4 })
        {
            using var none = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/602/jackpot-pop", new { gate });
            Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        }

        // A set result waiting comes first: the ask is refused "forced", nothing asked.
        using (var set = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/602/tamhoa-result", new { result = 1 }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        }

        using (var forced = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/602/jackpot-pop", new { gate = 3 }))
        {
            Assert.Equal(HttpStatusCode.OK, forced.StatusCode);
            var answer = JsonNode.Parse(await forced.Content.ReadAsStringAsync(Ct))!;
            Assert.Equal(("not_asked", "forced", round.Counter), ((string)answer["status"]!, (string)answer["reason"]!, (long)answer["gn"]!));
        }

        using (var clear = await SendAsync(client, admin.Csrf, HttpMethod.Delete, "/api/admin/games/602/tamhoa-result", body: null))
        {
            Assert.Equal(HttpStatusCode.OK, clear.StatusCode);
        }

        using (var asked = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/602/jackpot-pop", new { gate = 3 }))
        {
            Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
            var answer = JsonNode.Parse(await asked.Content.ReadAsStringAsync(Ct))!;
            Assert.Equal(("asked", round.Counter), ((string)answer["status"]!, (long)answer["gn"]!));
        }

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal((3, ResultSource.Jackpot), (close.Result!.Value, close.Source!.Value));
        var board = await GetAsync(client, "/api/admin/games/602/tamhoa-table");
        Assert.Equal(((int)ResultSource.Jackpot, "[3,3,3,3]"), ((int)board["round"]!["source"]!, board["round"]!["reels"]!.ToJsonString()));
        var ask = board["jackpot"]!["asks"]!.AsArray()[0]!;
        Assert.Equal((3, 2), ((int)ask["gate"]!, (int)ask["status"]!));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2"));
    }

    /// <summary>The same pop, the game's jackpot switch off (as it comes in): refused before its ask function, nothing asked.</summary>
    [Fact]
    public async Task The_shells_jackpot_pop_is_refused_while_the_switch_is_off()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.OpenAsync(lease, Ct);

        using (var gate3 = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/602/jackpot-pop", new { gate = 3 }))
        {
            Assert.Equal(HttpStatusCode.Conflict, gate3.StatusCode);
            Assert.Equal("disabled", (string)JsonNode.Parse(await gate3.Content.ReadAsStringAsync(Ct))!["error"]!);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
    }

    /// <summary>The admin host of a Hitclub portal over <paramref name="db"/>, sign-up closed (the levers' lab gate), Tam Hoa's jackpot on or off.</summary>
    private static AdminOverDatabase Hitclub(TestDatabase db, bool jackpot = false) => new(
        db,
        new FakeTimeProvider(DateTimeOffset.UtcNow),
        new Dictionary<string, string?>
        {
            [Portal.ConfigurationKey] = "hitclub",
            ["Identity:RegistrationOpen"] = "false",
            [$"Jackpot:Games:{TamHoaGame.GameId}:Enabled"] = jackpot ? "true" : "false",
        },
        services: services => services.AddSingleton<IPortalStampReader>(new Stamp("hitclub")));

    private static async Task<JsonNode> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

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
