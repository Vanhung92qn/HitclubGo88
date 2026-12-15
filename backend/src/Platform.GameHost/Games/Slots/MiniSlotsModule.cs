using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Slots;

/// <summary>
/// The mini slots on the realtime socket, inside the realtime frame: after Tài Xỉu, before the frame's gateways.
/// </summary>
internal sealed class MiniSlotsModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddMiniSlots();

    /// <summary>None of its own: its requests come through the realtime socket.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
