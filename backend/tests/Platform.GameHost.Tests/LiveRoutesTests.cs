using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>
/// The live lanes' own routes (live-core-12): every <see cref="ILiveRoutes"/> registered is mapped once, and a route that names the live
/// pages' per-address policy finds it registered (an unknown policy name fails every request); a routes class registered twice stops
/// the host at startup. No database. The limit's numbers are the realtime openings bucket's, tested there.
/// </summary>
public sealed class LiveRoutesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_lanes_routes_are_mapped_and_the_live_address_policy_they_name_is_registered()
    {
        await using var app = await StartAsync(services => services.AddSingleton<ILiveRoutes, PingRoutes>().AddSingleton<ILiveRoutes, PongRoutes>());
        using var client = app.GetTestClient();

        Assert.Equal("ping", await client.GetStringAsync(new Uri("/lane-a/ping", UriKind.Relative), Ct));
        Assert.Equal("pong", await client.GetStringAsync(new Uri("/lane-b/pong", UriKind.Relative), Ct));
        using var none = await client.GetAsync(new Uri("/lane-c/none", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
    }

    [Fact]
    public async Task A_routes_class_registered_twice_stops_the_host_at_startup()
    {
        var failed = await Assert.ThrowsAsync<InvalidOperationException>(
            () => StartAsync(services => services.AddSingleton<ILiveRoutes, PingRoutes>().AddSingleton<ILiveRoutes, PingRoutes>()));

        Assert.Contains(nameof(PingRoutes), failed.Message, StringComparison.Ordinal);
    }

    private static async Task<WebApplication> StartAsync(Action<IServiceCollection> lanes)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddLiveAddressLimit(RealtimeOptions.FromConfiguration(new ConfigurationBuilder().Build()));
        lanes(builder.Services);
        var app = builder.Build();
        try
        {
            app.UseRateLimiter();
            app.MapLiveRoutes();
            await app.StartAsync(Ct);
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    private sealed class PingRoutes : ILiveRoutes
    {
        public void Map(WebApplication app) => app.MapGet("/lane-a/ping", () => "ping").RequireRateLimiting(LiveRoutes.AddressPolicy);
    }

    private sealed class PongRoutes : ILiveRoutes
    {
        public void Map(WebApplication app) => app.MapGet("/lane-b/pong", () => "pong").RequireRateLimiting(LiveRoutes.AddressPolicy);
    }
}
