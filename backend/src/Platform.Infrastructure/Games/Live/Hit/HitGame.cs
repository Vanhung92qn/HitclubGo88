using System.Text.Json;

namespace Platform.Infrastructure.Games.Live.Hit;

/// <summary>How a HITCLUB game's result is read: three dice (Tài Xỉu) or the red-coin count (Xóc Đĩa — 4 less the top-level d1, its white count).</summary>
public enum HitResultKind
{
    Dice3,
    XocDiaReds,
}

/// <summary>
/// One HITCLUB live game on the monitor: the dashboard game id, the <c>MiniGame2</c> zone, its gateway plugin, and the
/// cmd numbers its gateway speaks. Verified live (2026-11-08): the subscribe is two frames — request the initial state
/// (<see cref="InitialCmd"/>, which is also the cmd the initial state answers on) and then subscribe to the updates
/// (<see cref="UpdatesCmd"/> with the <c>iM</c> flag). A new round opens on <see cref="OpenCmd"/> and settles on
/// <see cref="ResultCmd"/> (Tài Xỉu 15000/15005/15006, Xóc Đĩa 14000/14005/14006).
/// </summary>
public sealed record HitGame(
    int GameId,
    string Zone,
    string Plugin,
    int InitialCmd,
    int UpdatesCmd,
    bool UpdatesIm,
    HitResultKind ResultKind,
    string WebOrigin)
{
    public int OpenCmd => InitialCmd + 5;   // 15005 / 14005
    public int ResultCmd => InitialCmd + 6; // 15006 / 14006

    /// <summary>The betting-update tick (15007 / 14007, UPDATE_BETTING: T099/TXLiveMessage.ts:9, T775/XDLiveMessage.ts:9): display-only, but
    /// it carries the maintenance code like the round frames do.</summary>
    public int UpdateCmd => InitialCmd + 7;

    /// <summary>The jackpot event (15100 / 14100, SEND_EVENT_JACKPOT_INFO: T099/TXLiveMessage.ts:22, T775/XDLiveMessage.ts:24): not read
    /// by the feed; only the monitor's frame recorder keeps it (<see cref="HitFrameRecorder"/>).</summary>
    public int JackpotCmd => InitialCmd + 100;

    /// <summary>Tài Xỉu Live — a native dealer table on zone MiniGame2. The TX gateway plugin differs per operator: HITCLUB
    /// uses "taixiu_live_gateway_plugin", B52 "taixiu_chanle_live_gateway_plugin" (its TX Live carries Chẵn/Lẻ gates too) —
    /// both settle on the same 15006 with three dice d1 d2 d3, so the result read is identical.</summary>
    public static HitGame TaiXiu(int gameId, string webOrigin, string plugin = "taixiu_live_gateway_plugin") =>
        new(gameId, "MiniGame2", plugin, 15000, 15012, true, HitResultKind.Dice3, webOrigin);

    /// <summary>
    /// Xóc Đĩa Live — a native dealer table on zone MiniGame2 (same gateway + cmd map on every operator). Its <c>d1</c> counts the WHITE
    /// coins on HITCLUB's table (1311, measured on its video 2026-12-14). B52's (1321) is read the same way but NOT measured: measure it on
    /// its own video before any table uses its results (docs/cong/THIET-KE-LIVE-DOI-B.md §7).
    /// </summary>
    public static HitGame XocDia(int gameId, string webOrigin) =>
        new(gameId, "MiniGame2", "xocdia_live_gateway_plugin", 14000, 14012, false, HitResultKind.XocDiaReds, webOrigin);

    /// <summary>The two subscribe frames the client sends, verbatim: <c>["6", zone, plugin, {cmd:initial}]</c> then
    /// <c>["6", zone, plugin, {cmd:updates, iM:flag}]</c>.</summary>
    public IEnumerable<string> SubscribeFrames()
    {
        yield return JsonSerializer.Serialize(new object[] { "6", Zone, Plugin, new Dictionary<string, object> { ["cmd"] = InitialCmd } });
        yield return JsonSerializer.Serialize(new object[] { "6", Zone, Plugin, new Dictionary<string, object> { ["cmd"] = UpdatesCmd, ["iM"] = UpdatesIm } });
    }
}
