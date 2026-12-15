using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.SunRong;

/// <summary>
/// Sun Rồng, on the Dual socket.
/// </summary>
internal sealed class SunRongModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSunRong(builder.Configuration);

    /// <summary>None of its own: its requests come through the realtime frame's Dual gateway.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
