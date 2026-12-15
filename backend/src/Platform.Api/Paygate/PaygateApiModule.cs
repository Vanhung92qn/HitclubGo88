using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Api.Paygate;

/// <summary>Sunwin's client's <c>/gw/paygate/</c>: the phone verification, the safe, the cashier's requests and the giftcode.</summary>
internal sealed class PaygateApiModule : IApiModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.AddPaygateEndpoints();

    public void MapEndpoints(WebApplication app) => app.MapPaygateEndpoints();
}
