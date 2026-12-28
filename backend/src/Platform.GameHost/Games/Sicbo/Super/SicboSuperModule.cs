using Games.Sicbo;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Sicbo.Super;

/// <summary>
/// Sicbo Super (3407)'s REST calls, on a portal that serves the game (<see cref="PortalGames"/>). Its services are the portal's games'
/// (Realtime.Dialects.SocketDialects composes them, <see cref="SicboSuperHosting.AddSicboSuper"/>): nothing to add here.
/// </summary>
internal sealed class SicboSuperModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
    }

    public void MapEndpoints(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Services.GetRequiredService<PortalGames>().Serves(SicboVariants.SuperGameId))
        {
            app.MapSicboSuperRest();
        }
    }
}
