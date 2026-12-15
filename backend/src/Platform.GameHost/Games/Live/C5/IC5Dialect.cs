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
    /// the host's database door within the admission budget; a token that could not be read throws (503: it may be good). The chat
    /// socket's token is read here too (step C5): a refusal is its 401, the frame unsent.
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

    /// <summary>
    /// What the page that named <paramref name="pageGameId"/> reads beyond the frames its seat built as Sunwin's pages were always told
    /// (docs/cong/THIET-KE-C5-DOI-B.md §2.7): a seat asks it what the page reads — never which portal this is.
    /// </summary>
    C5Extras ExtrasOf(string pageGameId);

    /// <summary>
    /// Whether the chat socket answers a page's <c>PING</c> with a <c>PONG</c> (step C5, docs/cong/THIET-KE-C5-DOI-B.md §2.4, §2.8): what the page
    /// does — the generation-B bundles ping their chat every 15 s and reconnect one silent for 30 s —, never which portal this is. The
    /// <c>PONG</c> every <see cref="C5ChatSocket.KeepAlive"/> is sent either way.
    /// </summary>
    bool AnswersChatPing { get; }

    /// <summary>
    /// What the chat's frames carry beyond those Sunwin's pages were always told (step C5b, docs/cong/THIET-KE-C5-DOI-B.md §2.8): what the
    /// page reads — never which portal this is.
    /// </summary>
    C5ChatExtras ChatExtras { get; }
}

/// <summary>
/// What a C5 page's chat reads beyond Sunwin's frames (step C5b): who said each line and who the page is (<c>memberId</c>: its own lines
/// marked), the room's least balance to chat (<c>minBalance</c>: the page's own check and its words), and a refusal's own kind in
/// BACK_ERROR (a flood, a ban — each its words on the page).
/// </summary>
internal sealed record C5ChatExtras(bool Members, bool LeastBalance, bool RefusalKinds)
{
    /// <summary>Nothing beyond Sunwin's frames: Sunwin's pages.</summary>
    public static C5ChatExtras None { get; } = new(Members: false, LeastBalance: false, RefusalKinds: false);
}

/// <summary>
/// What a C5 page reads beyond its seat's Sunwin frames (step C4): its balance — in the 100 and in a 102 after each change of it — and the
/// Dealer round's number as the <c>roundId</c> it tells a new round by.
/// </summary>
internal sealed record C5Extras(bool Balance, bool RoundId)
{
    /// <summary>Nothing beyond its seat's frames: Sunwin's pages.</summary>
    public static C5Extras None { get; } = new(Balance: false, RoundId: false);
}

/// <summary>A C5 socket's admission: the live login its token stands for, or — none — the frame it is told before its close.</summary>
internal sealed record C5Admission(Session? Player, byte[] Refusal)
{
    public static C5Admission Admitted(Session player) => new(player, []);

    public static C5Admission Refused(byte[] frame) => new(null, frame);
}
