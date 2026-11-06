using Games.Chan;
using Platform.Infrastructure.Games.Chan;
using Platform.Protocol.Chan;

namespace Platform.GameHost.Games.Chan;

/// <summary>A client phase (<c>cs</c>) with its start and end, in the round's clock (epoch milliseconds of the database).</summary>
internal readonly record struct ChanPhaseAt(int Phase, long Starts, long Ends);

/// <summary>
/// The client's phases (docs/HOP-DONG-CHAN.md §7.1; GameState7992.ts:82-155) as the server's state makes them, the path the client accepts
/// from one to another, and the deadlines of a waiting table (docs/THIET-KE-CHAN.md §8).
/// </summary>
internal static class ChanTimeline
{
    public const int Waiting = 0;
    public const int PlayersReady = 1;
    public const int HostStarted = 2;
    public const int Init = 3;
    public const int DealerDraw = 4;
    public const int Deal = 5;
    public const int Playing = 6;
    public const int WaitWin = 7;
    public const int WaitWinOver = 8;
    public const int Call = 9;
    public const int Verify = 10;
    public const int Show = 11;
    public const int Finish = 12;
    public const int End = 13;

    /// <summary>A waiting phase has no end the client waits for: a far one (the next phase comes when the owner starts).</summary>
    public const long WaitingSpan = 24L * 60 * 60 * 1000;

    /// <summary>How long a seat may sit without getting ready (0051), an owner without starting (0052), a player alone (0053).</summary>
    public const long ReadyWithin = 30_000;

    public const long StartWithin = 30_000;

    public const long AloneWithin = 5 * 60_000;

    /// <summary>Rounds in a row a seat may only watch (0056).</summary>
    public const int WatchedRoundsKept = 2;

    // GameState7992.ts:82-155: the phases the client accepts after each.
    private static readonly int[][] Next =
    [
        [PlayersReady], [PlayersReady, HostStarted], [Init], [DealerDraw], [Deal], [Playing], [Playing, WaitWin, Verify],
        [WaitWinOver], [Call], [Verify, Show], [Show], [Finish], [End], [Waiting],
    ];

    /// <summary>
    /// The phases to send to take the client from <paramref name="from"/> to <paramref name="to"/>, each one it accepts after the one
    /// before: the shortest such path, <paramref name="to"/> last. Empty when the client is there already.
    /// </summary>
    public static IReadOnlyList<int> Path(int from, int to)
    {
        if (from == to)
        {
            return [];
        }

        if (from is < Waiting or > End)
        {
            return [to];
        }

        var before = new int[End + 1];
        Array.Fill(before, -1);
        var queue = new Queue<int>([from]);
        before[from] = from;
        while (queue.Count > 0)
        {
            var phase = queue.Dequeue();
            foreach (var next in Next[phase])
            {
                if (before[next] >= 0)
                {
                    continue;
                }

                before[next] = phase;
                if (next == to)
                {
                    var path = new List<int> { to };
                    for (var at = phase; at != from; at = before[at])
                    {
                        path.Add(at);
                    }

                    path.Reverse();
                    return path;
                }

                queue.Enqueue(next);
            }
        }

        return [to];
    }

