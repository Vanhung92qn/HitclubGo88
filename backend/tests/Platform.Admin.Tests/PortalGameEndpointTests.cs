using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// <c>GET /api/admin/portal-games</c> through the real admin host and database (the portals' lead, approving the M4 plan of the Tài
/// Xỉu MD5 lane: its step 0): the games only some portals serve that this portal's hosts serve, from the portal layer's one table the game host composes
/// them from (PortalGames). The panel shows such a game's page only when its id is in the answer.
/// </summary>
public sealed class PortalGameEndpointTests(PostgresFixture fixture)
{
    private const string Page = "/api/admin/portal-games";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_read_needs_a_session()
    {
        await using var admin = new AdminOverDatabase(await fixture.CreateDatabaseAsync(), new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var anonymous = admin.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var answer = await anonymous.GetAsync(Page, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
    }

    [Fact]
    public async Task Sunwins_admin_is_told_no_game_of_another_portal()
    {
        await using var admin = new AdminOverDatabase(await fixture.CreateDatabaseAsync(), new FakeTimeProvider(DateTimeOffset.UtcNow));

        Assert.Empty(await GamesAsync(admin));
    }

    [Theory]
    [InlineData("hitclub")]
    [InlineData("go88")]
    public async Task A_generation_b_portals_admin_is_told_their_own_games(string portal)
    {
        await using var admin = new AdminOverDatabase(
            await fixture.CreateDatabaseAsync(),
            new FakeTimeProvider(DateTimeOffset.UtcNow),
            new Dictionary<string, string?> { [Portal.ConfigurationKey] = portal },
            services: services => services.AddSingleton<IPortalStampReader>(new Stamp(portal)));

        // Bát Môn, Tam Hoa, Tài Xỉu MD5, Lô Đề MD5, Keno 2415, Xì Dách AutoDrawTo21 and Bầu Cua Bonus, ascending.
        Assert.Equal([601, 602, 2100, 2303, 2415, 2422, 3012], await GamesAsync(admin));
    }

    private static async Task<short[]> GamesAsync(AdminOverDatabase admin)
    {
        using var client = await admin.SignedInAsync(Ct);
        using var answer = await client.GetAsync(Page, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        using var body = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(Ct));
        return [.. body.RootElement.GetProperty("games").EnumerateArray().Select(game => game.GetInt16())];
    }

    /// <summary>The database stamped as the portal's, as its migrator stamps it (PortalGuard reads it before the host starts).</summary>
    private sealed class Stamp(string portal) : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(portal);
    }
}
