using Platform.Api.Dialects;
using Platform.Api.Live;
using Platform.Infrastructure.Hosting;

if (HealthProbe.IsRequested(args))
{
    return await HealthProbe.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformDefaults();
// The client's REST, on the wire of the portal this API runs for: chosen once, here (RestDialects).
builder.AddRestDialect();
builder.AddLiveRelayEndpoints();

var app = builder.Build();
app.UsePlatformForwardedHeaders();
app.MapPlatformHealth();
app.MapRestDialect();
app.MapLiveRelayEndpoints();

await app.RunAsync();
return 0;
