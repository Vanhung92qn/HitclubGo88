using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Games.Plinko;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Plinko;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's levers on Plinko 608 through the REAL endpoints the panel uses (<c>/api/admin/games/608/plinko-*</c>, V891, V892) and the
/// game's real store taking the drop that follows: through the endpoints, never a row written into the database.
/// 🔴 A pop is ordered for ONE player's next drop at ONE bet level, and the drop must be of the ball count ordered: the page says so,
/// and these prove the order lies there until exactly that drop comes (contract §14).
/// </summary>
public sealed class PlinkoLeverEndpointTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private const string Board = "/api/admin/games/608/plinko-board";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_ordered_pop_written_through_the_page_pops_that_bet_levels_jackpot_on_the_players_next_drop()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = await PlinkoWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var username = $"user{player.Id}";

        // Refused before anything is written: another game's id, no CSRF token, a bet level the game has none of, a ball count it
        // drops none of, a bin off the board, an order with no player, and a player there is none of.
        using (var elsewhere = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/607/plinko-pop", new { username, stake = 500, balls = 10 }))
        {
            Assert.Equal(HttpStatusCode.NotFound, elsewhere.StatusCode);
        }

        using (var forged = await SendAsync(client, csrf: null, HttpMethod.Post, "/api/admin/games/608/plinko-pop", new { username, stake = 500, balls = 10 }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forged.StatusCode);
        }

        foreach (var wrong in new object[] { new { username, stake = 250, balls = 10 }, new { username, stake = 500, balls = 11 }, new { stake = 500, balls = 10 } })
        {
            using var refused = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/608/plinko-pop", wrong);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        foreach (var wrong in new object[]
                 {
                     new { username, steps = Enumerable.Repeat(1, 11).ToArray() },
                     new { username, steps = new[] { 8, 1, 1, 1, 1, 1, 1, 1, 1, 1 } },
                     new { username, steps = PlinkoWorld.TenSmall, stake = 250L },
                 })
        {
            using var refused = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/608/plinko-order", wrong);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        using (var nobody = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/608/plinko-pop", new { username = "nobody", stake = 500, balls = 10 }))
        {
            Assert.Equal(HttpStatusCode.NotFound, nobody.StatusCode);
            Assert.Equal("no_such_player", (string)JsonNode.Parse(await nobody.Content.ReadAsStringAsync(Ct))!["error"]!);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.plinko_force"));

        // The order: ten balls at 500, every one of them in the middle bin, which is what fills the Spin Bonus bar.
        using (var written = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/608/plinko-pop", new { username, stake = 500, balls = 10 }))
        {
            Assert.Equal(HttpStatusCode.NoContent, written.StatusCode);
        }

        var waiting = (await BoardAsync(client))["orders"]!.AsArray();
        var order = Assert.Single(waiting)!;
        Assert.Equal((username, true, 500L, 10), (
            (string)order["username"]!, (bool)order["pop"]!, (long)order["stake"]!, order["steps"]!.AsArray().Count));
        Assert.All(order["steps"]!.AsArray(), step => Assert.Equal(0, (int)step!));
        Assert.Equal("admin:labadmin", (string)order["createdBy"]!);

        // 🔴 Not the drop the order names: thirty balls at 500, then ten at 100. Neither pops, and the order is still waiting.
        foreach (var (stake, balls) in new[] { (500L, 30), (100L, 10) })
        {
            var other = await world.SpinAsync(player, stake, balls, Ct);
            Assert.False(other.Taken!.Jackpot);
            Assert.Single((await BoardAsync(client))["orders"]!.AsArray());
        }

        var seed = await world.PoolAsync(500, Ct);
        var taken = (await world.SpinAsync(player, 500, 10, Ct)).Taken!;
        Assert.True(taken.Jackpot);
        Assert.Equal(seed + taken.TotalBet / 100, taken.JackpotWon);

        var after = await BoardAsync(client);
        Assert.Empty(after["orders"]!.AsArray());
        var pool = after["pools"]!.AsArray().Single(line => (long)line!["stake"]! == 500)!;
        // The pool paid all of itself and the house put its seed back: 5,000 balls at the level, whatever it had grown to.
        Assert.Equal(
            (1L, taken.JackpotWon, (long)PlinkoGame.JackpotSeedStakes * 500),
            ((long)pool["pops"]!, (long)pool["lastPopWon"]!, (long)pool["amount"]!));
        Assert.Equal(3L, (long)after["period"]!["spins"]!);
        Assert.Equal(taken.JackpotWon, (long)after["period"]!["jackpotWon"]!);
        Assert.Equal(taken.SpinId, (long)after["spins"]!.AsArray()[0]!["id"]!);
        // The source the row kept: laid by an operator (OutcomeSource.Forced), not drawn.
        Assert.Equal((int)OutcomeSource.Forced, (int)after["spins"]!.AsArray()[0]!["outcomeFrom"]!);
    }

    [Fact]
    public async Task The_auto_lose_dial_and_the_cancel_button_are_the_pages_and_the_next_drop_obeys_them()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = await PlinkoWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var username = $"user{player.Id}";

        foreach (var wrong in new object[] { new { bp = 10_001 }, new { bp = -1 }, new { note = "no dial" } })
        {
            using var refused = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/608/plinko-auto-lose", wrong);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        using (var set = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/608/plinko-auto-lose", new { bp = 10_000 }))
        {
            Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);
        }

        Assert.Equal(10_000, (int)(await BoardAsync(client))["autoLoseBp"]!);
        Assert.Equal("admin:labadmin", await db.ScalarAsync<string>("SELECT changed_by FROM game.plinko_lever WHERE game_id = 608"));

        // Every ball of an auto-lost drop comes from the middle bin or the 0.2x pair, so it gives back less than it cost.
        var lost = (await world.SpinAsync(player, 100, 10, Ct)).Taken!;
        Assert.True(lost.Paid < lost.TotalBet);
        Assert.Equal((short)OutcomeSource.AutoLost, await db.ScalarAsync<short>($"SELECT outcome_from FROM game.plinko_spin WHERE id = {lost.SpinId}"));

        // An order, then the cancel button: nothing waits, and cancelling nothing is a 404.
        using (var written = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/608/plinko-order", new { username, steps = PlinkoWorld.TenWithA150 }))
        {
            Assert.Equal(HttpStatusCode.NoContent, written.StatusCode);
        }

        Assert.Single((await BoardAsync(client))["orders"]!.AsArray());
        using (var cancelled = await SendAsync(client, admin.Csrf, HttpMethod.Delete, $"/api/admin/games/608/plinko-order?username={username}", body: null))
        {
            Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
        }

        Assert.Empty((await BoardAsync(client))["orders"]!.AsArray());
        using (var again = await SendAsync(client, admin.Csrf, HttpMethod.Delete, $"/api/admin/games/608/plinko-order?username={username}", body: null))
        {
            Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        }

        // The order is gone, so the drop that follows is drawn, not laid.
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.plinko_force WHERE status = 3"));
    }

    /// <summary>The admin host of a Hitclub portal over <paramref name="db"/>, sign-up closed: the lab gate of every lever.</summary>
    private static AdminOverDatabase Hitclub(TestDatabase db) => new(
        db,
        new FakeTimeProvider(DateTimeOffset.UtcNow),
        new Dictionary<string, string?>
        {
            [Portal.ConfigurationKey] = "hitclub",
            ["Identity:RegistrationOpen"] = "false",
        },
        services: services => services.AddSingleton<IPortalStampReader>(new Stamp("hitclub")));

    /// <summary>The board of today, the business day the host is on.</summary>
    private static async Task<JsonNode> BoardAsync(HttpClient client)
    {
        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        var day = today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        using var response = await client.GetAsync(new Uri($"{Board}?from={day}&to={day}", UriKind.Relative), Ct);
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
