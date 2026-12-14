using System.Net.WebSockets;

namespace Platform.GameHost.Realtime;

/// <summary>How a socket is closed: the status and reason of its close frame. Client sources: see SocketSession.</summary>
internal readonly record struct Closing(WebSocketCloseStatus Status, string? Reason)
{
    public static readonly Closing TooSlow = new(WebSocketCloseStatus.PolicyViolation, "too slow");
    public static readonly Closing TooManyFrames = new(WebSocketCloseStatus.PolicyViolation, "too many frames");
    public static readonly Closing TooManyRequests = new(WebSocketCloseStatus.PolicyViolation, "too many requests");
    public static readonly Closing Replaced = new(WebSocketCloseStatus.PolicyViolation, "replaced");
    public static readonly Closing NoLogin = new(WebSocketCloseStatus.PolicyViolation, "no login");

    /// <summary>Its login ended while its work queue was full: the kick could not wait its turn (docs/THIET-KE-P4.md §4.5.3).</summary>
    public static readonly Closing LoginEnded = new(WebSocketCloseStatus.PolicyViolation, "login ended");

    /// <summary>
    /// Kicked from its last zone, and its dialect closes such a socket once what it was told has gone out
    /// (<see cref="Dialects.ISocketDialect.ClosesWhenKicked"/>: the generation-B wire's code 105).
    /// </summary>
    public static readonly Closing KickedOut = new(WebSocketCloseStatus.PolicyViolation, "kicked");
    public static readonly Closing Malformed = new(WebSocketCloseStatus.InvalidPayloadData, "malformed frame");
    public static readonly Closing ServerError = new(WebSocketCloseStatus.InternalServerError, "server error");
    public static readonly Closing FrameTooBig = new(WebSocketCloseStatus.MessageTooBig, "frame too big");
    public static readonly Closing Normal = new(WebSocketCloseStatus.NormalClosure, null);

    /// <summary>1013 Try Again Later: a client whose ping loop runs reconnects and logs in again (GNRH:62-75, GNH:136-146).</summary>
    public static readonly Closing TryAgainLater = new((WebSocketCloseStatus)1013, "busy");

    /// <summary>1012 Service Restart: the host is draining (docs/THIET-KE-P4.md §4.7.1); the client reconnects to the other colour.</summary>
    public static readonly Closing ServiceRestart = new((WebSocketCloseStatus)1012, "service restart");

    // The card tables' closes (docs/THIET-KE-P6.md §5.9), each 1012: the client reconnects on the same path (GNRH:116-131)
    // and its next cmd 100 tells it where it stands — the one way of the client to synchronise that is proven
    // (docs/HOP-DONG-TIEN-LEN.md §7). The reason only tells an operator which of them it was.

    /// <summary>A seat's frames could not wait any longer: 64 waited, or the work queue refused their turn. Never a frame skipped instead.</summary>
    public static readonly Closing SeatBehind = new((WebSocketCloseStatus)1012, "seat behind");

    /// <summary>
    /// A room command on a socket that is bound to no seat, from the player who holds one at that table — another tab of
    /// the player took it over: dropped in silence the move is lost and the turn with it; closed, the page takes the seat back.
    /// </summary>
    public static readonly Closing SeatNotBound = new((WebSocketCloseStatus)1012, "seat not bound");

    /// <summary>A JoinRoom by a table's own id that cannot be accepted: never refused with words, its page may be AT that table.</summary>
    public static readonly Closing JoinUnserved = new((WebSocketCloseStatus)1012, "join unserved");

    /// <summary>A LeaveRoom its table did not answer in time: any refusal but the client's own sentence makes it leave a seat it still has.</summary>
    public static readonly Closing LeaveUnserved = new((WebSocketCloseStatus)1012, "leave unserved");

    /// <summary>The socket came on the path of a table server's slot that ANOTHER process holds: this host can never answer for it.</summary>
    public static readonly Closing SlotElsewhere = new((WebSocketCloseStatus)1012, "slot elsewhere");

    /// <summary>The slot of the socket's path was not swept within the time a LogIn is held for it.</summary>
    public static readonly Closing SlotNotReady = new((WebSocketCloseStatus)1012, "slot not ready");

    /// <summary>
    /// A client that plays every seat on the one socket it has (<see cref="Dialects.ISocketDialect.FollowsServerId"/> false: the
    /// generation-B wire) asked this host for a seat that is another slot's — one it holds, or a new one while this host's slot takes no
    /// new seat. Its socket closes and it reconnects, until the colour that holds that slot answers (docs/cong/go88/THIET-KE-BAN-CHOI.md §2).
    /// </summary>
    public static readonly Closing SeatElsewhere = new((WebSocketCloseStatus)1012, "seat elsewhere");
}
