using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Games.Aviator;
using Games.Aviator.Classic;
using Games.Aviator.SunPhung;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Aviator;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// Aviator's crash lever, board and jackpot ask through the REAL endpoints the panel uses (<c>/api/admin/games/{id}/aviator-*</c>,
/// <c>/jackpot-pop</c>), for every version <see cref="AviatorVersions"/> names, each on its own numbers: its ceiling (Sun Phung ×100,
/// Classic ×900 — ordinary rounds held below its jackpot) and its curve (when its bird reaches the rate set in flight); its jackpot asked on
/// gate 0 alone, its board saying whether its jackpot runs; a refusal in flight said by its own reason. A gid of no version is not found,
/// before anything is written. Each host is made on the line after its database: it owns it and drops it when disposed, so nothing can
/// throw between the two and leave the database behind.
/// </summary>
public sealed class AviatorAdminEndpointTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Classic_takes_its_ceiling_of_x900_refuses_x901_and_moves_its_flight_on_its_own_curve()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, game: AviatorVersions.ClassicGameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);

        // One hundredth past the ceiling: refused before anything is written.
        using (var over = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/2506/aviator-crash", new { crashRate = 90_001 }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, over.StatusCode);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.aviator_crash_order"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'aviator.crash.%'"));

        using (var set = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/2506/aviator-crash", new { crashRate = 90_000, note = "thử" }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
            var answer = JsonNode.Parse(await set.Content.ReadAsStringAsync(Ct))!;
            Assert.Equal(("ground", round.Gn), ((string)answer["phase"]!, (long)answer["gn"]!));
        }

        var waiting = await GetAsync(client, "/api/admin/games/2506/aviator-table");
        Assert.Equal((90_000, round.Gn), ((int)waiting["pending"]!["crashRate"]!, (long)waiting["pending"]!["gn"]!));

        // The take-off lays the order: the round flies to ×900, on Classic's curve.
        await world.LiftAsync(lease, round.Id, crashRate: 150, cancellationToken: Ct);
        var flying = await GetAsync(client, "/api/admin/games/2506/aviator-table");
        Assert.Equal((90_000, ClassicRules.Curve.MsOf(90_000)), ((int)flying["round"]!["crashRate"]!, (long)flying["round"]!["crashMs"]!));

        // Moved in flight, its crash comes when Classic's bird reaches ×5 — not when Sun Phung's would.
        using (var moved = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/2506/aviator-crash", new { crashRate = 500 }))
        {
            Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
            var answer = JsonNode.Parse(await moved.Content.ReadAsStringAsync(Ct))!;
            Assert.Equal(("flight", round.Gn, 90_000), ((string)answer["phase"]!, (long)answer["gn"]!, (int)answer["fromRate"]!));
        }

        Assert.NotEqual(ClassicRules.Curve.MsOf(500), SunPhungRules.Curve.MsOf(500));
        var moved500 = await GetAsync(client, "/api/admin/games/2506/aviator-table");
        Assert.Equal((500, ClassicRules.Curve.MsOf(500)), ((int)moved500["round"]!["crashRate"]!, (long)moved500["round"]!["crashMs"]!));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM audit.event WHERE action = 'aviator.crash.set' AND target = 'game:2506' AND detail->>'phase' = 'flight' AND (detail->>'fromRate')::int = 90000"));

        // Its day and its rounds answer too; the order it laid is spent, nothing to clear.
        Assert.NotNull((await GetAsync(client, "/api/admin/games/2506/aviator-day"))["totals"]);
        Assert.Equal(round.Gn, (long)(await GetAsync(client, $"/api/admin/games/2506/aviator-round/{round.Gn}"))["round"]!["gn"]!);
        using var clear = await SendAsync(client, admin.Csrf, HttpMethod.Delete, "/api/admin/games/2506/aviator-crash", body: null);
        Assert.Equal(HttpStatusCode.OK, clear.StatusCode);
        Assert.False((bool)JsonNode.Parse(await clear.Content.ReadAsStringAsync(Ct))!["cleared"]!);
    }

    [Fact]
    public async Task Sun_Phung_is_as_it_was_x100_taken_x101_refused_on_its_own_curve()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, game: AviatorVersions.SunPhungGameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);

        using (var over = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/506/aviator-crash", new { crashRate = 10_100 }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, over.StatusCode);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.aviator_crash_order"));
        using (var set = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/506/aviator-crash", new { crashRate = 10_000 }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
            Assert.Equal("ground", (string)JsonNode.Parse(await set.Content.ReadAsStringAsync(Ct))!["phase"]!);
        }

        await world.LiftAsync(lease, round.Id, crashRate: 150, cancellationToken: Ct);
        using (var moved = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/506/aviator-crash", new { crashRate = 500 }))
        {
            Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
            Assert.Equal(10_000, (int)JsonNode.Parse(await moved.Content.ReadAsStringAsync(Ct))!["fromRate"]!);
        }

        var board = await GetAsync(client, "/api/admin/games/506/aviator-table");
        Assert.Equal((500, SunPhungRules.Curve.MsOf(500)), ((int)board["round"]!["crashRate"]!, (long)board["round"]!["crashMs"]!));
    }

    [Theory]
    [InlineData(221)]
    [InlineData(507)]
    [InlineData(0)]
    public async Task A_gid_of_no_Aviator_version_is_not_found_on_every_lever_and_board_and_nothing_is_written(int gid)
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        // A round of each version running: a gid that is neither reaches neither.
        foreach (var game in AviatorVersions.All)
        {
            var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, game: game);
            await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), Ct);
        }

        foreach (var path in new[] { "aviator-table", "aviator-day", "aviator-round/1" })
        {
            using var read = await client.GetAsync(new Uri($"/api/admin/games/{gid}/{path}", UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        }

        using (var set = await SendAsync(client, admin.Csrf, HttpMethod.Post, $"/api/admin/games/{gid}/aviator-crash", new { crashRate = 500 }))
        {
            Assert.Equal(HttpStatusCode.NotFound, set.StatusCode);
        }

        using (var clear = await SendAsync(client, admin.Csrf, HttpMethod.Delete, $"/api/admin/games/{gid}/aviator-crash", body: null))
        {
            Assert.Equal(HttpStatusCode.NotFound, clear.StatusCode);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.aviator_crash_order"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'aviator.crash.%'"));
    }

    [Fact]
    public async Task Classic_jackpot_is_refused_while_its_switch_is_off_as_production_leaves_it()
    {
        var db = await fixture.CreateDatabaseAsync();
        // No switch written for 2506, as production's compose leaves it: its board says so, refused, nothing asked, the refusal audited.
        await using var off = Hitclub(db);
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, game: AviatorVersions.ClassicGameId);
        await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), Ct);

        using var client = await off.SignedInAsync(Ct);
        Assert.False((bool)(await GetAsync(client, "/api/admin/games/2506/aviator-table"))["jackpot"]!["on"]!);
        using (var refused = await SendAsync(client, off.Csrf, HttpMethod.Post, "/api/admin/games/2506/jackpot-pop", new { gate = 0 }))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("disabled", (string)JsonNode.Parse(await refused.Content.ReadAsStringAsync(Ct))!["error"]!);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.refused' AND target = 'game:2506' AND detail->>'reason' = 'jackpot_off'"));
    }

    [Fact]
    public async Task Classic_jackpot_is_asked_on_gate_0_alone_and_a_gid_of_no_game_is_not_found()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var on = Hitclub(db, ("Jackpot:Games:2506:Enabled", "true"), ("Jackpot:Games:999:Enabled", "true"));
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, game: AviatorVersions.ClassicGameId);
        var round = await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), Ct);

        using var signedIn = await on.SignedInAsync(Ct);
        Assert.True((bool)(await GetAsync(signedIn, "/api/admin/games/2506/aviator-table"))["jackpot"]!["on"]!);
        using (var gate1 = await SendAsync(signedIn, on.Csrf, HttpMethod.Post, "/api/admin/games/2506/jackpot-pop", new { gate = 1 }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, gate1.StatusCode);
        }

        using (var unknown = await SendAsync(signedIn, on.Csrf, HttpMethod.Post, "/api/admin/games/999/jackpot-pop", new { gate = 0 }))
        {
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        }

        using (var asked = await SendAsync(signedIn, on.Csrf, HttpMethod.Post, "/api/admin/games/2506/jackpot-pop", new { gate = 0, note = "thử" }))
        {
            Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
            var answer = JsonNode.Parse(await asked.Content.ReadAsStringAsync(Ct))!;
            Assert.Equal(("asked", round.Gn), ((string)answer["status"]!, (long)answer["gn"]!));
        }

        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.jackpot_pop WHERE game_id = 2506 AND round_id = {round.Id} AND gate = 0 AND status = 1 AND note = 'thử'"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.refused' AND target = 'game:999' AND detail->>'reason' = 'unknown_game'"));
    }

    [Fact]
    public async Task Classic_refusals_in_flight_are_said_by_their_own_reason_a_rate_past_the_databases_ceiling_and_a_popping_round()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, game: AviatorVersions.ClassicGameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.LiftAsync(lease, round.Id, crashRate: 5_000, cancellationToken: Ct);
        using var client = await admin.SignedInAsync(Ct);

        // The database's ceiling below the host's (×900): ×600 passes the host and the database refuses it — for its rate, not as closed.
        await OwnerAsync(db, "UPDATE game.aviator_version SET ordinary_ceiling = 50000 WHERE game_id = 2506");
        using (var rate = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/2506/aviator-crash", new { crashRate = 60_000 }))
        {
            Assert.Equal(HttpStatusCode.Conflict, rate.StatusCode);
            Assert.Equal("rate", (string)JsonNode.Parse(await rate.Content.ReadAsStringAsync(Ct))!["error"]!);
        }

        // A round that pops its jackpot keeps its crash: refused as such.
        await OwnerAsync(db, $"UPDATE game.aviator_round SET jackpot = true WHERE id = {round.Id}");
        using (var jackpot = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/2506/aviator-crash", new { crashRate = 40_000 }))
        {
            Assert.Equal(HttpStatusCode.Conflict, jackpot.StatusCode);
            Assert.Equal("jackpot", (string)JsonNode.Parse(await jackpot.Content.ReadAsStringAsync(Ct))!["error"]!);
        }

        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.aviator_round WHERE id = {round.Id} AND crash_rate = 5000"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.aviator_crash_order"));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM audit.event WHERE action = 'aviator.crash.set.refused' AND target = 'game:2506' AND detail->>'reason' = 'rate'"));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM audit.event WHERE action = 'aviator.crash.set.refused' AND target = 'game:2506' AND detail->>'reason' = 'jackpot' AND (detail->>'gn')::bigint = {round.Gn}"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'aviator.crash.set.refused' AND detail->>'reason' = 'closed'"));
    }

    /// <summary>The admin host of a Hitclub portal over <paramref name="db"/>, sign-up closed (the levers' lab gate), with <paramref name="more"/> settings.</summary>
    private static AdminOverDatabase Hitclub(TestDatabase db, params (string Key, string Value)[] more)
    {
        var settings = new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub", ["Identity:RegistrationOpen"] = "false" };
        foreach (var (key, value) in more)
        {
            settings[key] = value;
        }

        return new AdminOverDatabase(
            db, new FakeTimeProvider(DateTimeOffset.UtcNow), settings, services: services => services.AddSingleton<IPortalStampReader>(new Stamp("hitclub")));
    }

    /// <summary>A state the runtime would never write, written as the OWNER with the guards asleep.</summary>
    private static async Task OwnerAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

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
