using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.BauCua.FourReels;

/// <summary>
/// The generation-B Bầu Cua (2012), in the house rooms of the card socket — on every host, its switch closed until the owner opens it.
/// </summary>
internal sealed class BauCuaFourReelsModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddBauCuaFourReels(builder.Configuration);

    /// <summary>None of its own: its room is reached through the realtime frame's house rooms.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
