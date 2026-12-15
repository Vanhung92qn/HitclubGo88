using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.RongHo;

/// <summary>
/// Rồng Hổ, on the Dual socket.
/// </summary>
internal sealed class RongHoModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddRongHo(builder.Configuration);

    /// <summary>None of its own: its requests come through the realtime frame's Dual gateway.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
