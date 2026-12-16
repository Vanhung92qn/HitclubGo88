using Platform.Core.Identity;

namespace Platform.GameHost.Games.Cc30;

/// <summary>
/// The cc30 door on this host's portal (docs/cong/THIET-KE-XI-DACH-DOI-B.md §8.2): who the token a cc30 client names stands for — the one
/// its socket opens with, its token login's, its popups' —, whether the host renews the socket's token, and which of the host's cc30 games
/// its socket serves. Registered ONCE, with the host's
/// socket dialect (<c>SocketDialects</c>, the portal layer): a host without one does not start, and nothing else of the door asks which it is.
/// </summary>
internal interface ICc30Dialect
{
    /// <summary>
    /// The login the token stands for — a live one — or null. Run on the host's database door; a token that could not be checked throws (it
    /// may be good).
    /// </summary>
    Task<Session?> AuthenticateAsync(string token, CancellationToken cancellationToken);

    /// <summary>
    /// Whether the host renews the socket's token while its login lives (<see cref="Cc30Session.RenewTokenAsync"/>): a token that runs out
    /// before its login does. One that lives as long as its login is never renewed.
    /// </summary>
    bool RenewsToken { get; }

    /// <summary>
    /// Whether the door's socket serves the cc30 game <paramref name="gameId"/> (<see cref="ICc30Game.GameId"/>). A host composes every cc30
    /// game its line has; a portal's door lets in only those its client plays: a socket is never handed another, so a request naming it
    /// finds no game of the host and is dropped (<see cref="Cc30Session"/>) — refused at the door, whatever its switch says.
    /// </summary>
    bool Serves(short gameId);
}
