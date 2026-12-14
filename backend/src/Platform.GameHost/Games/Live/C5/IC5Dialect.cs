using System.Text.Json.Nodes;
using Platform.Core.Identity;

namespace Platform.GameHost.Games.Live.C5;

/// <summary>
/// The C5 live game socket's wire on this host's portal (docs/cong/THIET-KE-C5-DOI-B.md §5): which of the host's games the
/// <c>gameId</c> of a page's URL names, who its <c>token</c> stands for, what a socket whose login is not live is told before its
/// close, and what a page is told when its bet or tip is refused or its round voided. Registered ONCE, with the host's socket dialect (<c>SocketDialects</c>, the portal layer): a host without one does not start,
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

    /// <summary>
    /// What the page that named <paramref name="pageGameId"/> in its URL (<see cref="C5LiveSocket.PageGameId"/>) is told when a seat
    /// refuses its bet or its tip (<see cref="C5LiveSocket.Refuse"/>): <paramref name="sunwinFrame"/>, the frame the seat built as it
    /// always told a Sunwin page, or this wire's frame for <paramref name="refusal"/>'s kind.
    /// </summary>
    JsonObject Refusal(string pageGameId, C5Refusal refusal, JsonObject sunwinFrame);

    /// <summary>
    /// What the page that named <paramref name="pageGameId"/> is told when a round it bet in is voided and its stakes refunded
    /// (<see cref="C5LiveSocket.TellRoundVoided"/>; Sicbo's seat alone tells one): <paramref name="sunwinFrame"/>, as a Sunwin page was always
    /// told, or a frame of this wire that its bundle shows the words of.
    /// </summary>
    JsonObject RoundVoided(string pageGameId, JsonObject sunwinFrame);
}

/// <summary>A C5 socket's admission: the live login its token stands for, or — none — the frame it is told before its close.</summary>
internal sealed record C5Admission(Session? Player, byte[] Refusal)
{
    public static C5Admission Admitted(Session player) => new(player, []);

    public static C5Admission Refused(byte[] frame) => new(null, frame);
}
