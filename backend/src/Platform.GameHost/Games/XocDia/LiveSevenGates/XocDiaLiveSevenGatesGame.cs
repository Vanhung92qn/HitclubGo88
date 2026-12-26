using Platform.Core.Live;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.Protocol.Live;
using Platform.Protocol.XocDia.LiveSevenGates;
using Gate = global::Games.XocDia.LiveSevenGates.XocDiaLiveSevenGate;
using Rules = global::Games.XocDia.LiveSevenGates.XocDiaLiveSevenGatesRules;

namespace Platform.GameHost.Games.XocDia.LiveSevenGates;

/// <summary>
/// Xóc Đĩa Live's gen-B version (gid 2306) on the generation-B Live socket — [6, "MiniGame2", "xocdia_live_gateway_plugin", {cmd, …}]
/// (docs/cong/go88/HOP-DONG-LIVE.md §3): its frames (14000-14016, 606), its seven gates by the page's <c>eid</c>
/// (T774/TableCellLSHXocDiaLive.ts:95-111), the Dealer's result as the page draws it — <c>d1</c> the WHITE faces (T774/XDLiveController.ts:
/// 1011-1090), the rules' result the red ones —, its words. The page's odds (assets/_atlas/XDLiveFaq.png, the same in both clients) are the
/// rules': Chẵn/Lẻ 1:2, 2 đỏ 2 trắng 1:2.65, 3-1 1:4, 4 of a colour 1:16, the stake within, a rake on the win.
/// </summary>
internal sealed class XocDiaLiveSevenGatesGame : ILiveGenerationBGame
{
    /// <summary>The rules' gate of each <c>eid</c>, in <c>eid</c> order: the order the frames list them.</summary>
    private static readonly IReadOnlyList<short> GatesByEid =
    [
        (short)Gate.FourRed, (short)Gate.ThreeRed, (short)Gate.DoublePair, (short)Gate.ThreeWhite, (short)Gate.FourWhite, (short)Gate.Even,
        (short)Gate.Odd,
    ];

    public short GameId => Rules.Gid;

    public string Name => "xocdia-live-genb";

    public ILiveGenerationBWire Wire => XocDiaLiveSevenGatesFrames.Instance;

    public IReadOnlyList<short> Gates => GatesByEid;

    /// <summary>The page's own words for the game under maintenance (T774/XDLiveController.ts:1850-1871).</summary>
    public string MaintenanceWords => "Xóc đĩa livestream đang bảo trì, vui lòng quay lại sau.";

    public long EidOf(short gate)
    {
        var eid = IndexOf(gate);
        return eid >= 0 ? eid : throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Xóc Đĩa Live.");
    }

    public short? GateOf(long eid) => eid is >= XocDiaLiveSevenGatesWire.FourRed and <= XocDiaLiveSevenGatesWire.Odd ? GatesByEid[(int)eid] : null;

    /// <summary>The WHITE faces, 4 − the red ones the rules read (<c>"0"</c>..<c>"4"</c>): the page lights its gates and its road from them.</summary>
    public LiveGenerationBResult? ResultOf(string? resultRaw, long sessionId) =>
        Rules.TryReadReds(resultRaw, out var reds) ? new LiveGenerationBResult([Rules.MostReds - reds], sessionId) : null;

    /// <summary>As written: the page reads nothing in a line (T774/ChatXDLiveController.ts:205-237).</summary>
    public string ShownChat(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text;
    }

    /// <summary>
    /// A balance not covered is 3000 with the page's words, never 3006: on that code the page leaves the game (T774/XDLiveController.ts:620-626;
    /// the lead of the portals, 2026-12-14). No gate excludes another.
    /// </summary>
    public (long Code, string Words) Refusal(LiveBetRefusal refusal) => LiveGenerationBWords.For(refusal, LiveGenerationBWire.Refused, exclusiveWords: null);

    /// <summary>Most on Chẵn and Lẻ, never both; the face gates light, as the C5 table's guests (XocDiaC5VirtualPlan).</summary>
    public LiveGenerationBGuestHabits Guests { get; } = new(
        "XocDia:LiveSevenGates:Bots",
        [
            ((short)Gate.Even, 34), ((short)Gate.Odd, 34), ((short)Gate.DoublePair, 12), ((short)Gate.ThreeRed, 7), ((short)Gate.ThreeWhite, 7),
            ((short)Gate.FourRed, 3), ((short)Gate.FourWhite, 3),
        ],
        MostGates: 2,
        Opposites: ((short)Gate.Even, (short)Gate.Odd),
        XocDiaLiveSevenGatesVoice.Instance);

    private static int IndexOf(short gate)
    {
        for (var eid = 0; eid < GatesByEid.Count; eid++)
        {
            if (GatesByEid[eid] == gate)
            {
                return eid;
            }
        }

        return -1;
    }
}
