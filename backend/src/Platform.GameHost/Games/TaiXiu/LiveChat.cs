using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// Which chat lines Tài Xỉu's narrator tells live (1011), read by read. A line is one frame for every zone watching, so no
/// more than <see cref="TaiXiuNarrator.ChatLinesPerSecond"/> are told in any one second, for the whole game (review P5.6,
/// N-1). A line over that is not dropped: it WAITS — for as long as it is young (<see cref="Wait"/>), not for as long as
/// few lines were written after it — and the places of each second are shared among the WRITERS who wait, not handed to
/// the lines in the order they came.
/// </summary>
/// <remarks>
/// <para>
/// Two policies came before this one, and each could be captured by accounts that stay inside their own budgets
/// (TaiXiuClassicCommands.Chat: a line every 3 s). "The newest four of each read": a dozen accounts writing just before each read
/// (round 2, NR-1). "The oldest waiting line first, while it is among the newest fifteen": fifteen accounts writing in
/// unison every 3 s — a volley IS the newest fifteen, so every line that waited was dropped at the next read, and the
/// volley's own lines, older than anything written after them, took the places of the three seconds that followed. Of
/// everybody else's lines 0.8 % were told (the narrator's second batch, N2R-1). That policy got two things wrong, and
/// neither alone is the cure:
/// </para>
/// <list type="bullet">
/// <item>A line stopped waiting because fifteen NEWER lines existed — something fifteen writers do at will. A line now waits
/// by its age on the database's clock, and the narrator reads every line written, not the newest of them
/// (<see cref="Cursor"/>): a volley hides nothing.</item>
/// <item>The places went to the oldest LINE, whoever wrote it — and a volley's lines are all older than the next honest one.
/// A free place now goes to the WRITER told longest ago, for its oldest waiting line: fifteen accounts in a volley take
/// fifteen turns of a lap every other writer is also in, and a player who speaks less often than a lap lasts is told at
/// once, every time.</item>
/// </list>
/// <para>
/// What is left to an attacker is its share as so many writers: N accounts and W other writers who always have a line
/// waiting are told one line each per lap of (N + W) / 4 seconds. No moment to write at, and no number of lines an account
/// writes, wins more.
/// </para>
/// <para>
/// A line that waited past <see cref="Wait"/>, or that the bounds push out (<see cref="WaitingPerWriter"/>,
/// <see cref="WaitingInAll"/>), is handed back (<see cref="Turn.Held"/>): counted, and told to its own writer's zones
/// alone — the client shows a player nothing of its own line until it comes back (round 2, NR-2). It is never told live
/// after that, and never twice.
/// </para>
/// <para>The narrator's loop only. Nothing is spent by <see cref="Next"/>: a turn counts once it was told (<see cref="Told"/>).</para>
/// </remarks>
internal sealed class LiveChat(TimeProvider time)
{
    /// <summary>
    /// How long after it was written a line may still be told live, on the database's clock (its stamp against the
    /// clock of the read that judges it). The box of fifteen lines turns over in 3.75 s at the cap: a line told five
    /// seconds late still stands among lines of its own moment; later it would answer a conversation that has scrolled
    /// away. It is also the longest a told line is late: a line is told at a read that finds it no older than this.
    /// </summary>
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Lines one read takes. Four reads a second are 256 lines a second, sixty-four times what may be told: at a line
    /// every 3 s an account, that is 768 accounts writing without a pause; and a single volley of both tokens of 640
    /// accounts is read whole while its lines are young (the 20 reads of <see cref="Wait"/>). Beyond it the narrator
    /// falls behind its reading — and skips ahead, counted, once it could no longer catch up (<see cref="SkipBeyond"/>).
    /// </summary>
    public const int ReadBound = 64;

    /// <summary>
    /// With more lines unread than the reads of <see cref="Wait"/> can take (20 reads, 250 ms apart), the oldest of them
    /// would be read too old to be told: the next read takes the NEWEST <see cref="ReadBound"/> and the rest is skipped —
    /// read by nobody, counted (<c>taixiu.chat.unread</c>). Never silently, and only under a flood of more than 256
    /// lines a second that lasts.
    /// </summary>
    public const int SkipBeyond = ReadBound * 20;

    /// <summary>
    /// Lines of ONE writer that wait: its budget on a host is two at once and one every 3 s — three within
    /// <see cref="Wait"/>. A writer over it — two hosts' budgets, in a colour switch — has its oldest waiting line handed
    /// back for each line more.
    /// </summary>
    public const int WaitingPerWriter = 4;

