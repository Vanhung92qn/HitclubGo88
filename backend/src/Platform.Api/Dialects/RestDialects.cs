using Platform.Api.ClientConfig;
using Platform.Api.Dialects.SimmsJson;
using Platform.Api.Identity;
using Platform.Api.Live;
using Platform.Api.Lobby;
using Platform.Api.Paygate;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Api.Dialects;

/// <summary>
/// The REST its client calls, on the wire of the portal the API runs for (<see cref="WireDialects"/>), chosen ONCE, here, as the API's
/// blocks are listed (step 1.3 of docs/cong/KE-HOACH-HITCLUB-GO88.md). What is no client's (health, the live relay) is listed beside
/// this for every wire.
/// <list type="bullet">
/// <item>Sunwin's: its five groups, in the order they always had — the client's boot configuration, <c>/id</c>, the lobby's, the payment
/// gateway's and the live pages'.</item>
/// <item>The generation-B clients' (Hitclub, Go88): their profile, captcha, login, sign-up, session check, logout and safe's balance
/// (<see cref="SimmsJsonRest"/>, step 2.1; docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7). Not one of Sunwin's is served to them.</item>
/// </list>
/// </summary>
internal static class RestDialects
{
    /// <summary>The blocks of the client's REST on the portal's wire, in their order.</summary>
    public static IApiModule[] RestModules(this IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return WireDialects.From(configuration) switch
        {
            WireDialect.Sunwin =>
            [
                new ClientConfigApiModule(),
                new IdentityApiModule(),
                new LobbyApiModule(),
                new PaygateApiModule(),
                new LiveApiModule(),
            ],
            WireDialect.SimmsJson => [new SimmsJsonApiModule()],
            var wire => throw new InvalidOperationException($"No REST dialect speaks the wire {wire}."),
        };
    }
}
