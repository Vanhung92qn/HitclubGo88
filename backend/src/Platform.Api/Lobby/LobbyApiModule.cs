using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Api.Lobby;

/// <summary>The REST calls of Sunwin's client's logged-in lobby (P3): banners, mail, history, rankings.</summary>
internal sealed class LobbyApiModule : IApiModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.AddLobbyEndpoints();

    public void MapEndpoints(WebApplication app) => app.MapLobbyEndpoints();
}
