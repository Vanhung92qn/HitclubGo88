using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Api;

/// <summary>
/// The API's frame: the middleware every REST route stands behind, the rate limiter, whose policies the client's blocks give (Sunwin's
/// <c>/id</c>, the generation-B clients' captcha and sign-in). The API's FIRST block, the only one whose map adds a middleware
/// (IHostModule.MapEndpoints): no block's place in the list changes the request pipeline. Its own services: none — the limiter's come
/// with the policies, from the block of the client's REST.
/// </summary>
internal sealed class ApiFrameModule : IApiModule
{
    // None of its own: the rate limiter's services come with its policies, from the client's REST (IdentityApiModule, SimmsJsonApiModule).
    public void AddServices(WebApplicationBuilder builder)
    {
    }

    public void MapEndpoints(WebApplication app) => app.UseRateLimiter();
}
