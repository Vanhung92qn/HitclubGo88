using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Realtime;

/// <summary>
/// The realtime frame: what every socket of the host shares (the portal's wire with its table of zone requests, the database door,
/// the meters, the lobbies, the drain) and the socket endpoint <c>/ws/{endpoint}</c>. The host's FIRST block: its map adds the middleware
/// every endpoint stands behind (the rate limiter, the WebSockets), and every game is composed over its services.
/// </summary>
internal sealed class RealtimeModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddRealtimeEndpoints(builder.Configuration);

    public void MapEndpoints(WebApplication app) => app.MapRealtimeEndpoints();
}
