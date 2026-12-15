using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Xeng;

/// <summary>
/// Xèng Tài Xỉu, a cc30 game: its round and its REST.
/// </summary>
internal sealed class XengModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services
        .AddXeng(builder.Configuration)
        .AddXengRest();

    public void MapEndpoints(WebApplication app) => app.MapXengRest();
}
