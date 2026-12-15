using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// Xóc Đĩa Tứ Linh (gid 14), on the Dual socket.
/// </summary>
internal sealed class XocDiaTuLinhModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddXocDiaTuLinh();

    /// <summary>None of its own: its requests come through the realtime frame's Dual gateway.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
