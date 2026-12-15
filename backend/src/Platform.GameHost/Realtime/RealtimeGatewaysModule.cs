using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Realtime;

/// <summary>
/// The realtime frame's second half, after the games inside it (<see cref="RealtimeEndpoints.AddRealtimeGateways"/>): the Dual
/// socket's gateway and the house rooms (the games register their requests from their own folders), the sweeps and pushes every
/// socket shares, the openings' rate limit.
/// </summary>
internal sealed class RealtimeGatewaysModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddRealtimeGateways(builder.Configuration);

    /// <summary>None of its own: the realtime frame's socket endpoint serves its gateways.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
