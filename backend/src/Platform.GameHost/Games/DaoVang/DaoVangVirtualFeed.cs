using Games.DaoVang;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Games.DaoVang;

namespace Platform.GameHost.Games.DaoVang;

/// <summary>
/// Đào Vàng's virtual people on this host (docs/cong/go88/HOP-DONG-DAO-VANG.md §9): the crowd's names CrowdNames gives game 607, shown taking
/// money in the "who is playing" list (<c>tPI</c> and the <c>d</c> of 1504) and counted in <c>tP</c>. Display only — no wallet, no session row,
/// no ledger entry, nothing the levers weigh. A minute's turns are drawn once here and are the same on every host
/// (<see cref="DaoVangVirtualPlan"/>). Off ⇒ nothing, and the list is the real sessions alone.
/// </summary>
internal sealed class DaoVangVirtualFeed(DaoVangCrowd crowd, BusinessCalendar calendar, TimeProvider time)
{
    /// <summary>How many rows the client's popup keeps (PopupInfoUserBetMines.ts:36-45): what the list is cut to.</summary>
    public const int Kept = 30;

    /// <summary>
    /// How many minutes of turns a host draws before the one it starts in, so a player who enters at once sees a list rather than an empty popup.
    /// </summary>
    private const int Backfill = 3;

    /// <summary>The most minutes one pass catches up on: a host asleep (a laptop lid, a long stop-the-world) draws these and no more.</summary>
    private const int CatchUp = 5;

    private readonly Lock _gate = new();
    private readonly List<DaoVangGuestWin> _shown = [];

    private long _drawn = long.MinValue;
    private DateTimeOffset? _told;

    public bool Enabled => crowd.Enabled;

    /// <summary>
    /// How many the game says are playing — <c>tP</c>: its virtual audience of the hour (<see cref="BotAudience"/>, the settings'
    /// <c>audience_peak</c>) and the players this host has in the game. Null while the virtual people are off: the client then hides the label
    /// (MSC:153) rather than show a count of this host's zones alone.
    /// </summary>
    public long? Online(int watching)
    {
        if (!Enabled)
        {
            return null;
        }

        return BotAudience.Count(DaoVangGame.GameId, time.GetUtcNow(), calendar.TimeZone, crowd.Knobs) + watching;
    }

    /// <summary>
    /// The list a 1502 carries: the guests' turns and the real sessions together, newest first, cut to <see cref="Kept"/>. A real session always
    /// keeps its place — the guests are added to the list, never in front of anybody.
    /// </summary>
    public IReadOnlyList<DaoVangPlay> Played(IReadOnlyList<DaoVangPlay> real)
    {
        ArgumentNullException.ThrowIfNull(real);
        var now = time.GetUtcNow();
        var wins = Recent(now);
        if (wins.Count == 0)
        {
            return real.Count <= Kept ? real : [.. real.Take(Kept)];
        }

        return [.. real.Concat(wins.Select(Play)).OrderByDescending(play => play.At).ThenByDescending(play => play.PlayerId).Take(Kept)];
    }

    /// <summary>The guests' turns finished since the last call, oldest first: what a 1504 tells. Empty while off, and on the first call.</summary>
    public IReadOnlyList<DaoVangPlay> SinceLastTold()
    {
        if (!Enabled)
        {
            return [];
        }

        var now = time.GetUtcNow();
        lock (_gate)
        {
            DrawTo(now);
            var told = _told;
            _told = now;
            return told is not { } since ? [] : [.. _shown.Where(win => win.At > since && win.At <= now).OrderBy(win => win.At).Select(Play)];
        }
    }

    /// <summary>The guests' turns up to <paramref name="now"/>, newest first, at most <see cref="Kept"/> of them.</summary>
    private IReadOnlyList<DaoVangGuestWin> Recent(DateTimeOffset now)
    {
        if (!Enabled)
        {
            return [];
        }

        lock (_gate)
        {
            DrawTo(now);
            return [.. _shown.Where(win => win.At <= now).OrderByDescending(win => win.At).Take(Kept)];
        }
    }

    /// <summary>
    /// Draws every minute up to the one holding <paramref name="now"/>, and forgets what has fallen off the list. Under <see cref="_gate"/>.
    /// Nothing is drawn while this host cannot yet say who is in the game (<see cref="DaoVangCrowd.Knows"/>): it draws once it can, rather than
    /// show an empty list beside a host showing its guests.
    /// </summary>
    private void DrawTo(DateTimeOffset now)
    {
        if (!crowd.Knows)
        {
            return;
        }

        var slot = (long)DaoVangVirtualPlan.Slot.TotalSeconds;
        var minute = now.ToUnixTimeSeconds() / slot;
        if (_drawn == long.MinValue)
        {
            _drawn = minute - Backfill;
        }

        _drawn = Math.Max(_drawn, minute - CatchUp);
        var percent = LiveBotKnobs.BetPercent(crowd.Knobs, DaoVangVirtualPlan.PlayChance);
        while (_drawn <= minute)
        {
            var opens = DateTimeOffset.FromUnixTimeSeconds(_drawn * slot);
            _shown.AddRange(DaoVangVirtualPlan.ForMinute(_drawn, crowd.GuestsAt(opens), percent));
            _drawn++;
        }

        // Two lists' worth is plenty: the popup keeps Kept, and a turn drawn in the minute now running may still be in the future.
        if (_shown.Count > Kept * 2)
        {
            _shown.Sort((left, right) => left.At.CompareTo(right.At));
            _shown.RemoveRange(0, _shown.Count - (Kept * 2));
        }
    }

    private static DaoVangPlay Play(DaoVangGuestWin win) =>
        new(win.Guest.PlayerId, win.Guest.DisplayName, win.Stake, win.Paid, win.Factor, win.At);
}
