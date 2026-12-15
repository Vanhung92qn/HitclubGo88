using System.Text.Json.Nodes;
using Platform.Infrastructure.Games.XiDach;
using Platform.Protocol.XiDach.HoangGia;

namespace Platform.GameHost.Games.XiDach.HoangGia;

/// <summary>
/// What just happened at a solo table, <c>le</c> (PRV:194-223, 537-606, 959-981): worked out as the difference between the state a socket
/// was last sent and the one it is sent now — every frame is the whole state, the client plays what changed. Pure.
/// </summary>
internal static class XiDachHoangGiaSoloEvents
{
    /// <summary>
    /// <list type="bullet">
    /// <item><c>dl</c>: results the dealer now collects or pays — a hand's result shown that is not a tie, or a side bet's — with the player's
    /// id: the client sends the chips of every such hand it has not sent yet (PRV:537-606).</item>
    /// <item><c>bad</c>, <c>ai</c>: "chống non" drew cards into a hand since the last frame (PRV:959-981; PUB:1306-1308).</item>
    /// <item><c>iPAPs</c>: "xét hết" — phase 9 has begun with hands left to turn over (PRV:218-219).</item>
    /// <item><c>wnb</c>: betting opened for a seat that sat out <see cref="XiDachRoundStore.IdleWarningFrom"/> rounds or more (PRV:212-214; CFG
    /// NOTIFY_NEED_TO_BET: "Sau 3 ván nữa không cược, bạn sẽ được mời ra khỏi bàn").</item>
    /// </list>
    /// </summary>
    public static JsonObject? Between(XiDachHoangGiaSoloState? before, XiDachHoangGiaSoloState now, XiDachTableRead read, XiDachHoangGiaViewer viewer, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(viewer);
        var events = new JsonObject();
        var sameRound = before is not null && before.GameNumber == now.GameNumber;
        if (sameRound && Settled(now) > Settled(before!))
        {
            events["dl"] = viewer.ExternalId;
        }

        if (sameRound && read.Round is { } round && round.Hands.Any(hand =>
                hand.Key.PlayerId == viewer.PlayerId && hand.AutoDrawn
                && now.Hands.FirstOrDefault(shown => shown.HandNo == hand.Key.HandNo)?.Hand.NumOfCards
                   > before!.Hands.FirstOrDefault(shown => shown.HandNo == hand.Key.HandNo)?.Hand.NumOfCards))
        {
            events["bad"] = 1;
            events["ai"] = 1;
        }

        if (now.Phase == XiDachHoangGiaWire.PhaseResult && (!sameRound || before!.Phase != XiDachHoangGiaWire.PhaseResult)
            && read.Round is { } checking && XiDachHoangGiaTimeline.Of(checking).CheckingAll(at))
        {
            events["iPAPs"] = 1;
        }

        if (now.Phase == XiDachHoangGiaWire.PhaseBetting && (!sameRound || before!.Phase != XiDachHoangGiaWire.PhaseBetting)
            && read.Seats.FirstOrDefault(seat => seat.PlayerId == viewer.PlayerId) is { IdleRounds: >= XiDachRoundStore.IdleWarningFrom })
        {
            events["wnb"] = 1;
        }

        return events.Count > 0 ? events : null;
    }

    /// <summary>The results the dealer has to collect or pay, as a frame shows them.</summary>
    private static int Settled(XiDachHoangGiaSoloState state) =>
        state.Hands.Count(hand => hand.Hand.WinLose is { } result && result != XiDachHoangGiaWire.Tie) + state.SideResults.Count;
}
