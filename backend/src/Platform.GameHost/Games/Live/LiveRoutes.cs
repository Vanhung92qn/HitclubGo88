using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.Live;

/// <summary>
/// A live game's own HTTP routes and sockets on the game host (live-core-12), for a lane whose client speaks neither the Sunwin pages'
/// Dual zone nor C5 (Volta: its REST and its sockets). Its line in <see cref="LiveGameCatalog"/> registers it
/// (<c>services.AddSingleton&lt;ILiveRoutes, VoltaRoutes&gt;()</c>); the core maps every one ONCE, after the C5 routes
/// (<see cref="LiveRoutes.MapLiveRoutes"/>), so a lane never touches Program.cs. A route a page opens from outside goes under
/// <see cref="LiveRoutes.AddressPolicy"/>, as C5's do; Caddy must send its paths to the game host — the lane lists them in its handoff.
/// </summary>
internal interface ILiveRoutes
{
    /// <summary>Maps the lane's routes on <paramref name="app"/>: called once, at startup.</summary>
    void Map(WebApplication app);
}

/// <summary>The live lanes' routes (<see cref="ILiveRoutes"/>) and the per-address limit their pages' requests go under.</summary>
internal static class LiveRoutes
{
    /// <summary>
    /// The rate limit, per client address, of the live pages' sockets and REST (C5's, and any lane's): a route takes it with
    /// <c>.RequireRateLimiting(LiveRoutes.AddressPolicy)</c>. Registered by <see cref="AddLiveAddressLimit"/> (the game host's
    /// AddC5Live calls it); the rate limiter itself runs from RealtimeEndpoints.MapRealtimeEndpoints.
    /// </summary>
    public const string AddressPolicy = "c5-live-address";

    /// <summary>The <see cref="AddressPolicy"/>: a token bucket per client address, the openings bucket of the realtime sockets.</summary>
    public static IServiceCollection AddLiveAddressLimit(this IServiceCollection services, RealtimeOptions realtime) =>
        services.AddRateLimiter(limiter => limiter.AddPolicy(
            AddressPolicy,
            http => RateLimitPartition.GetTokenBucketLimiter(ClientAddress.PartitionOf(http), _ => RealtimeEndpoints.OpeningsBucket(realtime))));

    /// <summary>
    /// Maps every lane's routes, once each — a routes class registered twice is a configuration error that stops the host at startup
    /// (its paths would be mapped twice, and every request to them refused as ambiguous). After the C5 routes (MapC5Live).
    /// </summary>
    public static WebApplication MapLiveRoutes(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var routes = app.Services.GetServices<ILiveRoutes>().ToList();
        if (routes.GroupBy(route => route.GetType()).FirstOrDefault(kind => kind.Count() > 1) is { } twice)
        {
            throw new InvalidOperationException($"The live routes {twice.Key.FullName} are registered {twice.Count()} times: their paths would be mapped more than once.");
        }

        foreach (var route in routes)
        {
            route.Map(app);
        }

        return app;
    }
}
