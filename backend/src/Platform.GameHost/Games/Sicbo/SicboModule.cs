using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>
/// Sicbo, a cc30 game: its round, its bots, its REST.
/// </summary>
internal sealed class SicboModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services
        .AddSicbo(builder.Configuration)
        .AddSicboBots(builder.Configuration)
        .AddSicboRest();

    public void MapEndpoints(WebApplication app) => app.MapSicboRest();
}
