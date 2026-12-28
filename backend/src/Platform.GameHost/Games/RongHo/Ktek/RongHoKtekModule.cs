using Games.RongHo.Ktek;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.RongHo.Ktek;

/// <summary>
/// Rồng Hổ Ktek (2507)'s REST calls, on a portal that serves the game (<see cref="PortalGames"/>). Its services are the portal's games'
/// (Realtime.Dialects.SocketDialects composes them, <see cref="RongHoKtekHosting.AddRongHoKtek"/>): nothing to add here.
/// </summary>
internal sealed class RongHoKtekModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
    }

    public void MapEndpoints(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Services.GetRequiredService<PortalGames>().Serves(RongHoKtekVariant.GameId))
        {
            app.MapRongHoKtekRest();
        }
    }
}
