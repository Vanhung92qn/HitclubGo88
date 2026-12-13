using Platform.Api.ClientConfig;
using Platform.Api.Dialects.SimmsJson;
using Platform.Api.Identity;
using Platform.Api.Live;
using Platform.Api.Lobby;
using Platform.Api.Paygate;
using Platform.Infrastructure.Hosting;

namespace Platform.Api.Dialects;

/// <summary>
/// The REST its client calls, on the wire of the portal the API runs for (<see cref="WireDialects"/>), chosen ONCE, here, as the API is
/// built (step 1.3 of docs/cong/KE-HOACH-HITCLUB-GO88.md). What is no client's (health, the live relay) is mapped beside this for every
/// wire.
/// <list type="bullet">
/// <item>Sunwin's: its five groups, in the order they always had — the client's boot configuration, <c>/id</c>, the lobby's, the payment
/// gateway's and the live pages'.</item>
/// <item>The generation-B clients' (Hitclub, Go88): their profile, captcha, login, sign-up, session check, logout and safe's balance
/// (<see cref="SimmsJsonRest"/>, step 2.1; docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7). Not one of Sunwin's is served to them.</item>
/// </list>
/// </summary>
internal static class RestDialects
{
    public static WebApplicationBuilder AddRestDialect(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        switch (WireDialects.From(builder.Configuration))
        {
            case WireDialect.Sunwin:
                builder.AddClientConfig();
                builder.AddIdentityEndpoints();
                builder.AddLobbyEndpoints();
                builder.AddPaygateEndpoints();
                builder.AddLiveEndpoints();
                return builder;
            case WireDialect.SimmsJson:
                builder.AddSimmsJsonRest();
                return builder;
            case var wire:
                throw new InvalidOperationException($"No REST dialect speaks the wire {wire}.");
        }
    }

    public static WebApplication MapRestDialect(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        switch (WireDialects.From(app.Configuration))
        {
            case WireDialect.Sunwin:
                app.MapClientConfigEndpoints();
                app.MapIdentityEndpoints();
                app.MapLobbyEndpoints();
                app.MapPaygateEndpoints();
                app.MapLiveEndpoints();
                return app;
            case WireDialect.SimmsJson:
                app.MapSimmsJsonRest();
                return app;
            case var wire:
                throw new InvalidOperationException($"No REST dialect speaks the wire {wire}.");
        }
    }
}
