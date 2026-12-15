using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Live;

/// <summary>
/// The live games' money (docs/THIET-KE-LIVE.md §5): a driver per game whose rules are given, the games listed in
/// <see cref="LiveGameCatalog"/>; and the live lanes' own routes (<see cref="ILiveRoutes"/>), each registered by its game's line there.
/// </summary>
internal sealed class LiveModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddLiveMoney(builder.Configuration);

    public void MapEndpoints(WebApplication app) => app.MapLiveRoutes();
}
