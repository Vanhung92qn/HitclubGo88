using Platform.Api;
using Platform.Api.Dialects;
using Platform.Api.Live;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Hosting.Modules;

if (HealthProbe.IsRequested(args))
{
    return await HealthProbe.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformDefaults();

// The API's blocks (docs/KE-HOACH-TAI-CAU-TRUC.md §2.3): their services added in this order, then their endpoints mapped in this order.
IApiModule[] modules =
[
    // The frame FIRST: its map is the only one that adds a middleware (the rate limiter), which every route must stand behind.
    new ApiFrameModule(),
    // The client's REST, on the wire of the portal this API runs for: chosen once, here (RestDialects).
    .. builder.Configuration.RestModules(),
    new LiveRelayApiModule(),
];
builder.AddModules(modules);

var app = builder.Build();
app.UsePlatformForwardedHeaders();
app.MapPlatformHealth();
app.MapModules(modules);

await app.RunAsync();
return 0;
