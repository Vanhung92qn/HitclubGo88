using Games.Baccarat;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Baccarat.Classic;

/// <summary>
/// Baccarat Classic (2420)'s REST calls, on a portal that serves the game (<see cref="PortalGames"/>). Its services are the
/// portal's games' (Realtime.Dialects.SocketDialects composes them, <see cref="BaccaratClassicHosting.AddBaccaratClassic"/>):
/// nothing to add here.
/// </summary>
internal sealed class BaccaratClassicModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
    }

    public void MapEndpoints(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Services.GetRequiredService<PortalGames>().Serves(BaccaratVariants.ClassicGameId))
        {
            app.MapBaccaratClassicRest();
        }
    }
}
