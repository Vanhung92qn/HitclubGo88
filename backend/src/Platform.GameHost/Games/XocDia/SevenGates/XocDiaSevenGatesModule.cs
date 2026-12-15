using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// Xóc Đĩa 7 cửa of the generation-B clients (gid 2009, the client's 9), in the house rooms: the version
/// <see cref="XocDiaSevenGatesHosting.Version"/>. Registered on every host, its switch closed until the owner opens it (V585).
/// </summary>
internal sealed class XocDiaSevenGatesModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddXocDiaSevenGates();

    /// <summary>None of its own: its rooms are reached through the realtime frame's house rooms.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
