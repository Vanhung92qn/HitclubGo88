using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Roulette;

/// <summary>
/// Roulette, a cc30 game: its round and its REST.
/// </summary>
internal sealed class RouletteModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services
        .AddRoulette(builder.Configuration)
        .AddRouletteRest();

    public void MapEndpoints(WebApplication app) => app.MapRouletteRest();
}
