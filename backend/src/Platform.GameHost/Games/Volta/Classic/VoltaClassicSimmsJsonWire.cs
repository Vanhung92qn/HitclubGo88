using System.Text.Json.Nodes;
using Games.Volta;
using Games.Volta.Classic;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Games.Volta.Classic;

/// <summary>
/// The 313 page as the generation-B clients' Volta bundle speaks it (docs/cong/THIET-KE-VOLTA-DOI-B.md §2, §5 W1–W7; the bundle's code is the
/// same line for line on Go88 and Hitclub):
/// <list type="bullet">
/// <item>its one token is the lobby's socket signature (<c>sg_…</c>, the host's <c>GamePlayManager.token</c>): the <c>token</c> header of its
/// GETs and POSTs (T753/VoGameHTTPManager.ts:195-198, 283-289) and the <c>token</c> of its socket's URL (T607/RMCVoltaConfig.ts:16), its login
/// live as the card socket's is (<see cref="IIdentityService.AuthenticateSocketAsync"/>); one that stands for no live login is a 401;</item>
/// <item>an answer the host cannot give now is a 500: the page says "Đã có lỗi xảy ra" to a 500 and stays, but takes any status from 418 — a
/// 503 among them — for the game's maintenance and goes back to the lobby (T753/VoGameHTTPManager.ts:151-169);</item>
/// <item>its match carries the MD5, the result code once the money settled, and is told playing once its clip came
/// (<see cref="VoltaClassicSimmsJsonFrames"/>);</item>
/// <item>its balance is a string, its statistics' counts and percents the other way round from Sunwin's, its histories paged with the count
/// to page through, its bets the rounds in play too (<see cref="VoltaClassicSimmsJsonBodies"/>).</item>
/// </list>
/// </summary>
internal sealed class VoltaClassicSimmsJsonWire(IIdentityService identity) : IVoltaClassicWire
{
    public Task<Session?> PlayerOfAsync(string token, CancellationToken cancellationToken) => identity.AuthenticateSocketAsync(token, cancellationToken);

    public int UnreadStatus => StatusCodes.Status500InternalServerError;

    public JsonObject MatchOf(VoltaMatchShown match, DateTimeOffset now) => VoltaClassicSimmsJsonFrames.Match(match, now);

    public JsonObject User(long playerId, string displayName, long balance) => VoltaClassicSimmsJsonBodies.User(playerId, displayName, balance);

    public string Statistics(IReadOnlyList<VoltaResult> newestFirst) => VoltaClassicSimmsJsonBodies.Statistics(newestFirst);

    public string History(IReadOnlyList<(VoltaResult Result, VoltaMatchRow? Match)> newestFirst, VoltaClassicPage page) =>
        VoltaClassicSimmsJsonBodies.History(newestFirst, page);

    /// <summary>
    /// The player's rounds, in play too, the newest <see cref="LiveBetStore.MostPlayerRoundsPerPage"/>: those refunded are not listed
    /// (<see cref="VoltaClassicSimmsJsonBodies.BetReporting"/>), so more are read than the page lists.
    /// </summary>
    public async Task<string> BetReportingAsync(
        ILiveBetDesk desk, long playerId, VoltaClassicPage page, IReadOnlyList<VoltaMatchRow> matches, BusinessCalendar calendar,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(desk);
        var rounds = await desk.ReadPlayerRoundsAsync(
            VoltaClassicRules.Id, playerId, 0, LiveBetStore.MostPlayerRoundsPerPage, inPlayToo: true, cancellationToken).ConfigureAwait(false);
        return VoltaClassicSimmsJsonBodies.BetReporting(rounds.Rounds, matches, page);
    }

    public JsonObject Bet(VoltaClassicBet bet) => VoltaClassicSimmsJsonBodies.Bet(bet);
}
