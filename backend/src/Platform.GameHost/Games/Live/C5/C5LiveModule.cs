using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Live.C5;

/// <summary>
/// The C5 live pages' game socket (docs/THIET-KE-LIVE.md §6.2) and its routes: after the live money's block, so that its round
/// drivers drain before its sockets go.
/// </summary>
internal sealed class C5LiveModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddC5Live(builder.Configuration);

    public void MapEndpoints(WebApplication app) => app.MapC5Live();
}
