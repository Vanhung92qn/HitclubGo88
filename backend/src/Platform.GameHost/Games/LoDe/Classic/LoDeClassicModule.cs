using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>
/// Lô Đề Classic: its rounds off the state lottery, its sockets and its REST.
/// </summary>
internal sealed class LoDeClassicModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddLoDeClassic(builder.Configuration);

    public void MapEndpoints(WebApplication app) => app.MapLoDeClassic();
}
