using System.Text.Json.Nodes;
using Platform.Infrastructure.Bots;

namespace Platform.GameHost.Games.Bots;

/// <summary>Reads a line of a room back from the JSON it was kept as; false when the JSON is not one (an older shape, a broken row).</summary>
internal delegate bool ChatBodyReader<T>(JsonNode body, out T line);

/// <summary>
/// One chat room's last lines as this host told them (docs/THIET-KE-QUAN-LY-BOT.md §7.2): what a joining player is given, and — with
/// the bot settings in the database — what the room keeps across a deploy (<see cref="BotChatTails"/>). Each line carries its origin
/// (<see cref="BotChatTails.NextOrigin"/>) and the moment it was said, so a line written twice is kept once and a line read back
/// (<see cref="ReadBackAsync"/>) takes its place among the lines by its own time, never by the moment it came back. The room is
/// tracked by the tails from its making. Thread-safe.
/// </summary>
internal sealed class KeptChat<T>
{
    private readonly BotChatTails _tails;
    private readonly TimeProvider _time;
    private readonly Func<T, JsonNode> _write;
    private readonly ChatBodyReader<T> _read;
    private readonly Lock _gate = new();

    // Oldest first, at most Most.
    private readonly List<Kept> _lines = [];

    /// <param name="gameId">The game the room is of.</param>
    /// <param name="room">The room's key among the game's: "" for a game of one room.</param>
    /// <param name="most">The most lines the room keeps: at least what a joiner may be given.</param>
    /// <param name="write">A line as the JSON it is kept as.</param>
    /// <param name="read">A line read back from that JSON.</param>
    public KeptChat(BotChatTails tails, TimeProvider time, short gameId, string room, int most, Func<T, JsonNode> write, ChatBodyReader<T> read)
    {
        ArgumentNullException.ThrowIfNull(tails);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(most);
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(read);
        _tails = tails;
        _time = time;
        GameId = gameId;
        Room = room;
        Most = most;
        _write = write;
        _read = read;
        tails.Track(gameId, room, Tail);
    }

    public short GameId { get; }

    public string Room { get; }

    /// <summary>The most lines the room keeps.</summary>
    public int Most { get; }

    /// <summary>A line said now: kept under a new origin of this host.</summary>
    public void Say(T line) => Say(_tails.NextOrigin(), line);

    /// <summary>
    /// A line said now under <paramref name="origin"/>: one every host names alike (a player's line read from the database) is kept
    /// once when the hosts' rows merge.
    /// </summary>
    public void Say(string origin, T line)
    {
        ArgumentNullException.ThrowIfNull(origin);
        var kept = new Kept(origin, _time.GetUtcNow(), line, _write(line));
        lock (_gate)
        {
            _lines.Add(kept);
            if (_lines.Count > Most)
            {
                _lines.RemoveRange(0, _lines.Count - Most);
            }
        }
    }

    /// <summary>The room's last <paramref name="count"/> lines, oldest first; none for a count of 0 or less.</summary>
    public IReadOnlyList<T> Last(int count) => [.. LastSaid(count).Select(said => said.Line)];

    /// <summary><see cref="Last"/>, each line with the moment it was said.</summary>
    public IReadOnlyList<(DateTimeOffset At, T Line)> LastSaid(int count)
    {
        if (count <= 0)
        {
            return [];
        }

        lock (_gate)
        {
            var from = Math.Max(0, _lines.Count - count);
            return [.. _lines.Skip(from).Select(kept => (kept.At, kept.Line))];
        }
    }

    /// <summary>The room's lines as the tails keep them, oldest first.</summary>
    public IReadOnlyList<ChatTailLine> Tail()
    {
        lock (_gate)
        {
            return [.. _lines.Select(kept => new ChatTailLine(kept.Origin, kept.At, kept.Body))];
        }
    }

    /// <summary>
    /// The room's kept lines read back (the last hour, <see cref="BotChatTails.ReadBackAsync"/>) and put in their places by their own
    /// time — before what the room said since, as a rule — each once, the newest <see cref="Most"/> kept. Never throws for a read that
    /// failed: the room starts empty. The number of lines put back.
    /// </summary>
    public async Task<int> ReadBackAsync(CancellationToken cancellationToken)
    {
        var lines = await _tails.ReadBackAsync(GameId, Room, cancellationToken).ConfigureAwait(false);
        return Restore(lines);
    }

    /// <summary>Puts <paramref name="kept"/> back among the room's lines (<see cref="ReadBackAsync"/>); a line that does not read is left out.</summary>
    public int Restore(IReadOnlyList<ChatTailLine> kept)
    {
        ArgumentNullException.ThrowIfNull(kept);
        if (kept.Count == 0)
        {
            return 0;
        }

        var restored = 0;
        lock (_gate)
        {
            // A line said twice under one origin (a player's line told again) is one line: never a throw that would stop the narrator.
            var own = new Dictionary<string, Kept>(StringComparer.Ordinal);
            foreach (var line in _lines)
            {
                own[line.Origin] = line;
            }

            var merged = ChatTailStore.Merge(_lines.Select(line => new ChatTailLine(line.Origin, line.At, line.Body)), kept, Most);
            _lines.Clear();
            foreach (var line in merged)
            {
                if (own.TryGetValue(line.Origin, out var mine))
                {
                    _lines.Add(mine);
                }
                else if (_read(line.Body, out var said))
                {
                    _lines.Add(new Kept(line.Origin, line.At, said, line.Body));
                    restored++;
                }
            }
        }

        return restored;
    }

    private sealed record Kept(string Origin, DateTimeOffset At, T Line, JsonNode Body);
}
