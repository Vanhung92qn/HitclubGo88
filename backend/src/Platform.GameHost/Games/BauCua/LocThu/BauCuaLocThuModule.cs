using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.BauCua.LocThu;

/// <summary>
/// Bầu Cua Lộc Thú (gid 16), on the Dual socket.
/// </summary>
internal sealed class BauCuaLocThuModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddBauCuaLocThu(builder.Configuration);

    /// <summary>None of its own: its requests come through the realtime frame's Dual gateway.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
