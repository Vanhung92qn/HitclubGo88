using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.LoDe.SieuToc;

/// <summary>
/// Lô Đề Siêu Tốc: its rounds, its chat socket and its REST.
/// </summary>
internal sealed class LoDeSieuTocModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddLoDeSieuToc(builder.Configuration);

    public void MapEndpoints(WebApplication app) => app.MapLoDeSieuToc();
}
