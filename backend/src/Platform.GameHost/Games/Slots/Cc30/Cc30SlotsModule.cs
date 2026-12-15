using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Slots.Cc30;

/// <summary>
/// The cc30 slots: each slot game, their jackpots and their REST.
/// </summary>
internal sealed class Cc30SlotsModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddCc30Slots();

    public void MapEndpoints(WebApplication app) => app.MapCc30SlotRest();
}
