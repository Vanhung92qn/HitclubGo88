using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Api.ClientConfig;

/// <summary>Sunwin's client's boot configuration (the first of its five groups of REST).</summary>
internal sealed class ClientConfigApiModule : IApiModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.AddClientConfig();

    public void MapEndpoints(WebApplication app) => app.MapClientConfigEndpoints();
}
