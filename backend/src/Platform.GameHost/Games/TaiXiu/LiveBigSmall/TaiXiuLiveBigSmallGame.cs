using Platform.Core.Live;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.Protocol.Live;
using Platform.Protocol.TaiXiu.LiveBigSmall;
using Rules = global::Games.TaiXiu.LiveBigSmall.TaiXiuLiveBigSmallRules;

namespace Platform.GameHost.Games.TaiXiu.LiveBigSmall;

/// <summary>
/// Tài Xỉu Live's gen-B version (gid 2305) on the generation-B Live socket — [6, "MiniGame2", "taixiu_live_gateway_plugin", {cmd, …}]
/// (docs/cong/go88/HOP-DONG-LIVE.md §2): its frames (15000-15013), its two gates — the page's <c>eid</c> IS the rules' gate (Tài 1, Xỉu 2) —,
/// the Dealer's three dice, its words. No rebet and no player list: the page sends neither.
/// </summary>
internal sealed class TaiXiuLiveBigSmallGame : ILiveGenerationBGame
{
    private static readonly IReadOnlyList<short> AllGates = [(short)TaiXiuLiveBigSmallWire.Tai, (short)TaiXiuLiveBigSmallWire.Xiu];

    public short GameId => Rules.Gid;

    public string Name => "taixiu-live-genb";

    public ILiveGenerationBWire Wire => TaiXiuLiveBigSmallFrames.Instance;

    public IReadOnlyList<short> Gates => AllGates;

    /// <summary>The page's own words for the game under maintenance (G T099/TXLiveController.ts:1394).</summary>
    public string MaintenanceWords => "Tài xỉu livestream đang bảo trì, vui lòng quay lại sau.";

    public long EidOf(short gate) => gate;

    public short? GateOf(long eid) => eid is TaiXiuLiveBigSmallWire.Tai or TaiXiuLiveBigSmallWire.Xiu ? (short)eid : null;

    /// <summary>The Dealer's dice, <c>d1</c>..<c>d3</c>, as the rules read them (<c>"d1d2d3"</c>).</summary>
    public LiveGenerationBResult? ResultOf(string? resultRaw, long sessionId) =>
        Rules.TryReadDice(resultRaw) is { } dice ? new LiveGenerationBResult([dice.First, dice.Second, dice.Third], sessionId) : null;

    /// <summary>
    /// "txl" written <c>TXL</c>, nothing else changed. 🔴 The page reads a line with "txl" in it as its own random dice, "[txl] a,b,c", and splits
    /// it with no check (T101/TXLiveChatController.ts:111-115, 286-287): a line with "txl" and no space after it throws in every page that shows
    /// it, and the chat box it was drawing into stays broken.
    /// </summary>
    public string ShownChat(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace("txl", "TXL", StringComparison.Ordinal);
    }

    /// <summary>A balance not covered is the page's 3006 (GLB:13); one side a round, as the rules hold.</summary>
    public (long Code, string Words) Refusal(LiveBetRefusal refusal) =>
        LiveGenerationBWords.For(refusal, LiveGenerationBWire.NotEnoughMoney, "Mỗi phiên chỉ được đặt Tài hoặc Xỉu.");

    /// <summary>One side a round, as a player's; the two alike.</summary>
    public LiveGenerationBGuestHabits Guests { get; } = new(
        "TaiXiu:LiveBigSmall:Bots",
        [((short)TaiXiuLiveBigSmallWire.Tai, 1), ((short)TaiXiuLiveBigSmallWire.Xiu, 1)],
        MostGates: 1,
        Opposites: ((short)TaiXiuLiveBigSmallWire.Tai, (short)TaiXiuLiveBigSmallWire.Xiu),
        TaiXiuLiveBigSmallVoice.Instance);
}
