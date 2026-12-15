using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Keno;

/// <summary>
/// Keno, a cc30 game: its round and its REST.
/// </summary>
internal sealed class KenoModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services
        .AddKeno(builder.Configuration)
        .AddKenoRest();

    public void MapEndpoints(WebApplication app) => app.MapKenoRest();
}
