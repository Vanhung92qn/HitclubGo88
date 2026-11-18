using Games.Volta;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Games.Volta.Balance;

/// <summary>
/// A match's status as the 325 page reads field <c>"34"</c> (r001/JVoltaController.ts:39-42, 360-392): only <c>"Active"</c> counts the page down
/// and opens its buttons; <c>"Settled"</c> plays the winner and asks the balance again; anything else (the provider's <c>"Finished"</c>) does
/// neither.
/// </summary>
internal enum VoltaBalanceStatus
{
    /// <summary>Our round on the match takes bets.</summary>
    Active,

    /// <summary>Our round is closed (or there is none) and the match has no result yet — the provider's own word between its close and its result.</summary>
    Finished,

    /// <summary>The match has its result — or our round on it was refunded.</summary>
    Settled,
}

/// <summary>
/// A match as the 325 page is told it: the family's match (teams, the start as shown, the winner, the totals), its status, whether it is
/// playing, its clip while it is, and the provider's head-to-head (<c>"35"</c>, kept as the feed saw it). Pure data.
/// </summary>
internal sealed record VoltaBalanceMatchShown(
    VoltaMatchShown Match, VoltaBalanceStatus Status, bool IsLive, string? VideoLink, string? HeadToHeadJson, bool Refunded);

/// <summary>
/// Which match the 325 page shows and how (pure; docs/THIET-KE-VOLTA.md §B.3.8). The page counts down from the start it is told to 4 s
/// before it (r001/JVoltaController.ts:313-328) and only while the status is <c>"Active"</c>: told our close + 4 s and <c>"Active"</c> only while
/// our round takes bets, its buttons go off exactly when our round stops taking them. A match no round of ours is on is never
/// <c>"Active"</c> — no button for a bet we would refuse.
/// </summary>
internal static class VoltaBalanceMatches
{
    /// <summary>The page locks its buttons 4 s before the start it is told (r001/JVoltaController.ts:126, 318-320).</summary>
    public static readonly TimeSpan ClientLock = TimeSpan.FromSeconds(4);

    /// <summary>The newest match of <paramref name="newestFirst"/> as the page is told it at <paramref name="now"/>; null before the feed saw any.</summary>
    public static VoltaBalanceMatchShown? Current(
        IReadOnlyList<VoltaMatchRow> newestFirst, LiveTableRead table, IReadOnlyList<LiveResult> results, VoltaSideTotals guests, DateTimeOffset now)
    {
        if (VoltaMatches.Current(newestFirst, table, results, guests, ClientLock) is not { } match)
        {
            return null;
        }

        var row = newestFirst[0];
        var ours = table.Round is { } round && round.SessionId == match.EventId ? round : null;
        var refunded = ours is { Status: LiveBetRoundStatus.Voided or LiveBetRoundStatus.Voiding };
        var decided = match.Winner is not null || refunded;
        var status = decided ? VoltaBalanceStatus.Settled
            : ours is { Status: LiveBetRoundStatus.Open } && now < ours.ClosesAt ? VoltaBalanceStatus.Active
            : VoltaBalanceStatus.Finished;

        // Playing from the provider's own start to its result (the capture: isLive true from the start, false again with "Settled").
        var live = !decided && now >= match.StartsAt;
        return new VoltaBalanceMatchShown(match, status, live, live ? row.VideoLink : null, row.HeadToHeadJson, refunded);
    }
}