    /// <summary>
    /// Lines that wait in all. No more than 4 a second for <see cref="Wait"/> — some twenty — can be told of them before
    /// they are too old: with more than this waiting, the lines last in the order of telling are handed back at once,
    /// which changes nothing of who is told. What it bounds is this host's memory and each read's work, whoever writes.
    /// </summary>
    public const int WaitingInAll = 256;

    /// <summary>
    /// Ids the narrator keeps looking under: a line becomes visible when its INSERT commits, not in the order of the ids,
    /// so one may appear below lines already read — as many below as statements can be in flight at once. Two hosts'
    /// pools are 82 connections (docs/THIET-KE-P5.md §4.12); a line that commits after more than this many newer lines
    /// were read is read by nobody.
    /// </summary>
    public const int LateCommits = 128;

    /// <summary>
    /// Writers whose last telling is remembered. One forgotten counts as never told — first in line, which is also what
    /// the writer told longest ago is: forgetting the oldest costs nobody a place.
    /// </summary>
    public const int WritersRemembered = 4_096;

    private const long NeverTold = -1;

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    // When each line of the last second was told, oldest first.
    private readonly Queue<DateTimeOffset> _toldAt = new();

    // The lines read and not told yet, by id.
    private ChatLineRecord[] _waiting = [];

    // When each writer was last told a line of its own: a count of tellings, not a time. And the order they were told
    // in, to forget the oldest: an entry whose count is no longer the writer's is one it was told again since.
    private readonly Dictionary<long, long> _lastTold = [];
    private readonly Queue<(long Writer, long Telling)> _tellings = new();
    private long _telling;

    // What the next read asks for (Cursor).
    private Cursor _reading = new(0, [], false);

    /// <summary>Lines waiting to be told.</summary>
    public int Waiting => _waiting.Length;

    /// <summary>What the next read of the chat asks the store for (ITaiXiuChat.ReadUnseenAsync).</summary>
    public Cursor Reading => _reading;

    /// <summary>
    /// The chat's first read (its newest lines): the history a snapshot carries from now on, told to nobody — this host
    /// cannot know what the one before it told — and where reading goes on from.
    /// </summary>
    public void Begin(ChatRead newest)
    {
        ArgumentNullException.ThrowIfNull(newest);
        _waiting = [];
        // A full read: nothing below its oldest line is looked for. A chat with fewer lines is known whole.
        _reading = new Cursor(
            newest.Lines.Count >= TaiXiuNarrator.ChatLength ? newest.Lines[0].Id - 1 : 0, [.. newest.Lines.Select(line => line.Id)], false);
    }

    /// <summary>
    /// What one read of the chat makes of the lines: <paramref name="read"/> are lines not read before
    /// (<see cref="Reading"/>), oldest first; <paramref name="shown"/> is the history a snapshot carries so far — the
    /// lines told, in the order told.
    /// </summary>
    public Turn Next(IReadOnlyList<ChatLineRecord> shown, ChatRead read)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(read);
        var held = new List<ChatLineRecord>();

