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

    /// <summary>Our round on the match is settled or refunded (its money committed) — or, with no round of ours on it, the match has its result.</summary>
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
/// before it (r001/JVoltaController.ts:313-328) and only while the status is <c>"Active"</c>; <c>"Active"</c> only while our round takes bets,
/// the start it is told puts its lock before our close (<see cref="ShownStartOf"/>). A match no round of ours is on is never
/// <c>"Active"</c> — no button for a bet we would refuse.
/// </summary>
internal static class VoltaBalanceMatches
{
    /// <summary>The page locks its buttons 4 s before the start it is told (r001/JVoltaController.ts:126, 318-320).</summary>
    public static readonly TimeSpan ClientLock = TimeSpan.FromSeconds(4);

    /// <summary>
    /// How long before our close the page's lock falls, at the least. The page counts down by WHOLE seconds of the server's clock (field
    /// <c>"36"</c> floored, r001/JVoltaController.ts:443-446) and locks only on an <c>"Active"</c> frame whose count is ≤ 0 (r001:313-324) —
    /// the <c>"Finished"</c> that follows locks nothing (r001:375-376) —, and <c>"Active"</c> is told once a second (the socket's one-second
    /// timer) until our close. Told our close + 4 s, the lock fell on our close itself: no <c>"Active"</c> frame ever counted ≤ 0, and the
    /// buttons stayed on until the match started (a bet there declined). A lock on a whole second at least 2 s before our close leaves at
    /// least 2 s of <c>"Active"</c> frames after it: one of them, whatever the timer's phase, locks the page before we stop taking bets.
    /// </summary>
    public static readonly TimeSpan LockLead = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The start the page is told for our round closing at <paramref name="closesAt"/>: its lock (the told start less <see cref="ClientLock"/>)
    /// on the last whole second at least <see cref="LockLead"/> before our close. The video's skip reads the same start (now − it + 2 s,
    /// r006/JVoltaLiveStreamView.ts:164-165): the clip opens a second or two further on than the provider's own start would.
    /// </summary>
    public static DateTimeOffset ShownStartOf(DateTimeOffset closesAt)
    {
        var lockAt = (closesAt - LockLead).ToUniversalTime();
        return new DateTimeOffset(lockAt.Ticks - (lockAt.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero) + ClientLock;
    }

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
        if (ours is not null)
        {
            match = match with { ShownStart = ShownStartOf(ours.ClosesAt) };
        }

        // With a round of ours on the match, it is decided only once our money is: "Settled" makes the page ask its balance, once
        // (r001/JVoltaController.ts:378-387; the PAYOUT that follows plays the win and asks nothing). Told on the mirror's result alone, the
        // page asked before our settlement's COMMIT and showed the old balance until the next match (e2e of 325). A round frozen for its
        // refund (Voiding) has not given the money back yet: still "Finished".
        var refunded = ours is { Status: LiveBetRoundStatus.Voided };
        var decided = ours is null ? match.Winner is not null : ours.Status == LiveBetRoundStatus.Settled || refunded;
        var status = decided ? VoltaBalanceStatus.Settled
            : ours is { Status: LiveBetRoundStatus.Open } && now < ours.ClosesAt ? VoltaBalanceStatus.Active
            : VoltaBalanceStatus.Finished;

        // Playing from the provider's own start to its result (the capture: isLive true from the start, false again with "Settled").
        var live = !decided && now >= match.StartsAt;
        return new VoltaBalanceMatchShown(match, status, live, live ? row.VideoLink : null, row.HeadToHeadJson, refunded);
    }
}
