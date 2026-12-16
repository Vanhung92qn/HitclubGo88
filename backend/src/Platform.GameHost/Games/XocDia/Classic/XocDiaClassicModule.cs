using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.XocDia.Classic;

/// <summary>
/// Xóc Đĩa Classic (gid 9), in the house rooms: the version <see cref="XocDiaClassicHosting.Version"/>. Another version of the same
/// code would be a block of its own, with its own class.
/// </summary>
internal sealed class XocDiaClassicModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddXocDiaClassic(XocDiaClassicHosting.Version);

    /// <summary>None of its own: its rooms are reached through the realtime frame's house rooms.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
