using System.Text.Json.Nodes;
using Games.Volta;
using Games.Volta.Classic;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Games.Volta.Classic;

/// <summary>
/// The 313 page as Sunwin's speaks it (docs/THIET-KE-VOLTA.md §B.5.6; wire: docs/HOP-DONG-VOLTA.md §3–§5), as before the generation-B wire
/// (SocketGatewayTests.VoltaSunwinWire): its token is its agent ticket (<see cref="LiveAgentTickets"/>), and an answer the host cannot give now
/// is a 503 — any status but 200 makes the page log in again 10 s later (r004/VoltaHttpManager.ts:582-606); its match is
/// <see cref="VoltaClassicFrames.Match"/>'s, without the MD5 or the result code (fields 29, 30: the page reads neither); its bodies are
/// <see cref="VoltaClassicBodies"/>' — its histories one page of the newest 50, its bets the settled among its 50 newest ended rounds.
/// </summary>
internal sealed class VoltaClassicSunwinWire(LiveAgentTickets tickets) : IVoltaClassicWire
{
    public Task<Session?> PlayerOfAsync(string token, CancellationToken cancellationToken) => tickets.ResolveAsync(token, cancellationToken);

    public int UnreadStatus => StatusCodes.Status503ServiceUnavailable;

    public JsonObject MatchOf(VoltaMatchShown match, DateTimeOffset now) => VoltaClassicFrames.Match(match, now);

    public JsonObject User(long playerId, string displayName, long balance) => VoltaClassicBodies.User(playerId, displayName, balance);

    public string Statistics(IReadOnlyList<VoltaResult> newestFirst) => VoltaClassicBodies.Statistics(newestFirst);

    public string History(IReadOnlyList<(VoltaResult Result, VoltaMatchRow? Match)> newestFirst, VoltaClassicPage page) =>
        VoltaClassicBodies.History(newestFirst);

    public async Task<string> BetReportingAsync(
        ILiveBetDesk desk, long playerId, VoltaClassicPage page, IReadOnlyList<VoltaMatchRow> matches, BusinessCalendar calendar,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(desk);
        var rounds = await desk.ReadPlayerRoundsAsync(
            VoltaClassicRules.Id, playerId, 0, VoltaClassicBodies.MostTickets, inPlayToo: false, cancellationToken).ConfigureAwait(false);
        return VoltaClassicBodies.BetReporting(rounds.Rounds, calendar).ToJsonString();
    }

    /// <summary>A ticket "Active" when taken, "Pending" when unknown; a refusal, whatever its reason, a body without a ticket.</summary>
    public JsonObject Bet(VoltaClassicBet bet) => bet.Fate switch
    {
        VoltaClassicBetFate.Taken => VoltaClassicBodies.BetTaken(bet.Ticket!, bet.Stake),
        VoltaClassicBetFate.Unknown => VoltaClassicBodies.BetPending(bet.Ticket!, bet.Stake),
        _ => VoltaClassicBodies.BetRefused(),
    };
}
