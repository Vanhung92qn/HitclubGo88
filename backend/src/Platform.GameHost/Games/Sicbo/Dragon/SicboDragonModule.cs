using Games.Sicbo;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Sicbo.Dragon;

/// <summary>
/// Sicbo Dragon (2407)'s REST calls, on a portal that serves the game (<see cref="PortalGames"/>). Its services are the portal's games'
/// (Realtime.Dialects.SocketDialects composes them, <see cref="SicboDragonHosting.AddSicboDragon"/>): nothing to add here.
/// </summary>
internal sealed class SicboDragonModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
    }

    public void MapEndpoints(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Services.GetRequiredService<PortalGames>().Serves(SicboVariants.DragonGameId))
        {
            app.MapSicboDragonRest();
        }
    }
}
