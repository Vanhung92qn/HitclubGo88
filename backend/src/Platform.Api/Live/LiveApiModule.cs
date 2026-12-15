using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Api.Live;

/// <summary>The REST of Sunwin's client's C5 live pages (docs/THIET-KE-LIVE.md §6.2).</summary>
internal sealed class LiveApiModule : IApiModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.AddLiveEndpoints();

    public void MapEndpoints(WebApplication app) => app.MapLiveEndpoints();
}
