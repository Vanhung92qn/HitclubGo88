using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.CoUp;

/// <summary>
/// Cờ Úp, a cc30 game: its tables and its REST.
/// </summary>
internal sealed class CoUpModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddCoUp();

    public void MapEndpoints(WebApplication app) => app.MapCoUpRest();
}
