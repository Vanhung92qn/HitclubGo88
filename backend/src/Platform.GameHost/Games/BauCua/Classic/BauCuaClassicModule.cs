using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.BauCua.Classic;

/// <summary>
/// Bầu Cua Classic (gid 12), in the house rooms.
/// </summary>
internal sealed class BauCuaClassicModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddBauCuaClassic(builder.Configuration);

    /// <summary>None of its own: its rooms are reached through the realtime frame's house rooms.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
