using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.XiDach.HoangGia;

/// <summary>
/// Xì Hoàng Gia (422), a cc30 game: its tables and its REST.
/// </summary>
internal sealed class XiDachHoangGiaModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services
        .AddXiDachHoangGia()
        .AddXiDachHoangGiaRest();

    public void MapEndpoints(WebApplication app) => app.MapXiDachHoangGiaRest();
}
