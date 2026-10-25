using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Games.XocDia;

/// <summary>
/// Which chat lines a Xóc Đĩa version's narrator tells, read by read (the family's since 2026-10-16: Tứ Linh's, moved here with
/// its rooms a number): Tài Xỉu's policy (<see cref="TaiXiu.LiveChat"/>, where the reasons for each part of it are written)
/// for each room on its own, and without a history — the client shows a line as a bubble over its writer's seat for a few
/// seconds and keeps nothing of it (XocDiaTuLinhGameView.ts:1526-1544; the classic game's, XocDiaFullScreenGameView.ts:613-616).
/// <list type="bullet">
/// <item>A line is one frame for every zone in its room: no more than <see cref="LinesPerSecond"/> are told in any one second
///   in a room. A line over that WAITS while it is young (<see cref="Wait"/>, on the database's clock), and the places of each
///   second go to the WRITER told longest ago, for its oldest waiting line — not to the lines in the order they came: a volley
///   of many accounts takes its turns among everybody else's.</item>
/// <item>A line that will not be told — too old, or over a bound (<see cref="WaitingPerWriter"/>, <see cref="WaitingInRoom"/>)
///   — is handed back: told to its own writer's zones alone, since the client shows a player nothing of its own line until it
///   comes back (XocDiaTuLinhUserChatPopup.ts:79-94). It is never told to the room after that, and never twice.</item>
/// <item>Every line written is read — all the version's rooms in one read — by its number, the lines that commit late among them
///   (<see cref="LateCommits"/>); a narrator too far behind to tell what it reads skips ahead to the newest (<see cref="SkipBeyond"/>).</item>
/// </list>
/// </summary>
/// <remarks>The narrator's loop only.</remarks>
/// <param name="rooms">The version's rooms, 0 to <paramref name="rooms"/> − 1: a line of another room is never told.</param>
internal class XocDiaLiveChat(TimeProvider time, short rooms)
{
    /// <summary>How long after it was written a line may still be told to its room, on the database's clock: Tài Xỉu's.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>Lines told in a room in any one second: Tài Xỉu's for its whole chat.</summary>
    public const int LinesPerSecond = 4;

    /// <summary>
    /// Lines one read takes, of all the rooms: four reads a second are 256 lines a second, sixteen times what four rooms may
    /// be told — at a line every 3 s an account (Tứ Linh's <see cref="TuLinh.XocDiaTuLinhDualGame.Chat"/>), 768 accounts writing
    /// without a pause.
    /// </summary>
    public const int ReadBound = 64;

    /// <summary>
    /// With more lines unread than the reads of <see cref="Wait"/> can take (20 reads), the oldest would be read too old to be
    /// told: the next read takes the newest and the rest is skipped — read by nobody, counted (<c>xocdia.chat.skipped</c>).
    /// </summary>
    public const int SkipBeyond = ReadBound * 20;

    /// <summary>Lines of ONE writer that wait in a room: its budget is two at once and one every 3 s — three within <see cref="Wait"/>.</summary>
    public const int WaitingPerWriter = 4;

    /// <summary>
    /// Lines that wait in a room. No more than 4 a second for <see cref="Wait"/> — twenty — can be told of them before they are
    /// too old: with more waiting, the lines last in the order of telling are handed back at once. It bounds this host's memory.
    /// </summary>
    public const int WaitingInRoom = 64;

    /// <summary>
    /// Numbers the narrator keeps looking under: a line becomes visible when its INSERT commits, not in the order of the
    /// numbers, so one may appear below lines already read — Tài Xỉu's bound (<see cref="TaiXiu.LiveChat.LateCommits"/>).
    /// </summary>
    public const int LateCommits = 128;

    /// <summary>Writers of a room whose last telling is remembered. One forgotten counts as never told: first in line, as the one told longest ago is.</summary>
    public const int WritersRemembered = 1_024;

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private readonly Room[] _rooms = rooms > 0
        ? [.. Enumerable.Range(0, rooms).Select(_ => new Room())]
        : throw new ArgumentOutOfRangeException(nameof(rooms), rooms, "A version has a room at least.");

    private long[] _seen = [];

    /// <summary>Nothing is looked for at or below this number.</summary>
    public long After { get; private set; }

    /// <summary>The numbers above <see cref="After"/> already read, ascending.</summary>
    public IReadOnlyList<long> Seen => _seen;

    /// <summary>A narrator that starts: reading goes on after <paramref name="newest"/>, and nothing written before is told.</summary>
    public void Begin(long newest)
    {
        After = newest;
        _seen = [];
        foreach (var room in _rooms)
        {
            room.Clear();
        }
    }

    /// <summary>
    /// What one read makes of the lines (<paramref name="read"/>: lines not read before, oldest first): the lines to tell
    /// their rooms now and those handed back to their writers, each oldest first — and from here they are told: what waits
    /// is kept for the reads that follow, and the next read goes on after this one.
    /// </summary>
    public Turn Take(XocDiaChatRead read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var now = time.GetUtcNow();
        var live = new List<XocDiaChatLine>();
        var held = new List<XocDiaChatLine>();
        var byRoom = read.Lines.ToLookup(line => line.Room);
        for (short room = 0; room < _rooms.Length; room++)
        {
            _rooms[room].Take(byRoom[room], read.SeenAt, now, live, held);
        }

        live.Sort((one, other) => one.Id.CompareTo(other.Id));
        held.Sort((one, other) => one.Id.CompareTo(other.Id));
        return new Turn(live, held, Advance(read));
    }