        // By writer, each writer's lines oldest first. A line older than it may wait is handed back.
        var waiting = new Dictionary<long, List<ChatLineRecord>>();
        foreach (var line in _waiting.Concat(read.Lines).OrderBy(line => line.Id))
        {
            if (read.SeenAt - line.WrittenAt > Wait)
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
        // told "in the future" would silence the chat until the clock caught up.
        var now = time.GetUtcNow();
        var recent = _toldAt.Count(at => at <= now && now - at < Second);
        var told = new Dictionary<long, long>();
        var telling = _telling;
        var live = new List<ChatLineRecord>();
        for (var free = TaiXiuNarrator.ChatLinesPerSecond - recent; free > 0 && waiting.Count > 0; free--)
        {
            // The writer told longest ago — never, first — and of two told as long ago, the one whose line is older.
            var next = waiting.MinBy(writer => (LastTold(writer.Key, told), writer.Value[0].Id));
            live.Add(next.Value[0]);
            told[next.Key] = ++telling;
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

        // And over the bound in all: the lines last in that same order leave, each writer's newest first.
        for (var over = waiting.Values.Sum(lines => lines.Count) - WaitingInAll; over > 0; over--)
        {
            var last = waiting.MaxBy(writer => (LastTold(writer.Key, told), writer.Value[^1].Id));
            held.Add(last.Value[^1]);
            Leave(waiting, last.Key, last.Value, last.Value.Count - 1);
        }

        live.Sort((one, other) => one.Id.CompareTo(other.Id));
        held.Sort((one, other) => one.Id.CompareTo(other.Id));
        return new Turn(
            live.Count == 0 ? shown : [.. shown.Concat(live).TakeLast(TaiXiuNarrator.ChatLength)],
            [.. live],
            [.. held],
            [.. waiting.Values.SelectMany(lines => lines).OrderBy(line => line.Id)],
            now,
            told,
            After(read),
            _reading.Newest ? read.Behind : 0);
    }

    /// <summary>The narrator told <paramref name="turn"/>: its lines count against their second, their writers were told, and reading goes on after it.</summary>
    public void Told(Turn turn)
    {
        ArgumentNullException.ThrowIfNull(turn);
        _waiting = turn.Waiting;
        _reading = turn.Reading;
        var now = time.GetUtcNow();
        while (_toldAt.TryPeek(out var at) && (now - at >= Second || at > now))
        {
            _toldAt.Dequeue();
        }

        for (var line = 0; line < turn.Live.Length; line++)
        {
            _toldAt.Enqueue(turn.At);
        }

        foreach (var (writer, telling) in turn.Writers.OrderBy(told => told.Value))
        {
            _lastTold[writer] = telling;
            _tellings.Enqueue((writer, telling));
            _telling = telling;
        }

        // The writers told longest ago are forgotten first; an entry a later telling replaced is only cleared away.
        while (_lastTold.Count > WritersRemembered || _tellings.Count > 2 * WritersRemembered)
        {
            var (writer, telling) = _tellings.Dequeue();
            if (_lastTold.TryGetValue(writer, out var last) && last == telling)
            {
                _lastTold.Remove(writer);
            }
        }
    }

    /// <summary>
    /// Where the read after <paramref name="read"/> goes on. Every id read is remembered while it is among the newest
    /// <see cref="LateCommits"/> read, and nothing is looked for below the oldest remembered. A read that skipped ahead
    /// looks for nothing below what it took; one that left more behind than can be caught up makes the next skip ahead.
    /// </summary>
    private Cursor After(ChatRead read)
    {
        var after = _reading.After;
        long[] seen = read.Lines.Count == 0 ? _reading.Seen : [.. _reading.Seen.Concat(read.Lines.Select(line => line.Id)).Order()];
        if (_reading.Newest && read.Lines.Count > 0)
        {
            after = Math.Max(after, read.Lines[0].Id - 1);
            seen = [.. seen.Where(id => id > after)];
        }

        if (seen.Length > LateCommits)
        {
            after = Math.Max(after, seen[^(LateCommits + 1)]);
            seen = seen[^LateCommits..];
        }

        return new Cursor(after, seen, !_reading.Newest && read.Behind > SkipBeyond);
    }

    private long LastTold(long writer, Dictionary<long, long> inThisTurn) =>
        inThisTurn.TryGetValue(writer, out var telling) || _lastTold.TryGetValue(writer, out telling) ? telling : NeverTold;

    /// <summary>A writer's line leaves the lines that wait — and the writer with it, once it has none.</summary>
    private static void Leave(Dictionary<long, List<ChatLineRecord>> waiting, long writer, List<ChatLineRecord> theirs, int line)
    {
        theirs.RemoveAt(line);
        if (theirs.Count == 0)
        {
            waiting.Remove(writer);
        }
    }

    /// <summary>What a read asks the store for.</summary>
    /// <param name="After">Nothing is looked for at or below this id.</param>
    /// <param name="Seen">The ids above it already read, ascending.</param>
    /// <param name="Newest">Whether the read takes the newest lines unread, not the oldest: the narrator skips ahead.</param>
    public sealed record Cursor(long After, long[] Seen, bool Newest);

    /// <summary>One read's outcome.</summary>
    /// <param name="History">The newest lines TOLD, in the order told: what a snapshot carries (<c>cH</c>). Never a line that still waits.</param>
    /// <param name="Live">The lines to tell every zone now, oldest first.</param>
    /// <param name="Held">The lines that will not be told live — too old, or over a bound: for their writers' zones alone.</param>
    /// <param name="Waiting">The lines still waiting their turn after this one, by id.</param>
    /// <param name="At">When the turn was taken: the second its live lines count against.</param>
    /// <param name="Writers">The writers told in this turn, each with the count of its telling.</param>
    /// <param name="Reading">Where the next read goes on.</param>
    /// <param name="Skipped">Lines this read skipped over: read by nobody.</param>
    public sealed record Turn(
        IReadOnlyList<ChatLineRecord> History,
        ChatLineRecord[] Live,
        ChatLineRecord[] Held,
        ChatLineRecord[] Waiting,
        DateTimeOffset At,
        Dictionary<long, long> Writers,
        Cursor Reading,
        int Skipped);
}
