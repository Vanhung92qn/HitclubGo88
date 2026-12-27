using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Hosting.Modules;
using Platform.Protocol.BauCua.Mini;

namespace Platform.GameHost.Games.BauCua.Mini;

/// <summary>
/// Bầu Cua Mini (4012), a cc30 game of the generation-B clients. Its services are the portal games'
/// (Realtime.Dialects.SocketDialects composes them, <see cref="BauCuaMiniServiceCollectionExtensions.AddBauCuaMini"/>):
/// nothing to add here. Its REST calls are mapped on a portal that serves it (<see cref="PortalGames"/>), with its switch
/// closed until the owner opens it.
/// </summary>
internal sealed class BauCuaMiniModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
    }

    public void MapEndpoints(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Services.GetRequiredService<PortalGames>().Serves(BauCuaMiniWire.GameId))
        {
            app.MapBauCuaMiniRest();
        }
    }
}
