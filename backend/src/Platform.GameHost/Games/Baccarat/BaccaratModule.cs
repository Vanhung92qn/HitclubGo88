using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Baccarat;

/// <summary>
/// Baccarat, a cc30 game: its round and its REST.
/// </summary>
internal sealed class BaccaratModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services
        .AddBaccarat(builder.Configuration)
        .AddBaccaratRest();

    public void MapEndpoints(WebApplication app) => app.MapBaccaratRest();
}
