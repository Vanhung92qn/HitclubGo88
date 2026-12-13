using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Infrastructure.Hosting;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The patched generation-B client's profile (docs/cong/go88/HOP-DONG-DANG-NHAP.md §1.5): what <c>loadServerConfig</c> reads first, at
/// <c>location.origin + "/" + configName</c>. Every URL is on the portal's own origin (<c>Platform:PublicOrigin</c>), the same for
/// every generation-B portal: the client reads the paths it was given, so no portal is named here.
/// <para>
/// Against the temporary profile the portal's door served before this (deploy/portal/Caddyfile at c168b0b9), exactly four keys differ —
/// both sockets' <c>isSubProtocol</c> is true (without it the web build opens its sockets without <c>["jwt", token2]</c>, and the host
/// refuses a socket with no handle), <c>user.register_url</c> is given (sign-up runs; production keeps it closed), and the door's marker
/// <c>profileSource</c> is gone. Not sent: <c>activePublicLobbyWeb</c> (the owner, 13/12: no public lobby, as the real Hitclub), the
/// lobby REST keys nothing serves yet (<c>jackpot_url</c>, <c>top_user_url</c>, <c>inbox</c>, <c>quest</c>, <c>gameStatusConfig</c>)
/// and every third party's (§1.5's table).
/// </para>
/// </summary>
internal static class SimmsJsonProfile
{
    /// <summary>The client's <c>configName</c>s (Go88's and Hitclub's) and their <c>demo</c> overlays, on every generation-B portal alike.</summary>
    public static readonly IReadOnlyList<string> Paths = ["/8go88", "/8go88demo", "/ahit", "/ahitdemo"];

    /// <summary>The profile's JSON, UTF-8 without a BOM: built once, as the API starts.</summary>
    public static byte[] Build(PublicOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        var profile = new JsonObject
        {
            ["user"] = new JsonObject
            {
                ["login_url"] = origin.Https(SimmsJsonRest.LoginPath),
                ["verify_token_url"] = origin.Https(SimmsJsonRest.VerifyPath),
                ["logout_url"] = origin.Https(SimmsJsonRest.LogoutPath),
                ["auth_url"] = origin.Https(SimmsJsonRest.AuthPath),
                ["register_url"] = origin.Https(SimmsJsonRest.RegisterPath),
            },
            ["server_vg"] = new JsonObject
            {
                ["card_game"] = new JsonObject
                {
                    ["uri"] = origin.Wss("/ws/card"),
                    ["isSubProtocol"] = true,
                    ["isNeedVerifyTokenFirst"] = false,
                    ["isSkipVerifyWhenLogin"] = false,
                },
                ["mini_game"] = new JsonObject
                {
                    ["uri"] = origin.Wss("/ws/mini"),
                    ["isSubProtocol"] = true,
                },
            },
            ["pay"] = new JsonObject
            {
                ["urls"] = new JsonObject { ["postSafeLoad"] = origin.Https(SimmsJsonRest.SafeLoadPath) },
            },
            ["isEnableRecaptcha"] = 0,
            // An object, empty while no remote FAQ is served: without it every help button throws on its first line
            // (CommonPrefabsManager.showPopupHelpImage and showPopupFAQRemote read popupFAQRemoteConfig[...] off a null).
            ["popupFAQRemoteConfig"] = new JsonObject(),
        };
        return JsonSerializer.SerializeToUtf8Bytes(profile);
    }
}
