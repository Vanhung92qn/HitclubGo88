using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Aviator;

/// <summary>
/// Aviator, on the Dual socket: each of its games.
/// </summary>
internal sealed class AviatorModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddAviator(builder.Configuration);

    /// <summary>None of its own: its requests come through the realtime frame's Dual gateway.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
