using Platform.Core.Identity;

namespace Platform.GameHost.Games.C6;

/// <summary>
/// The C6 door on this host's portal: who the token a C6 client names stands for, and which of the host's C6 games it may
/// play. Registered ONCE, with the host's socket dialect (<c>SocketDialects</c>, the portal layer) — a host whose portal has
/// no C6 client registers none, and the door is not mapped.
/// </summary>
internal interface IC6Dialect
{
    /// <summary>
    /// The login the token stands for — a live one — or null. The token is the lobby's own session token, which the client
    /// keeps in localStorage <c>user_token</c> and sends as <c>x-token</c> (T837/C6_SettingsRepository.ts:28-31): the same
    /// one the Ktek bundles name, read the same way. Run on the host's database door; a token that could not be checked
    /// throws (it may be good).
    /// </summary>
    Task<Session?> AuthenticateAsync(string token, CancellationToken cancellationToken);

    /// <summary>Whether the door serves the C6 game <paramref name="gameId"/>; a game it does not serve is 403 whatever its switch says.</summary>
    bool Serves(short gameId);
}

/// <summary>A spin as the client asks it (GM:245): the whole body of <c>POST /slots/spin</c>.</summary>
/// <param name="SpinId">
/// 🔴 The idempotency key. The client takes it from the step before (GM <c>nextSpinId</c>) and sends the SAME one on every
/// retry of a lost call, so the same id must always answer the same step and never play a second one.
/// </param>
/// <param name="BetType">Always 0; the client has no other.</param>
/// <param name="FeatureBuy">1 for a bought free round, 0 otherwise.</param>
/// <param name="BetAmount">The bet in coins. Read only when the call opens a session: a cascade or a free spin stakes nothing.</param>
internal sealed record C6SpinAsk(string SpinId, int BetType, int FeatureBuy, long BetAmount);

/// <summary>
/// One game played over the C6 wire. The door authenticates, finds the game by its <c>x-game-id</c> and hands it the call;
/// everything the client reads of the answer is the game's (<see cref="C6Reply{T}"/> wraps it).
/// </summary>
internal interface IC6Game
{
    /// <summary>The client's own id of the game, sent as <c>x-game-id</c> and as <c>game_id</c> (<c>gps_aztec</c>).</summary>
    string ServiceId { get; }

    /// <summary>The platform's gid, for the switch and the ledger.</summary>
    short GameId { get; }

    /// <summary><c>GET /slots/game-info</c>: the player, the ladder, and a whole spin frame to open the scene on.</summary>
    Task<object> GameInfoAsync(Session player, CancellationToken cancellationToken);

    /// <summary><c>POST /slots/spin</c>: one spin, one cascade step or one free spin — which, the open session decides.</summary>
    Task<object> SpinAsync(Session player, C6SpinAsk ask, CancellationToken cancellationToken);

    /// <summary><c>GET /slots/tickets</c>: a page of the player's finished rounds.</summary>
    Task<object> TicketsAsync(Session player, int page, int limit, CancellationToken cancellationToken);

    /// <summary><c>GET /slots/tickets/{id}</c>: one round with every step of it.</summary>
    Task<object> TicketAsync(Session player, string ticket, CancellationToken cancellationToken);
}
