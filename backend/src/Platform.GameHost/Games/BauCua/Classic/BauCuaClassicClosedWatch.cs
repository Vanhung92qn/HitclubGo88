using System.Text.Json.Nodes;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.BauCua.Classic;

/// <summary>
/// The watch of a socket that joins Bầu Cua Classic while its room is not served (the lead, 2026-10-16): it tells the page an
/// empty room, then that the game is closed — once — and nothing more. The empty room (INGAME_JOIN_TABLE_INFOS, waiting, no
/// player, no result) stops the page's 5 s join timer (BauCuaFullScreenGameView.ts:307-312, 527); the notice (MESSAGE_INGAME,
/// <c>t</c> 3) puts up a dialog, and the page, holding no bet, leaves by itself — <c>[4, "Simms", -1]</c>, answered left —
/// and goes back to the lobby (:419-424; BetGameOptionsPopup.ts:78-91). Shown once: no loop of reconnections.
/// </summary>
internal sealed class BauCuaClassicClosedWatch : IZoneWatch
{
    private readonly IHouseRoomSocket _socket;
    private JsonArray[]? _frames;

    /// <summary>Made for one join: its frames wait for the socket's turn, which takes them behind the join's answer.</summary>
    public BauCuaClassicClosedWatch(IHouseRoomSocket socket, params JsonArray[] frames)
    {
        _socket = socket;
        _frames = frames;
        socket.Waiting(this);
    }

    public string Plugin => "baucua-classic";

    public ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult(Interlocked.Exchange(ref _frames, null) is { Length: > 0 } frames ? Encode(_socket.PushCodec, frames) : []);

    public void Queued()
    {
    }

    public void Dispose() => Volatile.Write(ref _frames, null);
}
