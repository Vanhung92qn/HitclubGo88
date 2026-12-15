using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Chan;

/// <summary>
/// Chắn, a cc30 game: its tables and its REST.
/// </summary>
internal sealed class ChanModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddChan();

    public void MapEndpoints(WebApplication app) => app.MapChanRest();
}
