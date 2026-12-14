using System.Text.Json.Nodes;
using Platform.Protocol.Live;

namespace Platform.Protocol.TaiXiu.LiveBigSmall;

/// <summary>
/// Tài Xỉu Live's gen-B version (gid 2305; the client's <c>vgmn_110</c>) on the generation-B Live socket (docs/cong/go88/HOP-DONG-LIVE.md
/// §2): its plugin and command numbers. The client sends <c>["6", zone, Plugin, {cmd, …}]</c> and reads <c>[5, {cmd, …}]</c>
/// (<see cref="LiveGenerationBWire"/>). TXLM = T099/TXLiveMessage.ts, TXLR = T099/TXLiveRequestHandle.ts, the same in the Go88 and Hitclub
/// sources.
/// </summary>
public static class TaiXiuLiveBigSmallWire
{
    /// <summary>TXLR:23-25.</summary>
    public const string Plugin = "taixiu_live_gateway_plugin";

    /// <summary>
    /// SUBSCRIBLE (TXLM:2): the table's snapshot, asked when the game opens, when a maintenance ends and when the page regains its focus
    /// (TXLR:29-37), answered with the same cmd.
    /// </summary>
    public const long Subscribe = 15000;
}

/// <summary>
/// Its frames, each spelled as the client reads it. G = T099/TXLiveController.ts of the Go88 sources (Hitclub's a few lines up).
/// </summary>
public static class TaiXiuLiveBigSmallFrames
{
    private const long ExtensionResponse = 5;

    /// <summary>
    /// 15000 of the game under maintenance: <c>errC</c> 10005 on a snapshot of nothing. Its whole shape, never <c>{cmd, errC}</c>
    /// alone: the client reads <c>bs.length</c>, the history road and the chat history BEFORE it looks at <c>errC</c> (G:842-900,
    /// Hitclub's from :840; T095/TXController.ts:821-860), so a bare frame throws and the maintenance popup never shows. <c>gS</c> 1,
    /// waiting for a result, with no round: nothing counts down behind the popup, whose OK closes the game (G:1388-1400, Hitclub's
    /// from :1381).
    /// </summary>
    public static JsonArray Maintenance() =>
        new()
        {
            Int(ExtensionResponse),
            new JsonObject
            {
                ["cmd"] = Int(TaiXiuLiveBigSmallWire.Subscribe),
                ["sid"] = Int(0),
                ["gS"] = Int(1),
                ["rmT"] = Int(0),
                ["tFB"] = Int(0),
                ["tFP"] = Int(0),
                ["htr"] = new JsonArray(),
                ["bs"] = new JsonArray(),
                ["cH"] = new JsonArray(),
                ["dlN"] = "",
                ["errC"] = Int(LiveGenerationBWire.Maintenance),
            },
        };

    private static JsonValue Int(long value) => JsonValue.Create(value);
}
