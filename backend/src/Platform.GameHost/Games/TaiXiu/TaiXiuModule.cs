using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// Tài Xỉu (docs/THIET-KE-P5.md): its store, the round as this host reads it, the bet writer, its requests on the realtime socket.
/// Inside the realtime frame: after <see cref="Realtime.RealtimeModule"/>, before <see cref="Realtime.RealtimeGatewaysModule"/>.
/// </summary>
internal sealed class TaiXiuModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddTaiXiu(builder.Configuration);

    /// <summary>None of its own: its requests come through the realtime socket.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
