using Platform.Api.ClientConfig;
using Platform.Api.Identity;
using Platform.Api.Live;
using Platform.Api.Lobby;
using Platform.Api.Paygate;

namespace Platform.Api.Dialects;

/// <summary>
/// The REST its client calls, on one wire, chosen ONCE, here, as the API is built (step 1.3 of docs/cong/KE-HOACH-HITCLUB-GO88.md).
/// Sunwin's: its five groups, in the order they always had — the client's boot configuration, <c>/id</c>, the lobby's, the payment
/// gateway's and the live pages'. Every API serves Sunwin's for now: the choice by the portal comes with the second wire. What is no
/// client's (health, the live relay) is mapped beside this for every wire.
/// </summary>
internal static class RestDialects
{
    public static WebApplicationBuilder AddRestDialect(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddClientConfig();
        builder.AddIdentityEndpoints();
        builder.AddLobbyEndpoints();
        builder.AddPaygateEndpoints();
        builder.AddLiveEndpoints();
        return builder;
    }

    public static WebApplication MapRestDialect(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapClientConfigEndpoints();
        app.MapIdentityEndpoints();
        app.MapLobbyEndpoints();
        app.MapPaygateEndpoints();
        app.MapLiveEndpoints();
        return app;
    }
}
