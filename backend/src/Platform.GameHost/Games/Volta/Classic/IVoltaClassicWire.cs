using System.Text.Json.Nodes;
using Games.Volta;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Games.Volta.Classic;

/// <summary>
/// The 313 page's wire on this host's portal (docs/cong/THIET-KE-VOLTA-DOI-B.md §5 B): who the page's token stands for, the status of an
/// answer the host cannot give now, the match as the page reads it, and the REST bodies the two pages read apart (W3, W5–W8). Registered ONCE, with the host's socket dialect (<c>SocketDialects</c>, the portal layer): a host without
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

    /// <summary>
    /// The match shown, as this portal's page reads it in its socket's <c>current</c> frame and its <c>/volta</c> list
    /// (<see cref="VoltaClassicFrames.Current(JsonObject?)"/>, <see cref="VoltaClassicFrames.Leagues(JsonObject?)"/>). Pure.
    /// </summary>
    JsonObject MatchOf(VoltaMatchShown match, DateTimeOffset now);

    /// <summary>The player as <c>/user/getUserByToken</c> and <c>/user/getBalanceUser</c> tell it, the balance read from the ledger. Pure.</summary>
    JsonObject User(long playerId, string displayName, long balance);

    /// <summary>The results strip (<c>/volta/statistics</c>), of the mirror's results newest first. Pure.</summary>
    string Statistics(IReadOnlyList<VoltaResult> newestFirst);

    /// <summary>The decided matches (<c>/volta/history</c>), newest first, with the board's match of each when it holds it; the page asked. Pure.</summary>
    string History(IReadOnlyList<(VoltaResult Result, VoltaMatchRow? Match)> newestFirst, VoltaClassicPage page);

    /// <summary>
    /// The player's bets (<c>/volta/bet/groupReporting</c>): the player's own rounds this portal's page lists, read through the live money's
    /// desk, and the body; <paramref name="matches"/> the board's, <paramref name="page"/> the one asked.
    /// </summary>
    Task<string> BetReportingAsync(
        ILiveBetDesk desk, long playerId, VoltaClassicPage page, IReadOnlyList<VoltaMatchRow> matches, BusinessCalendar calendar,
        CancellationToken cancellationToken);

    /// <summary>
    /// The answer to <c>/volta/place-bet</c> (W8), told once the money's COMMIT answered: what the page shows of a bet taken, refused, or whose
    /// fate is unknown — the last never told as taken. Pure.
    /// </summary>
    JsonObject Bet(VoltaClassicBet bet);
}
