using Platform.Core.Identity;

namespace Platform.GameHost.Games.Live.C5;

/// <summary>
/// The C5 live game socket's wire on this host's portal (docs/cong/THIET-KE-C5-DOI-B.md §5): which of the host's games the
/// <c>gameId</c> of a page's URL names, who its <c>token</c> stands for, and what a socket whose login is not live is told before its
/// close. Registered ONCE, with the host's socket dialect (<c>SocketDialects</c>, the portal layer): a host without one does not start,
/// and no seat asks which it is.
/// </summary>
internal interface IC5Dialect
{
    /// <summary>
    /// The wire id of the host's game (<see cref="IC5LiveGame.WireGameId"/>) that <paramref name="urlGameId"/> names, or null when it
    /// names none on this wire (the socket is refused with 404).
    /// </summary>
    string? WireGameIdOf(string urlGameId);

    /// <summary>What a socket is told, then closed with 1008, when its URL carries no token at all.</summary>
    byte[] NobodyFrame { get; }

    /// <summary>What a socket is told, then closed with 1008, when its login ended while it was open (the bus).</summary>
    byte[] LoginEndedFrame { get; }

    /// <summary>
    /// Who <paramref name="token"/> (not empty) stands for: a live login, or the frame its socket is told before it is closed. Run on
    /// the host's database door within the admission budget; a token that could not be read throws (503: it may be good).
    /// </summary>
    Task<C5Admission> AdmitAsync(string token, CancellationToken cancellationToken);
}

/// <summary>A C5 socket's admission: the live login its token stands for, or — none — the frame it is told before its close.</summary>
internal sealed record C5Admission(Session? Player, byte[] Refusal)
{
    public static C5Admission Admitted(Session player) => new(player, []);

    public static C5Admission Refused(byte[] frame) => new(null, frame);
}
