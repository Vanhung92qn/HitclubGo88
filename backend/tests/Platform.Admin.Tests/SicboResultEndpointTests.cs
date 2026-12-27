using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Games.Sicbo;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// The chỉnh cầu page's own gate, version by version, through the REAL endpoints it calls
/// (<c>/api/admin/games/{gid}/sicbo-*</c>): 🔴 a version WITHOUT the Thiềm Thừ bonus takes no set result and no preview carrying one.
/// Dragon (2407) is such a version — its bundle has no gate bonus of any kind, so no frame of its client could name a multiple
/// (docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §11) — while Tài Phú (407) has the bonus and takes it. A bonus written for 2407 would pay
/// a multiple the client never shows and stretch the round's schedule (<see cref="RoundSchedule.TimesFrom"/>), so it is refused as a
/// bad request, not dropped in silence.
/// </summary>
public sealed class SicboResultEndpointTests(PostgresFixture fixture)
{
    /// <summary>5-5-3: a pair of fives (gate 9, a double a bonus may fall on) and the total 13 — no triple, so Tài Phú takes a bonus on 9.</summary>
    private static readonly int[] Dice = [5, 5, 3];

    private const int BonusGate = 9;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Dragon_2407_refuses_a_set_result_or_a_preview_carrying_a_bonus_and_Tai_Phu_407_takes_one()
    {
        // The two versions this host serves, and what each says of the bonus.
        Assert.False(SicboVariants.Dragon.HasBonus);
        Assert.True(SicboVariants.TaiPhu.HasBonus);

        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);

        // The board says it, so the page draws the picker, the "Có thưởng" filter and the Thiềm Thừ words by the server's word and not
        // by a gid of its own.
        Assert.False((bool)(await BoardAsync(client, SicboVariants.DragonGameId))["hasBonus"]!);
        Assert.True((bool)(await BoardAsync(client, SicboVariants.TaiPhuGameId))["hasBonus"]!);

        // 🔴 The set: refused for Dragon with the bonus, and nothing written. Tài Phú's reaches the lever and is answered by it —
        // "closed", because a database just made has no round taking bets — which is proof the order itself was taken.
        using (var refused = await SendAsync(client, admin.Csrf, HttpMethod.Post, Result(SicboVariants.DragonGameId), new { dice = Dice, bonus = new { gate = BonusGate, multiple = 2 } }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("bad_request", (string)JsonNode.Parse(await refused.Content.ReadAsStringAsync(Ct))!["error"]!);
        }

        using (var taken = await SendAsync(client, admin.Csrf, HttpMethod.Post, Result(SicboVariants.TaiPhuGameId), new { dice = Dice, bonus = new { gate = BonusGate, multiple = 2 } }))
        {
            Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
            Assert.Equal("closed", (string)JsonNode.Parse(await taken.Content.ReadAsStringAsync(Ct))!["error"]!);
        }

        // Without a bonus Dragon's set goes the same way as Tài Phú's: through the shape gate to the lever.
        using (var plain = await SendAsync(client, admin.Csrf, HttpMethod.Post, Result(SicboVariants.DragonGameId), new { dice = Dice }))
        {
            Assert.Equal(HttpStatusCode.Conflict, plain.StatusCode);
            Assert.Equal("closed", (string)JsonNode.Parse(await plain.Content.ReadAsStringAsync(Ct))!["error"]!);
        }

        // No set result of either version was written: the gate refused before the lever, and the lever refused before the row.
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.sicbo_result_override"));

        // The preview reads the same gate: Dragon refuses the bonus and answers the plain dice, Tài Phú answers both.
        foreach (var (game, bonus, expected) in new (short Game, bool Bonus, HttpStatusCode Expected)[]
                 {
                     (SicboVariants.DragonGameId, true, HttpStatusCode.BadRequest),
                     (SicboVariants.DragonGameId, false, HttpStatusCode.OK),
                     (SicboVariants.TaiPhuGameId, true, HttpStatusCode.OK),
                     (SicboVariants.TaiPhuGameId, false, HttpStatusCode.OK),
                 })
        {
            var query = $"dice={string.Join(',', Dice)}" + (bonus ? $"&gate={BonusGate}&multiple=2" : string.Empty);
            using var preview = await client.GetAsync(new Uri($"/api/admin/games/{game}/sicbo-preview?{query}", UriKind.Relative), Ct);
            Assert.Equal(expected, preview.StatusCode);
            if (expected == HttpStatusCode.OK)
            {
                var body = JsonNode.Parse(await preview.Content.ReadAsStringAsync(Ct))!;
                Assert.Equal(13, (int)body["total"]!);
                Assert.Equal(bonus ? BonusGate : (int?)null, body["bonus"] is JsonObject told ? (int)told["gate"]! : null);
            }
        }
    }

    private static string Result(short game) => $"/api/admin/games/{game}/sicbo-result";

    private static async Task<JsonNode> BoardAsync(HttpClient client, short game)
    {
        using var response = await client.GetAsync(new Uri($"/api/admin/games/{game}/sicbo-table", UriKind.Relative), Ct);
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

    private static AdminOverDatabase Hitclub(TestDatabase db) => new(
        db,
        new FakeTimeProvider(DateTimeOffset.UtcNow),
        new Dictionary<string, string?>
        {
            [Portal.ConfigurationKey] = "hitclub",
            ["Identity:RegistrationOpen"] = "false",
        },
        services: services => services.AddSingleton<IPortalStampReader>(new Stamp("hitclub")));

    /// <summary>The database stamped as the portal's, as its migrator stamps it (PortalGuard reads it before the host starts).</summary>
    private sealed class Stamp(string portal) : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(portal);
    }
}
