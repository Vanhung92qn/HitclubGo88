using Games.XiDach;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.XiDach.AutoDrawTo21;

/// <summary>
/// Xì Dách AutoDrawTo21 (2422)'s top winners call, on a portal that serves the game (<see cref="PortalGames"/>). Its services are the portal's
/// games' (Realtime.Dialects.SocketDialects composes them, <see cref="XiDachAutoDrawTo21Hosting.AddXiDachAutoDrawTo21"/>): nothing to add here.
/// </summary>
internal sealed class XiDachAutoDrawTo21Module : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
    }

    public void MapEndpoints(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Services.GetRequiredService<PortalGames>().Serves(XiDachVariants.AutoDrawTo21GameId))
        {
            app.MapXiDachAutoDrawTo21Rest();
        }
    }
}
