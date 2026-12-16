using System.Text.Json.Nodes;
using Platform.Core.Ledger;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Games.Cc30;

/// <summary>
/// One game of the cc30 framework on the host's one <c>/socket.io/</c> (docs/THIET-KE-BACCARAT.md §3.1): its requests are
/// the ones naming its <see cref="ServiceId"/> (as <c>serviceId</c>, or as a chat request's <c>chatServiceId</c>). A socket
/// gets the game's <see cref="ICc30Seat"/> at its first request of the game, and plays that game only.
/// </summary>
internal interface ICc30Game
{
    /// <summary>The client's service id (Config3979.ts:36 "3979", Config3971.ts:37 "3971"): every request names it, every message carries it.</summary>
    string ServiceId { get; }

    /// <summary>The game's id (gid): what the admin bans a person from (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, gate G4).</summary>
    short GameId { get; }

    /// <summary>The game's part of <paramref name="socket"/>.</summary>
    ICc30Seat Seat(Cc30Session socket);

    /// <summary>
    /// The game's requests that move money from the player's wallet into a round or a table — a sitting, a bet, a paid spin (part B2 of
    /// docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, Q5). Declared: a person the admin banned from the game keeps a seat, so a session or a round
    /// already entered goes on (a slot's free spins and its jackpot pick, a Cờ Úp game against the clock) and the tables are watched;
    /// only these are refused, each as it comes. Null: the game needs nothing of the player once a bet is in (its rounds settle alone):
    /// no seat is made for a banned person (gate G4) and the book closes a seated one's socket.
    /// </summary>
    IReadOnlySet<string>? Stakes => null;

    /// <summary>
    /// A request of a person the admin banned from the game — at the socket's first request of it (no seat made), or one of its
    /// <see cref="Stakes"/>: refused as the game's own "closed for maintenance" — the client leaves the game — or with the ban's words
    /// where the game's frame shows words (Xì Dách).
    /// </summary>
    void RefuseBanned(Cc30Session socket, string? commandId, string words) =>
        socket.SendPrivate(Cc30Wire.Error, Cc30Frames.Error(Cc30Wire.ServerMaintain, commandId), ServiceId);

    /// <summary>
    /// A line of chat (an emotion too) of a person whose chat the admin closed (part B3, gate C2): dropped, nothing told to the table; told
    /// to the writer only where the game's frame shows words (Xì Dách). The rest say nothing: no cc30 chat box shows its own line before the
    /// server tells it (BTDirector.ts:103, 256), so the line is simply not seen.
    /// </summary>
    void RefuseChat(Cc30Session socket, string? commandId, string words)
    {
    }

    /// <summary>
    /// The player's login ended (signed out, or in elsewhere): told as the game's client hears it before its socket is closed — <c>ep</c> 0033,
    /// which the cc30 games read as "gone" (BGT:178-183); a client that does not hear <c>ep</c> says it its own way (Xì Dách 2422's Ktek bundle).
    /// </summary>
    void TellLoginEnded(Cc30Session socket) =>
        socket.SendPrivate(Cc30Wire.Error, Cc30Frames.Error(Cc30Wire.LoginGone, null), ServiceId);

    /// <summary>A player's balances, from the bus or read: whatever the game keeps of them (its table's copy).</summary>
    void Offer(PlayerBalances balances);
}

/// <summary>A game's part of one socket: what the socket hands it of the client's requests.</summary>
internal interface ICc30Seat
{
    /// <summary>At the table: the socket's token is renewed while it is (<see cref="Cc30Tokens.RenewWhileSeatedAsync"/>).</summary>
    bool Seated { get; }

    /// <summary>A request of the game, on the socket's loop, its token already checked.</summary>
    Task HandleAsync(string eventName, JsonObject data, string? commandId, CancellationToken stop);

    /// <summary>The socket ended: give up what the game holds of it (its place at the table).</summary>
    void Released();
}
