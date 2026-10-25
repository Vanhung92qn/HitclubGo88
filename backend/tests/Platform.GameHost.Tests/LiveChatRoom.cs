using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// A chat that is written to and read as the narrator reads it — the lines it has not seen, a turn told at once — on one
/// clock the test moves: the database's, which stamps the lines and the reads, and this host's. It keeps the books a
/// policy is judged by: which lines were told to the room, which were handed back to their writers, how late, and that
/// no line is ever both, or either twice.
/// </summary>
internal sealed class ChatRoom
{
    /// <summary>
    /// From one read to the next: the narrator reads with the round, every 250 ms, and a read takes a moment — 252 ms, as
    /// the review counted. Four reads span a little more than a second: once the cap is reached, the places of a second
    /// free at every fourth read.
    /// </summary>
    public static readonly TimeSpan ReadEvery = TimeSpan.FromMilliseconds(252);

    private readonly FakeTimeProvider _time = new(DateTimeOffset.UnixEpoch);
    private readonly ScriptedChat _chat;
    private readonly LiveChat _live;
    private readonly Dictionary<long, (long Writer, DateTimeOffset At)> _written = [];
    private readonly Dictionary<long, int> _toldTo = [];
    private IReadOnlyList<ChatLineRecord> _shown = [];

    public ChatRoom()
    {
        _chat = new ScriptedChat { Clock = _time };
        _live = new LiveChat(_time);
    }

    /// <summary>The lines told live, in the order told.</summary>
    public List<long> Order { get; } = [];

    /// <summary>The lines told live, each with how long after it was written.</summary>
    public Dictionary<long, TimeSpan> ToldLive { get; } = [];

    /// <summary>The lines handed back to their writers: never told live.</summary>
    public HashSet<long> HandedBack { get; } = [];

    /// <summary>Lines read so far, and lines skipped unread.</summary>
    public int Read { get; private set; }

    public int Skipped { get; private set; }

    /// <summary>The most lines that waited after any read.</summary>
    public int MostWaiting { get; private set; }

    /// <summary>The most ids any read was asked to leave out: how much the narrator remembers of what it read.</summary>
    public int MostSeen => _chat.MostSeen;

    /// <summary>The longest any line told live had waited since it was written.</summary>
    public TimeSpan WorstDelay => ToldLive.Count == 0 ? TimeSpan.Zero : ToldLive.Values.Max();

    /// <summary>How many lines of <paramref name="writer"/> were told live.</summary>
    public int ToldTo(long writer) => _toldTo.GetValueOrDefault(writer);

    /// <summary>A line of <paramref name="playerId"/>, written now: its id.</summary>
    public long Write(long playerId)
    {
        var id = _chat.Write($"p{playerId}", "a line", playerId);
        _written[id] = (playerId, _time.GetUtcNow());
        return id;
    }

    /// <summary>An id for a line written later than lines after it (<see cref="WriteLate"/>).</summary>
    public long Reserve() => _chat.Reserve();

    public void WriteLate(long id, long playerId)
    {
        _chat.WriteLate(id, $"p{playerId}", "a line", playerId);
        _written[id] = (playerId, _time.GetUtcNow());
    }

    /// <summary>Time passes, and nothing is read.</summary>
    public void Pass(TimeSpan time) => _time.Advance(time);

    /// <summary>The next read, <see cref="ReadEvery"/> after the last unless <paramref name="after"/> says otherwise.</summary>
    public async Task<LiveChat.Turn> ReadAsync(TimeSpan? after = null)
    {
        _time.Advance(after ?? ReadEvery);
        var reading = _live.Reading;
        var read = await _chat.ReadUnseenAsync(reading.After, reading.Seen, LiveChat.ReadBound, reading.Newest, TestContext.Current.CancellationToken);
        var turn = _live.Next(_shown, read);
        _live.Told(turn);
        _shown = turn.History;
        Read += read.Lines.Count;
        Skipped += turn.Skipped;
        MostWaiting = Math.Max(MostWaiting, turn.Waiting.Length);
        foreach (var line in turn.Live)
        {
            var (writer, at) = _written[line.Id];
            Assert.True(ToldLive.TryAdd(line.Id, _time.GetUtcNow() - at), $"Line {line.Id} was told twice.");
            Assert.DoesNotContain(line.Id, HandedBack);
            Order.Add(line.Id);
            _toldTo[writer] = _toldTo.GetValueOrDefault(writer) + 1;
        }

        foreach (var line in turn.Held)
        {
            Assert.True(HandedBack.Add(line.Id), $"Line {line.Id} was handed back twice.");
            Assert.False(ToldLive.ContainsKey(line.Id), $"Line {line.Id} was told, and then handed back.");
        }

        return turn;
    }

    /// <summary>Reads on, nothing more written, until every line was told or is too old to be.</summary>
    public async Task DrainAsync()
    {
        for (var waited = TimeSpan.Zero; waited <= LiveChat.Wait; waited += ReadEvery)
        {
            await ReadAsync();
        }

        Assert.Equal(0, _live.Waiting);
    }
}
