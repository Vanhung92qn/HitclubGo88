using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Games.BatMon;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.BatMon;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's levers on Bát Môn 601 through the REAL endpoints the panel uses — its chỉnh cầu (<c>/api/admin/games/601/batmon-*</c>, V752), the
/// shell's auto-lose (<c>/api/admin/games/601/auto-lose</c>, game.result_control) and the shell's jackpot pop on a gate 0..7 — and the game's
/// real store closing the round: through the endpoints, never a row written into the database.
/// </summary>
public sealed class BatMonLeverEndpointTests(PostgresFixture fixture)
{
    /// <summary>Wheels 0 and 1 on gate 2, wheel 2 on 5, wheel 3 on 7.</summary>
    private static readonly int[] Set = [2, 2, 5, 7];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_set_through_the_page_is_laid_by_the_next_close_and_its_cells_reach_the_board_only_then()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.TakeAsync(round.Id, player, Ct, (5, 3_000));

        // Refused before anything is written: another game's id, no CSRF token, three wheels, the jackpot's pattern.
        using (var elsewhere = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/2415/batmon-result", new { gates = Set }))
        {
            Assert.Equal(HttpStatusCode.NotFound, elsewhere.StatusCode);
        }

        using (var forged = await SendAsync(client, csrf: null, HttpMethod.Post, "/api/admin/games/601/batmon-result", new { gates = Set }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forged.StatusCode);
        }

        foreach (var wrong in new[] { new[] { 2, 2, 5 }, new[] { 4, 4, 4, 4 } })
        {
            using var refused = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/601/batmon-result", new { gates = wrong });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.batmon_result_override"));

        using (var set = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/601/batmon-result", new { gates = Set, note = "thử" }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
            var result = JsonNode.Parse(await set.Content.ReadAsStringAsync(Ct))!["result"]!;
            Assert.Equal(Set, result["gates"]!.AsArray().Select(gate => (int)gate!));
            Assert.Equal("admin:labadmin", (string)result["createdBy"]!);
        }

        var open = await GetAsync(client, "/api/admin/games/601/batmon-table");
        Assert.Null(open["round"]!["cells"]);
        Assert.Null(open["round"]!["bonus"]);
        Assert.Equal(Set, open["pending"]!["gates"]!.AsArray().Select(gate => (int)gate!));
        // Gate 5 counts wheel 2 alone: ×2 without its X2 cell under the ball, ×3 with it.
        var preview = await GetAsync(client, "/api/admin/games/601/batmon-preview?gates=2,2,5,7");
        Assert.Equal(
            (3_000L, 6_000L, 9_000L, -3_000L, -6_000L),
            ((long)preview["staked"]!, (long)preview["leastReturned"]!, (long)preview["mostReturned"]!, (long)preview["leastHouseNet"]!, (long)preview["mostHouseNet"]!));
        Assert.Null(preview["returned"]);
        foreach (var bad in new[] { "2,2,5", "8,2,5,7", "3,3,3,3", "a,b,c,d" })
        {
            using var refused = await client.GetAsync(new Uri($"/api/admin/games/601/batmon-preview?gates={bad}", UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(BatMonLever.SetResult, close.Lever);
        Assert.Equal(Set, close.Outcome!.Gates);
        var closed = await GetAsync(client, "/api/admin/games/601/batmon-table");
        Assert.Equal(Wheels.CellsOfGates(Set), closed["round"]!["cells"]!.AsArray().Select(cell => (int)cell!));
        Assert.Equal(close.Bonus!.Gates, closed["round"]!["bonusGates"]!.AsArray().Select(gate => (int)gate!));
        var multiplier = Paytable.Multiplier(5, close.Outcome, close.Bonus);
        Assert.Equal(3_000L - (3_000L * multiplier), (long)closed["round"]!["houseNet"]!);
        Assert.Null(closed["pending"]);

        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(100_000L - 3_000L + (3_000L * multiplier), await world.BalanceAsync(player.Main, Ct));
        var byNumber = await GetAsync(client, $"/api/admin/games/601/batmon-table?counter={round.Counter}");
        Assert.Equal((round.Counter, 3), ((long)byNumber["round"]!["counter"]!, (int)byNumber["round"]!["status"]!));
        using (var zero = await client.GetAsync(new Uri("/api/admin/games/601/batmon-table?counter=0", UriKind.Relative), Ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);
        }

        using var clear = await SendAsync(client, admin.Csrf, HttpMethod.Delete, "/api/admin/games/601/batmon-result", body: null);
        Assert.False((bool)JsonNode.Parse(await clear.Content.ReadAsStringAsync(Ct))!["cleared"]!);
    }

    /// <summary>
    /// Auto thua at 100 % through the shell's page: the close lays, of the 4,088 fair outcomes and under the X2 cells it drew first, one the house
    /// keeps the most on (contract §8.3) — the real player's lone stake on gate 0 lost whole.
    /// </summary>
    [Fact]
    public async Task Auto_lose_set_through_the_page_makes_the_close_lay_an_outcome_the_real_player_loses_on()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.SignUpClosed);

        using (var set = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/601/auto-lose", new { percent = 100 }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        }

        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.TakeAsync(round.Id, player, Ct, (0, 10_000));

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(BatMonLever.AutoLose, close.Lever);
        Assert.DoesNotContain(0, close.Outcome!.Gates);
        var board = await GetAsync(client, "/api/admin/games/601/batmon-table");
        Assert.Equal((2, 10_000L), ((int)board["round"]!["lever"]!, (long)board["round"]!["houseNet"]!));

        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(90_000L, await world.BalanceAsync(player.Main, Ct));
    }

    /// <summary>
    /// The shell's jackpot pop takes Bát Môn's eight gates — 7 is a gate, 8 is not —, and refuses while the game's jackpot switch is off (the
    /// switch stays off until the owner turns it on).
    /// </summary>
    [Fact]
    public async Task The_shells_jackpot_pop_takes_a_gate_0_to_7_and_is_refused_while_the_switch_is_off()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.OpenAsync(lease, Ct);

        using (var gate8 = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/601/jackpot-pop", new { gate = 8 }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, gate8.StatusCode);
        }

        using (var gate7 = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/601/jackpot-pop", new { gate = 7 }))
        {
            Assert.Equal(HttpStatusCode.Conflict, gate7.StatusCode);
            Assert.Equal("disabled", (string)JsonNode.Parse(await gate7.Content.ReadAsStringAsync(Ct))!["error"]!);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
    }

    /// <summary>The admin host of a Hitclub portal over <paramref name="db"/>, sign-up closed (the levers' lab gate).</summary>
    private static AdminOverDatabase Hitclub(TestDatabase db) => new(
        db,
        new FakeTimeProvider(DateTimeOffset.UtcNow),
        new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub", ["Identity:RegistrationOpen"] = "false" },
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