    /// <summary>The frame that enters a phase (GS:450-500): the client then waits for the next one before its end.</summary>
    public static string FrameOf(int phase) => phase switch
    {
        Waiting => ChanWire.Waiting,
        PlayersReady => ChanWire.PlayersReady,
        HostStarted => ChanWire.HostStarted,
        Init => ChanWire.InitGame,
        DealerDraw => ChanWire.DealerDrawStarted,
        Deal => ChanWire.DealStarted,
        Playing => ChanWire.PlayStarted,
        WaitWin or WaitWinOver => ChanWire.WinResult,
        Call => ChanWire.CallStarted,
        Verify or Show => ChanWire.ResultsStarted,
        Finish => ChanWire.FinishStarted,
        End => ChanWire.EndStarted,
        _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, "No such phase."),
    };

    /// <summary>The round shown at a table at <paramref name="nowMs"/>: one in play, or one whose result phases still run; none while it waits.</summary>
    public static ChanRoundRead? Shown(ChanTableRead read, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(read);
        return read.Round is { } round && (round.Status == ChanRoundRead.Playing || !round.ResultsOverAt(nowMs)) ? round : null;
    }

    /// <summary>The phase of a round at one of its moments: <paramref name="round"/> as it was at <paramref name="atMs"/>.</summary>
    public static ChanPhaseAt Of(ChanRoundRead read, Round round, long atMs)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(round);
        var deadline = round.NextDeadline ?? atMs;
        return round.Stage switch
        {
            Stage.DealerDraw when round.StockGroup is null && atMs < read.StartedMs + ChanClock.Init =>
                new ChanPhaseAt(Init, read.StartedMs, read.StartedMs + ChanClock.Init),
            Stage.DealerDraw => new ChanPhaseAt(DealerDraw, round.StockGroup is null ? read.StartedMs + ChanClock.Init : atMs, deadline),
            Stage.Dealt => new ChanPhaseAt(Deal, atMs, deadline),
            Stage.OverWin => new ChanPhaseAt(WaitWin, atMs, deadline),
            Stage.Calling => new ChanPhaseAt(Call, atMs, deadline),
            Stage.Ended => Results(read.EndedMs ?? atMs, atMs, read.Status != ChanRoundRead.Playing),
            _ => new ChanPhaseAt(Playing, atMs, deadline),
        };
    }

    /// <summary>The phase of a shown round at <paramref name="nowMs"/>: its last moment's, moved on by the clock where the clock moves it.</summary>
    public static ChanPhaseAt Now(ChanRoundRead read, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(read);
        var last = read.Moves.Count == 0 ? read.StartedMs : read.Moves[^1].AtMs;
        var round = read.Round;
        return round.Stage switch
        {
            Stage.DealerDraw when round.StockGroup is null && nowMs >= read.StartedMs + ChanClock.Init =>
                new ChanPhaseAt(DealerDraw, read.StartedMs + ChanClock.Init, round.NextDeadline ?? nowMs),
            Stage.Ended => Results(read.EndedMs ?? last, nowMs, read.Status != ChanRoundRead.Playing),
            _ => Of(read, round, Math.Max(last, read.StartedMs)),
        };
    }

    /// <summary>A waiting table's phase: from when its last round's results ended (or from <paramref name="sinceMs"/>), no end.</summary>
    public static ChanPhaseAt Waited(long sinceMs) => new(Waiting, sinceMs, sinceMs + WaitingSpan);

    /// <summary>The result phases after play ended at <paramref name="endedMs"/>, at <paramref name="nowMs"/> (waiting once they are over).</summary>
    /// <remarks>
    /// A round not yet settled stays in the checking phase (10), whatever the clock: the phases after it show the money (wam, pwa), and nothing
    /// is told paid before the settlement commits (CLAUDE.md rule 19). Settled within the second as a rule; a settlement that waits longer
    /// (no host holding the lease, the escrow's brake) leaves the client to time out of phase 10 and join again.
    /// </remarks>
    private static ChanPhaseAt Results(long endedMs, long nowMs, bool settled)
    {
        var verify = endedMs + ChanClock.Verify;
        if (!settled)
        {
            return new ChanPhaseAt(Verify, endedMs, verify);
        }

        var show = verify + ChanClock.Show;
        var finish = show + ChanClock.Finish;
        var end = finish + ChanClock.EndGame;
        return nowMs switch
        {
            _ when nowMs < verify => new ChanPhaseAt(Verify, endedMs, verify),
            _ when nowMs < show => new ChanPhaseAt(Show, verify, show),
            _ when nowMs < finish => new ChanPhaseAt(Finish, show, finish),
            _ when nowMs < end => new ChanPhaseAt(End, finish, end),
            _ => Waited(end),
        };
    }

    /// <summary>When the table started waiting: its last round's results over, or never (no round yet: each seat counts from its joining).</summary>
    public static long WaitingSinceMs(ChanTableRead read) =>
        read.Round is { Status: ChanRoundRead.Settled, EndedMs: { } ended } ? ended + ChanClock.Results
        : read.Round is { Status: ChanRoundRead.Voided } voided ? voided.Moves.Count == 0 ? voided.StartedMs : voided.Moves[^1].AtMs
        : long.MinValue;

    /// <summary>
    /// What ends a seat of a waiting table, and when (docs/THIET-KE-CHAN.md §8): alone too long (53), not ready (51), the owner not starting
    /// once everyone is ready (52), two rounds only watched (56, at once). None while a round is shown, or for an owner still waiting for others.
    /// </summary>
    public static (short Reason, long StartsMs, long EndsMs)? KickOf(ChanTableRead read, ChanSeatRow seat, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(seat);
        if (Shown(read, nowMs) is not null)
        {
            return null;
        }

        if (seat.WatchedRounds >= WatchedRoundsKept)
        {
            return (56, nowMs, nowMs);
        }

        var since = Math.Max(WaitingSinceMs(read), seat.JoinedAt.ToUnixTimeMilliseconds());
        if (read.Seats.Count < Round.MinSeats)
        {
            return (53, since, since + AloneWithin);
        }

        if (read.Owner?.PlayerId != seat.PlayerId)
        {
            return seat.Ready ? null : (51, since, since + ReadyWithin);
        }

        if (!ChanRoundStore.CanStart(read.Seats, read.Round, seat.PlayerId, nowMs))
        {
            return null;
        }

        var ready = read.Seats.Where(other => other.PlayerId != seat.PlayerId)
            .Select(other => Math.Max(other.ReadyAt?.ToUnixTimeMilliseconds() ?? long.MinValue, other.JoinedAt.ToUnixTimeMilliseconds()))
            .Append(since)
            .Max();
        return (52, ready, ready + StartWithin);
    }
}
