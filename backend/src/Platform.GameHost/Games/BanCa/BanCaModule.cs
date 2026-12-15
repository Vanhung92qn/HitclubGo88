using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// Bắn Cá: its desks and its socket.
/// </summary>
internal sealed class BanCaModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddBanCa(builder.Configuration);

    public void MapEndpoints(WebApplication app) => app.MapBanCa();
}
