using Platform.Core.Identity;

namespace Platform.GameHost.Games.Volta.Classic;

/// <summary>
/// The 313 page's wire on this host's portal (docs/cong/THIET-KE-VOLTA-DOI-B.md §5 B): who the page's token stands for, and the status of an
/// answer the host cannot give now. Registered ONCE, with the host's socket dialect (<c>SocketDialects</c>, the portal layer): a host without
/// one does not start (<see cref="VoltaClassicRoutes.Map"/> asks for it), and no route asks which it is.
/// </summary>
internal interface IVoltaClassicWire
{
    /// <summary>
    /// Who <paramref name="token"/> (not empty) stands for — the page's <c>token</c> header, else its <c>token</c> query; its socket's
    /// <c>?token=</c> —: a live login, or null for nobody (a 401). Run on the host's database door within the admission budget; a token that
    /// could not be read throws (<see cref="UnreadStatus"/>: it may be good).
    /// </summary>
    Task<Session?> PlayerOfAsync(string token, CancellationToken cancellationToken);

    /// <summary>
    /// The status of an answer the host cannot give now — a token, or the balance of the player it stands for, that could not be read —: what
    /// makes the page ask again, never a nobody or a 0 (CLAUDE.md rule 20).
    /// </summary>
    int UnreadStatus { get; }
}
