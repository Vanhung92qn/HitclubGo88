using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.XiDach;

/// <summary>
/// Xì Hoàng Gia, a cc30 game: its tables and its REST.
/// </summary>
internal sealed class XiDachModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services
        .AddXiDach()
        .AddXiDachRest();

    public void MapEndpoints(WebApplication app) => app.MapXiDachRest();
}
