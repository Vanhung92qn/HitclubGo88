using System.Text.Json.Nodes;
using Platform.Protocol.Live;

namespace Platform.Protocol.XocDia.LiveSevenGates;

/// <summary>
/// Xóc Đĩa Live's gen-B version (gid 2306; the client's <c>vgmn_109</c>, its V1 controller) on the generation-B Live socket
/// (docs/cong/go88/HOP-DONG-LIVE.md §3): its plugin and command numbers. The client sends <c>["6", zone, Plugin, {cmd, …}]</c> and reads
/// <c>[5, {cmd, …}]</c> (<see cref="LiveGenerationBWire"/>). XDLM = T774/XDLiveMessage.ts, XDLR = T774/XDLiveWSRequestHandler.ts of the Go88
/// sources; T775 in Hitclub's, the same lines.
/// </summary>
public static class XocDiaLiveSevenGatesWire
{
    /// <summary>XDLR:18-20.</summary>
    public const string Plugin = "xocdia_live_gateway_plugin";

    /// <summary>SUBSCRIBLE (XDLM:2): the table's snapshot, answered with the same cmd.</summary>
    public const long Subscribe = 14000;
}

/// <summary>Its frames, each spelled as the client reads it. XDC = T774/XDLiveController.ts.</summary>
public static class XocDiaLiveSevenGatesFrames
{
    private const long ExtensionResponse = 5;

    /// <summary>
    /// 14000 of the game under maintenance: <c>errC</c> 10005 on a snapshot of nothing. Its whole shape: the client walks <c>htr</c> and reads
    /// the chat history BEFORE it looks at <c>errC</c> (XDC:677-718, 1420-1430), so a bare frame throws and the maintenance popup never shows.
    /// <c>gS</c> 1 with no round: neither betting nor a result is drawn behind the popup, whose OK leaves the game (XDC:1850-1860).
    /// </summary>
    public static JsonArray Maintenance() =>
        new()
        {
            Int(ExtensionResponse),
            new JsonObject
            {
                ["cmd"] = Int(XocDiaLiveSevenGatesWire.Subscribe),
                ["sid"] = Int(0),
                ["gS"] = Int(1),
                ["rmT"] = Int(0),
                ["tFB"] = Int(0),
                ["htr"] = new JsonArray(),
                ["bs"] = new JsonArray(),
                ["cH"] = new JsonArray(),
                ["dlN"] = "",
                ["tTU"] = Int(0),
                ["errC"] = Int(LiveGenerationBWire.Maintenance),
            },
        };

    private static JsonValue Int(long value) => JsonValue.Create(value);
}
