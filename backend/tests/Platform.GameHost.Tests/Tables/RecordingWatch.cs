using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The line of ONE binding as a test's socket: every frame the table told it, decoded, with the binding each frame named.
/// Both encodings of every frame must say the same thing — a frame that differs between its codecs fails where it is told.
/// </summary>
/// <remarks>
/// As strict as <see cref="ISeatWatch"/>'s own words (seam 3), where a test needs it:
/// <list type="bullet">
/// <item>it holds <see cref="Capacity"/> frames at most while its socket does not read (<see cref="Stalled"/>); the frame
/// that does not fit is NOT taken, and the watch is dead from then on — a seat that fell behind closes its own socket;</item>
/// <item>a frame told in the quiet after a snapshot is HELD until the quiet is over, the sealing frame as any other
/// (<see cref="Read"/> is what the socket has been sent by now, on the clock the watch was given);</item>
/// <item>once dead — cancelled, sealed, behind, or its socket gone (<see cref="Refuses"/>) — it takes NOTHING, the
/// sealing frame included, and <see cref="SinceLastPing"/> answers <see cref="TimeSpan.MaxValue"/>;</item>
/// <item><see cref="SinceLastPing"/> MOVES WITH THE CLOCK: a live page pings every five seconds, a silent one never
/// again — a test that lets thirty seconds pass between a "ready" and a start asks the table about a seat that really
/// was silent for thirty seconds.</item>
/// </list>
/// Still more forgiving than a gateway may be: it takes the sealing frame of a watch that is FULL (the seam does not
/// say what a full watch does with its seal: step P6.3a), and it checks no recipient.
/// </remarks>
/// <param name="time">The clock its quiet is measured on. Without one nothing is held.</param>
internal sealed class RecordingWatch(TimeProvider? time = null) : ISeatWatch
{
    private readonly List<JsonNode> _frames = [];
    private readonly List<byte[]> _bytes = [];
    private readonly List<byte[]> _jsonBytes = [];
    private readonly List<RoomBinding> _named = [];
    private readonly List<long> _dueAt = [];
    private readonly Lock _alive = new();
    private readonly Queue<TimeSpan> _answers = new();
    private long _quietUntil;
    private int _stalledFrom = -1;
    private long _openedAt = time?.GetTimestamp() ?? 0;
    private long? _silentFrom;
    private TimeSpan _silence;

    /// <summary>The frames the watch TOOK, in order (the sealing frame last, when there is one): told, whether sent yet or not.</summary>
    public IReadOnlyList<JsonNode> Frames => _frames;

    /// <summary>The MessagePack bytes of each frame, in order.</summary>
    public IReadOnlyList<byte[]> Bytes => _bytes;

    /// <summary>The JSON bytes of each frame, in order.</summary>
    public IReadOnlyList<byte[]> JsonBytes => _jsonBytes;

    /// <summary>The binding each frame was told for: every one must be the binding this watch was joined with.</summary>
    public IReadOnlyList<RoomBinding> Named => _named;

    /// <summary>The quiet of each snapshot told through <see cref="TellSnapshot"/>, with the index of its frame.</summary>
    public List<(int Frame, TimeSpan Quiet)> Snapshots { get; } = [];

    /// <summary>The frames the socket has been SENT by now: taken, not held by a quiet, and read by a socket that is not stalled.</summary>
    public IReadOnlyList<JsonNode> Read => [.. _frames.Where((_, index) => !IsWaiting(index))];

    /// <summary>How many frames the watch holds for its socket now.</summary>
    public int Waiting => Enumerable.Range(0, _frames.Count).Count(IsWaiting);

    /// <summary>The most frames the watch holds: the contract's 64.</summary>
    public int Capacity { get; set; } = 64;

    /// <summary>The socket does not read from now: what is told waits in the watch.</summary>
    public bool Stalled
    {
        get => _stalledFrom >= 0;
        set => _stalledFrom = value ? (_stalledFrom >= 0 ? _stalledFrom : _frames.Count) : -1;
    }

    /// <summary>The socket is gone from now: the watch is dead and takes no frame.</summary>
    public bool Refuses { get; set; }

    /// <summary>
    /// From now on <see cref="Tell"/> THROWS this: a watch that breaks its seam ("never throws"). Nothing a table's own
    /// code does can end its loop; this can, and a test of what the host does then needs it.
    /// </summary>
    public Exception? Throws { get; set; }

