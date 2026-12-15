using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Api.Live;

/// <summary>The live relay's source endpoint (docs/THIET-KE-NGUON-LIVE-CHUNG.md §2.1): no client's REST, served on every wire, after the
/// client's.</summary>
internal sealed class LiveRelayApiModule : IApiModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.AddLiveRelayEndpoints();

    public void MapEndpoints(WebApplication app) => app.MapLiveRelayEndpoints();
}
