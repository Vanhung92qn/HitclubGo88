using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B clients' REST (Hitclub, Go88; step 2.1): profile, captcha, login, sign-up, session check, logout, the safe's balance,
/// with the rate limiter's policies the API's frame applies.
/// </summary>
internal sealed class SimmsJsonApiModule : IApiModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.AddSimmsJsonRest();

    public void MapEndpoints(WebApplication app) => app.MapSimmsJsonRest();
}