    /// <summary>The watch refused a frame because it held <see cref="Capacity"/> already: it closed its own socket.</summary>
    public bool Behind { get; private set; }

    public bool Sealed { get; private set; }

    public bool Cancelled { get; private set; }

    /// <summary>How often a live page pings (probe S2: every 5.02-5.05 s).</summary>
    public static readonly TimeSpan PingEvery = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The socket's last ping arrived this long ago AND NONE COMES AFTER IT: the page is silent from this line (a hidden
    /// tab), and its silence grows as the clock moves. <see cref="Resume"/> makes it a live page again.
    /// </summary>
    public TimeSpan LastPingAgo
    {
        get
        {
            lock (_alive)
            {
                return Ago();
            }
        }

        set
        {
            lock (_alive)
            {
                _silence = value;
                _silentFrom = time?.GetTimestamp() ?? 0;
            }
        }
    }

    /// <summary>The page stops pinging NOW (its tab is hidden): its last ping stays where it was.</summary>
    public void Hide()
    {
        lock (_alive)
        {
            _silence = Ago();
            _silentFrom = time?.GetTimestamp() ?? 0;
        }
    }

    /// <summary>The page pings again, from now: a live page.</summary>
    public void Resume()
    {
        lock (_alive)
        {
            _silentFrom = null;
            _openedAt = time?.GetTimestamp() ?? 0;
        }
    }

    /// <summary>
    /// The next reads of <see cref="SinceLastPing"/> answer these, one each, whatever the clock says: a value another
    /// thread writes may differ between two reads of one turn.
    /// </summary>
    public void ThenAnswers(params TimeSpan[] answers)
    {
        lock (_alive)
        {
            foreach (var answer in answers)
            {
                _answers.Enqueue(answer);
            }
        }
    }

    /// <summary>How many times <see cref="SinceLastPing"/> was read.</summary>
    public int PingReads { get; private set; }

    /// <summary>
    /// As the seam words it, on the watch's clock: a LIVE page (the default) pinged within the last
    /// <see cref="PingEvery"/> — it pings every five seconds from its socket's opening, as the clock moves; a page that
    /// fell silent pings no more; a dead watch answers <see cref="TimeSpan.MaxValue"/>.
    /// </summary>
    public TimeSpan SinceLastPing
    {
        get
        {
            lock (_alive)
            {
                PingReads++;
                if (Dead)
                {
                    return TimeSpan.MaxValue;
                }

                return _answers.TryDequeue(out var scripted) ? scripted : Ago();
            }
        }
    }

    private TimeSpan Ago()
    {
        if (_silentFrom is { } from)
        {
            return time is null ? _silence : _silence + time.GetElapsedTime(from);
        }

        return time is null ? TimeSpan.Zero : new TimeSpan(time.GetElapsedTime(_openedAt).Ticks % PingEvery.Ticks);
    }

    private bool Dead => Refuses || Behind || Sealed || Cancelled;

    public bool Tell(RoomBinding to, WireFrame frame)
    {
        if (Throws is { } broken)
        {
            throw broken;
        }

        if (!Takes())
        {
            return false;
        }

        Record(to, frame);
        return true;
    }

    public bool TellSnapshot(RoomBinding to, WireFrame snapshot, TimeSpan quiet)
    {
        if (!Takes())
        {
            return false;
        }

        // The snapshot goes at once; what is told after it waits out the quiet.
        Snapshots.Add((_frames.Count, quiet));
        Record(to, snapshot, held: false);
        if (time is not null)
        {
            _quietUntil = time.GetTimestamp() + (long)(quiet.TotalSeconds * time.TimestampFrequency);
        }

        return true;
    }

    public void Seal(RoomBinding to, WireFrame last)
    {
        if (!Dead)
        {
            Record(to, last);
        }

        Sealed = true;
    }

    public void Cancel() => Cancelled = true;

    /// <summary>The bodies of the frames told that carry <paramref name="command"/>, in order.</summary>
    public IReadOnlyList<JsonObject> Of(long command) =>
        [.. _frames.Select(frame => frame[1] as JsonObject).Where(body => body is not null && FrameValues.TryInteger(body["cmd"], out var cmd) && cmd == command)!];

