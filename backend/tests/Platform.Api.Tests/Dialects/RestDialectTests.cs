using System.Net;
using Platform.Api.Tests.ClientConfig;

namespace Platform.Api.Tests.Dialects;

/// <summary>
/// The REST of the portal's wire, chosen once as the API is built (RestDialects, step 1.3): an API of a generation-B portal serves none
/// of the Sunwin client's routes — its own, step 2.1's, are GenerationBRestTests' — while what is no client's (health, the live relay) is
/// served on every wire. On the original portal the client's routes answer as they always did.
/// </summary>
public sealed class RestDialectTests
{
    /// <summary>One route of each of the Sunwin client's five groups: boot configuration, /id, lobby, payment gateway, live pages.</summary>
    public static TheoryData<string> SunwinClientRoutes =>
    [
        BootRouteGoldenTests.GetBidUrl,
        BootRouteGoldenTests.RegdisUrl,
        "/id",
        "/gw/sa/",
        "/gw/paygate/",
        "/gw/live/sport",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(SunwinClientRoutes))]
    public async Task An_api_of_a_generation_b_portal_serves_none_of_the_sunwin_clients_routes(string route)
    {
        await using var api = ApiHost.Create(portal: "hitclub");
        using var client = api.CreateClient();

        using var response = await client.GetAsync(new Uri(route, UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("hitclub")]
    [InlineData("go88")]
    public async Task Health_is_served_on_every_wire_and_no_live_relay_source(string? portal)
    {
        await using var api = ApiHost.Create(portal: portal);
        using var client = api.CreateClient();

        using var live = await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct);
        // This line receives a relay, it serves none.
        using var relay = await client.GetAsync(new Uri("/gw/live-relay/v1/changes", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, relay.StatusCode);
    }

    [Fact]
    public async Task An_api_of_the_original_portal_still_answers_the_sunwin_clients_boot_routes()
    {
        await using var api = ApiHost.Create();
        using var client = api.CreateClient();

        using var getBid = await client.GetAsync(new Uri(BootRouteGoldenTests.GetBidUrl, UriKind.Relative), Ct);
        using var regdis = await client.GetAsync(new Uri(BootRouteGoldenTests.RegdisUrl, UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, getBid.StatusCode);
        Assert.Equal(HttpStatusCode.OK, regdis.StatusCode);
    }
}
