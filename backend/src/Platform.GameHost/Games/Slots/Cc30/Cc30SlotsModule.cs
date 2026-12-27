using Games.Slots.Cc30;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Slots.Cc30;

/// <summary>
/// The cc30 slots: their session store, each version's cc30 game, the pump of their jackpot channels and their REST. The services are
/// the portal games' (Realtime.Dialects.SocketDialects composes them, <see cref="Cc30SlotHosting.AddCc30Slots"/>): nothing to add here.
/// </summary>
internal sealed class Cc30SlotsModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
    }

    public void MapEndpoints(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        // One REST for the family, mapped where the portal serves any version of it: the calls carry the service they ask about.
        var games = app.Services.GetRequiredService<PortalGames>();
        if (Cc30Slots.All.Any(slot => games.Serves(slot.GameId)))
        {
            app.MapCc30SlotRest();
        }
    }
}