    /// <summary>The command of each extension frame told, and the type of each other frame as a negative number: the order of what a socket read.</summary>
    public IReadOnlyList<long> Commands =>
        [.. _frames.Select(frame => frame[1] is JsonObject body && FrameValues.TryInteger(body["cmd"], out var cmd) ? cmd : -(long)frame[0]!)];

    private bool Takes()
    {
        if (Dead)
        {
            return false;
        }

        if (Waiting >= Capacity)
        {
            Behind = true;
            return false;
        }

        return true;
    }

    private bool IsWaiting(int index) =>
        (_stalledFrom >= 0 && index >= _stalledFrom) || (time is not null && _dueAt[index] > time.GetTimestamp());

    private void Record(RoomBinding to, WireFrame frame, bool held = true)
    {
        var fromMessagePack = WireCodec.DecodeMessagePack(frame.MessagePack, maxNodes: 4_096)!;
        var fromJson = WireCodec.DecodeJson(frame.Json, maxNodes: 4_096)!;
        Assert.True(JsonNode.DeepEquals(fromMessagePack, fromJson), "A frame says two things in its two codecs.");
        Assert.Equal(frame.Type, (long)fromMessagePack[0]!);
        _frames.Add(fromMessagePack);
        _bytes.Add(frame.MessagePack);
        _jsonBytes.Add(frame.Json);
        _named.Add(to);
        _dueAt.Add(held ? _quietUntil : 0);
    }
}

/// <summary>
/// The watch of one of the platform's bots, as a test seats one (<see cref="IMachineWatch"/>): the table takes the seat for a
/// machine's; every frame goes to <paramref name="inner"/>, which the test reads as it reads a page's.
/// </summary>
internal sealed class RecordingMachineWatch(RecordingWatch inner, long playerId) : IMachineWatch
{
    private readonly List<IReadOnlyList<(int Seat, JsonNode Frame)>> _truths = [];

    // How many frames the machine had been told when each truth was shown.
    private readonly List<int> _firstFrameAtTruth = [];

    public long PlayerId => playerId;

    public TimeSpan SinceLastPing => inner.SinceLastPing;

    /// <summary>Every <see cref="SeeTruth"/> the table pushed, in order: each a list of (seat, that seat's view) as the machine read it (part F).</summary>
    public IReadOnlyList<IReadOnlyList<(int Seat, JsonNode Frame)>> Truths => _truths;

    public bool Tell(RoomBinding to, WireFrame frame) => inner.Tell(to, frame);

    public bool TellSnapshot(RoomBinding to, WireFrame snapshot, TimeSpan quiet) => inner.TellSnapshot(to, snapshot, quiet);

    public void Seal(RoomBinding to, WireFrame last) => inner.Seal(to, last);

    public void Cancel() => inner.Cancel();

    /// <summary>Whether the table told the machine, with its last truth, that the round is one to give away.</summary>
    public bool Gives { get; private set; }

    /// <summary>How many truths the machine was shown before it was told a frame of <paramref name="command"/>.</summary>
    public int TruthsBefore(long command) =>
        _firstFrameAtTruth.Where((frames, _) => inner.Commands.Take(frames).All(told => told != command)).Count();

    public void SeeTruth(RoomBinding to, ImmutableArray<SeatView> views, bool give)
    {
        Gives = give;
        _firstFrameAtTruth.Add(inner.Frames.Count);
        // Both codecs of every view must say the same thing, as a told frame must (the machine reads the MessagePack).
        var seen = new List<(int Seat, JsonNode Frame)>(views.Length);
        foreach (var view in views)
        {
            var fromMessagePack = WireCodec.DecodeMessagePack(view.Frame.MessagePack, maxNodes: 4_096)!;
            var fromJson = WireCodec.DecodeJson(view.Frame.Json, maxNodes: 4_096)!;
            Assert.True(JsonNode.DeepEquals(fromMessagePack, fromJson), "A view of the truth says two things in its two codecs.");
            seen.Add((view.Seat, fromMessagePack));
        }

        _truths.Add(seen);
    }

    /// <summary>Every <see cref="SeeRound"/> the table told, in order, each with how many frames the machine had been told before it.</summary>
    public IReadOnlyList<(TableRoundSeen Seen, int Frames)> Rounds => _rounds;

    private readonly List<(TableRoundSeen Seen, int Frames)> _rounds = [];

    public void SeeRound(RoomBinding to, TableRoundSeen seen) => _rounds.Add((seen, inner.Frames.Count));
}
