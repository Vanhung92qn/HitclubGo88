using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Api.Identity;

/// <summary>Sunwin's client's <c>/id</c>: sign-in and sign-up, with the rate limiter's policies the API's frame applies.</summary>
internal sealed class IdentityApiModule : IApiModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.AddIdentityEndpoints();

    public void MapEndpoints(WebApplication app) => app.MapIdentityEndpoints();
}
