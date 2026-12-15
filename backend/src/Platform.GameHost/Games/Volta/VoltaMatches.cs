using Games.Volta;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Games.Volta;

/// <summary>
/// What a Volta page shows on each side of a match: the money and the people on Home and on Away — our players' (the live money's own
/// totals) and the virtual table's guests (display only, no money; docs/THIET-KE-VOLTA.md §B.5.9). Never the provider's.
/// </summary>
internal readonly record struct VoltaSideTotals(long HomeMoney, long AwayMoney, int HomeUsers, int AwayUsers)
{
    /// <summary>Nothing on either side.</summary>
    public static VoltaSideTotals None => default;

    /// <summary>Our players' money and people on a round of ours (the gates 1 Home and 2 Away of the live money's totals).</summary>
    public static VoltaSideTotals Of(LiveTableRead table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return new VoltaSideTotals(
            table.Totals.GetValueOrDefault(VoltaGates.IdOf(VoltaGate.Home)),
            table.Totals.GetValueOrDefault(VoltaGates.IdOf(VoltaGate.Away)),
            table.PlayersByGate.GetValueOrDefault(VoltaGates.IdOf(VoltaGate.Home)),
            table.PlayersByGate.GetValueOrDefault(VoltaGates.IdOf(VoltaGate.Away)));
    }

    /// <summary>These and <paramref name="other"/> together.</summary>
    public VoltaSideTotals Plus(VoltaSideTotals other) =>
        new(HomeMoney + other.HomeMoney, AwayMoney + other.AwayMoney, HomeUsers + other.HomeUsers, AwayUsers + other.AwayUsers);
}

/// <summary>
/// A match as a Volta page is told it: the provider's teams, logos and finish; the start <b>as shown</b> (<see cref="VoltaMatches.ShownStart"/>);
/// the winner once the round mirror holds the result; the totals on each side; and, as the feed last wrote them, the match's MD5, the result
/// code it hashes and its clip (the generation-B wire's; Sunwin's reads none of the three). Pure data.
/// </summary>
internal sealed record VoltaMatchShown(
    long EventId,
    string Home,
    string Away,
    DateTimeOffset StartsAt,
    DateTimeOffset ShownStart,
    DateTimeOffset? FinishesAt,
    string? HomeLogo,
    string? AwayLogo,
    VoltaGate? Winner,
    VoltaSideTotals Totals,
    string? Hash = null,
    string? ResultCode = null,
    string? VideoLink = null);

/// <summary>
/// Which match a Volta page shows and how (pure). The provider sends one match a frame — the newest: the one coming up, playing, or just
/// decided until the next one appears (the capture of 2026-11-18) — and so do we, from the display table's newest row. Its winner is the round
/// mirror's result (what the money settled on), never the provider's display fields.
/// </summary>
internal static class VoltaMatches
{
    /// <summary>The newest match by start of <paramref name="newestFirst"/>, as shown; null before the feed saw any.</summary>
    /// <param name="newestFirst">The display table's newest rows (<see cref="VoltaMatchStore.ReadNewestAsync"/>).</param>
    /// <param name="table">The live money's read of the game's table: our newest round, its totals and players.</param>
    /// <param name="results">The mirror's newest results (the money's <c>LiveTableView.Results</c>).</param>
    /// <param name="guests">
    /// The virtual table's totals on our round (display only): shown only on the match our round is on — where nobody can bet, no guest is
    /// shown betting.
    /// </param>
    /// <param name="clientLock">How long before the start the version's page locks its bet buttons (313: 2 s, 325: 4 s).</param>
    public static VoltaMatchShown? Current(
        IReadOnlyList<VoltaMatchRow> newestFirst, LiveTableRead table, IReadOnlyList<LiveResult> results, VoltaSideTotals guests,
        TimeSpan clientLock)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(results);
        if (newestFirst.Count == 0)
        {
            return null;
        }

        var match = newestFirst[0];
        var ours = table.Round is { } round && round.SessionId == match.EventId ? round : null;
        var totals = ours is null ? VoltaSideTotals.None : VoltaSideTotals.Of(table).Plus(guests);
        return new VoltaMatchShown(
            match.EventId, match.Home, match.Away, match.StartsAt, ShownStart(match.StartsAt, ours, clientLock), match.FinishesAt,
            match.HomeLogo, match.AwayLogo, WinnerOf(match.EventId, table, results), totals, match.Hash, match.ResultCode, match.VideoLink);
    }

    /// <summary>
    /// The start a page is told. A page locks its bet buttons a little before the start it is told (313 at 2 s, r006/VoltaPopup.ts:1347-1353;
    /// 325 at 4 s, r001/JVoltaController.ts:318-324), while our round closes at the provider's start less the money's margin (3 s,
    /// docs/THIET-KE-LIVE.md §5.3). But a page looks at its countdown only when a frame comes — once a second (<see cref="VoltaSocket.Every"/>;
    /// 313: <c>updateEventList</c> ⇒ <c>setCountdown</c>, r006/VoltaPopup.ts:299) —, so a lock aimed at our close fell on the first frame
    /// after it, up to a second late (e2e of 313, 656 ms: a bet in that second was refused). For a match a round of ours is on, the page is
    /// told our close less one frame's time plus its own lock: whatever the frames' phase, one of them locks the page before our round stops
    /// taking bets. 325 counts in whole seconds and is told its own (<c>VoltaBalanceMatches.ShownStartOf</c>). A second or so off the clip's
    /// own start, which only the video's skip reads. A match without a round of ours is told its own start.
    /// </summary>
    public static DateTimeOffset ShownStart(DateTimeOffset start, LiveBetRoundRecord? ours, TimeSpan clientLock) =>
        ours is null ? start : ours.ClosesAt - VoltaSocket.Every + clientLock;

    /// <summary>The winner of match <paramref name="eventId"/> as the round mirror holds it, or null while it has no readable result.</summary>
    public static VoltaGate? WinnerOf(long eventId, LiveTableRead table, IReadOnlyList<LiveResult> results)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(results);
        if (table.Dealer is { SessionId: var session, ResultRaw: { } raw } && session == eventId)
        {
            return VoltaResult.TryRead(raw)?.Winner;
        }

        foreach (var result in results)
        {
            if (result.SessionId == eventId)
            {
                return VoltaResult.TryRead(result.ResultRaw)?.Winner;
            }
        }

        return null;
    }
}