    /// <summary>
    /// Where the read after <paramref name="read"/> goes on, and how many lines it skips. Every number read is remembered while
    /// it is among the newest <see cref="LateCommits"/> read, and nothing is looked for below the oldest remembered.
    /// </summary>
    private long Advance(XocDiaChatRead read)
    {
        if (read.Lines.Count == 0)
        {
            return 0;
        }

        var last = read.Lines[^1].Id;
        if (read.Lines.Count >= ReadBound && read.Newest - last > SkipBeyond)
        {
            After = read.Newest - ReadBound;
            _seen = [];
            return After - last;
        }

        long[] seen = [.. _seen.Concat(read.Lines.Select(line => line.Id)).Order()];
        if (seen.Length > LateCommits)
        {
            After = Math.Max(After, seen[^(LateCommits + 1)]);
            seen = seen[^LateCommits..];
        }

        _seen = seen;
        return 0;
    }

    /// <summary>One read's outcome.</summary>
    /// <param name="Live">The lines to tell every zone of their rooms now, oldest first.</param>
    /// <param name="Held">The lines that will not be told to their rooms — too old, or over a bound: for their writers' zones alone.</param>
    /// <param name="Skipped">Lines this read skipped over: read by nobody.</param>
    public sealed record Turn(IReadOnlyList<XocDiaChatLine> Live, IReadOnlyList<XocDiaChatLine> Held, long Skipped);

    /// <summary>A room's lines that wait, its last second's tellings, and when each of its writers was last told.</summary>
    private sealed class Room
    {
        private const long NeverTold = -1;

        // When each line of the last second was told, oldest first.
        private readonly Queue<DateTimeOffset> _toldAt = new();

        // When each writer was last told a line: a count of tellings, not a time. And the order they were told in, to forget
        // the oldest: an entry whose count is no longer the writer's is one it was told again since.
        private readonly Dictionary<long, long> _lastTold = [];
        private readonly Queue<(long Writer, long Telling)> _tellings = new();
        private long _telling;

        // The lines read and not told yet, by number.
        private XocDiaChatLine[] _waiting = [];

        public void Clear() => _waiting = [];

        public void Take(IEnumerable<XocDiaChatLine> fresh, DateTimeOffset seenAt, DateTimeOffset now, List<XocDiaChatLine> live, List<XocDiaChatLine> held)
        {
            // By writer, each writer's lines oldest first. A line older than it may wait is handed back.
            var waiting = new Dictionary<long, List<XocDiaChatLine>>();
            foreach (var line in _waiting.Concat(fresh).OrderBy(line => line.Id))
            {
                if (seenAt - line.WrittenAt > Wait)
                {
                    held.Add(line);
                    continue;
                }

                if (!waiting.TryGetValue(line.PlayerId, out var theirs))
                {
                    waiting.Add(line.PlayerId, theirs = []);
                }

                theirs.Add(line);
            }

            // The lines told within the last second count against this one. A clock set back forgets them: counted, lines
            // told "in the future" would silence the room until the clock caught up.
            while (_toldAt.TryPeek(out var at) && (now - at >= Second || at > now))
            {
                _toldAt.Dequeue();
            }

            for (var free = LinesPerSecond - _toldAt.Count; free > 0 && waiting.Count > 0; free--)
            {
                // The writer told longest ago — never, first — and of two told as long ago, the one whose line is older.
                var next = waiting.MinBy(writer => (LastTold(writer.Key), writer.Value[0].Id));
                live.Add(next.Value[0]);
                _toldAt.Enqueue(now);
                Told(next.Key);
                Leave(waiting, next.Key, next.Value, 0);
            }

            // Of what still waits: a writer's oldest lines over its bound leave.
            foreach (var theirs in waiting.Values)
            {
                if (theirs.Count > WaitingPerWriter)
                {
                    held.AddRange(theirs[..^WaitingPerWriter]);
                    theirs.RemoveRange(0, theirs.Count - WaitingPerWriter);
                }
            }

            // And over the room's bound: the lines last in that same order leave, each writer's newest first.
            for (var over = waiting.Values.Sum(lines => lines.Count) - WaitingInRoom; over > 0; over--)
            {
                var last = waiting.MaxBy(writer => (LastTold(writer.Key), writer.Value[^1].Id));
                held.Add(last.Value[^1]);
                Leave(waiting, last.Key, last.Value, last.Value.Count - 1);
            }

            _waiting = [.. waiting.Values.SelectMany(lines => lines).OrderBy(line => line.Id)];
        }

        private long LastTold(long writer) => _lastTold.TryGetValue(writer, out var telling) ? telling : NeverTold;

        /// <summary>The writer was told a line now; the writers told longest ago are forgotten first.</summary>
        private void Told(long writer)
        {
            _lastTold[writer] = ++_telling;
            _tellings.Enqueue((writer, _telling));
            while (_lastTold.Count > WritersRemembered || _tellings.Count > 2 * WritersRemembered)
            {
                var (forgotten, telling) = _tellings.Dequeue();
                if (_lastTold.TryGetValue(forgotten, out var last) && last == telling)
                {
                    _lastTold.Remove(forgotten);
                }
            }
        }

        /// <summary>A writer's line leaves the lines that wait — and the writer with it, once it has none.</summary>
        private static void Leave(Dictionary<long, List<XocDiaChatLine>> waiting, long writer, List<XocDiaChatLine> theirs, int line)
        {
            theirs.RemoveAt(line);
            if (theirs.Count == 0)
            {
                waiting.Remove(writer);
            }
        }
    }
}
