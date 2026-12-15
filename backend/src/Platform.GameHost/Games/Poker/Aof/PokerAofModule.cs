using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Poker.Aof;

/// <summary>
/// Poker AOF, a cc30 game: its tables and its REST.
/// </summary>
internal sealed class PokerAofModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddPokerAof();

    public void MapEndpoints(WebApplication app) => app.MapPokerAofRest();
}
