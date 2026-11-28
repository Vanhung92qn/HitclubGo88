using Platform.Api.ClientConfig;
using Platform.Api.Identity;
using Platform.Api.Live;
using Platform.Api.Lobby;
using Platform.Api.Paygate;
using Platform.Infrastructure.Hosting;

if (HealthProbe.IsRequested(args))
{
    return await HealthProbe.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformDefaults();
builder.AddClientConfig();
builder.AddIdentityEndpoints();
builder.AddLobbyEndpoints();
builder.AddPaygateEndpoints();
builder.AddLiveEndpoints();
builder.AddLiveRelayEndpoints();

var app = builder.Build();
app.UsePlatformForwardedHeaders();
app.MapPlatformHealth();
app.MapClientConfigEndpoints();
app.MapIdentityEndpoints();
app.MapLobbyEndpoints();
app.MapPaygateEndpoints();
app.MapLiveEndpoints();
app.MapLiveRelayEndpoints();

await app.RunAsync();
return 0;
