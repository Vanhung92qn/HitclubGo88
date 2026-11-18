using System.Text.Json.Nodes;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Bots;

namespace Platform.GameHost.Games.Cc30;

/// <summary>
/// The chat lines a cc30 table keeps — a player's and a bot's alike — for a joining client's <c>get-chat-history</c> and, across a
/// deploy, as its room's tail (docs/THIET-KE-QUAN-LY-BOT.md §7.2; owner 2026-11-18, Q1): each line with its origin
/// (<see cref="BotChatTails.NextOrigin"/>) and the database's time, the room tracked by <see cref="BotChatTails"/>, and the last hour's
/// lines read back once at the start (<see cref="RestoreAsync"/>) with the time they were said. A joining client gets the bot settings'
/// <see cref="BotGameSettings.HistoryLines"/> newest lines — every line kept without settings —, the table keeping the more of that and
/// its own count. Thread-safe.
/// </summary>
internal sealed class Cc30ChatKept
{
    private readonly Lock _lock = new();
    private readonly List<KeptLine> _lines = [];
    private readonly short _gameId;
    private readonly string _room;
    private readonly int _kept;
    private readonly Cc30Clock _clock;
    private readonly BotChatTails? _tails;
    private readonly IBotKnobs? _knobs;
    private Task? _restored;

    /// <param name="room">The room's key in the tails: empty for a game of one table, the table's id for a game of many.</param>
    /// <param name="kept">The lines the table keeps without settings (and at least with them).</param>
    public Cc30ChatKept(short gameId, string room, int kept, Cc30Clock clock, BotChatTails? tails, IBotKnobs? knobs)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfLessThan(kept, 1);
        _gameId = gameId;
        _room = room;
        _kept = kept;
        _clock = clock;
        _tails = tails;
        _knobs = knobs;
        tails?.Track(gameId, room, Tail);
    }

    /// <summary>Whether the room's tail has been read back (or there was none to read): its lines are in.</summary>
    public bool Restored => Volatile.Read(ref _restored) is { IsCompleted: true };

    /// <summary>A line said now, kept for the history and the tail.</summary>
    public void Add(JsonObject line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var kept = new KeptLine(line, _tails?.NextOrigin() ?? string.Empty, _clock.Now);
        var capacity = Capacity();
        lock (_lock)
        {
            _lines.Add(kept);
            Trim(capacity);
        }
    }

    /// <summary>The lines a joining client gets, oldest first, each a copy: the settings' count of the newest, or every line kept.</summary>
    public JsonArray History()
    {
        var shown = _knobs?.Now(_gameId)?.HistoryLines is { } lines ? Math.Max(0, (int)lines) : int.MaxValue;
        lock (_lock)
        {
            return [.. _lines.Skip(Math.Max(0, _lines.Count - shown)).Select(line => line.Body.DeepClone())];
        }
    }

    /// <summary>The lines as the room's tail keeps them, oldest first: what <see cref="BotChatTails"/> writes.</summary>
    public IReadOnlyList<ChatTailLine> Tail()
    {
        lock (_lock)
        {
            return [.. _lines.Select(line => new ChatTailLine(line.Origin, line.At, line.Body.DeepClone()))];
        }
    }

    /// <summary>
    /// Reads the room's tail back and puts its lines in with their own time — once: a later call waits for the same read. Never fails: a
    /// read that cannot be made leaves the room as it is (<see cref="BotChatTails.ReadBackAsync"/> says so).
    /// </summary>
    public Task RestoreAsync(CancellationToken cancellationToken)
    {
        TaskCompletionSource? mine = null;
        Task restored;
        lock (_lock)
        {
            if (_restored is null)
            {
                mine = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Volatile.Write(ref _restored, mine.Task);
            }

            restored = _restored!;
        }

        if (mine is not null)
        {
            _ = ReadBackAsync(mine, cancellationToken);
        }

        return restored;
    }

    /// <summary>
    /// Puts <paramref name="lines"/> read back into the room: each line once (by its origin), all by their time — a line said here since
    /// the start comes after them —, the newest kept.
    /// </summary>
    internal void Restore(IReadOnlyList<ChatTailLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var capacity = Capacity();
        lock (_lock)
        {
            var known = _lines.Select(line => line.Origin).Where(origin => origin.Length > 0).ToHashSet(StringComparer.Ordinal);
            List<KeptLine> back = [.. lines
                .Where(line => line.Body is JsonObject && known.Add(line.Origin))
                .Select(line => new KeptLine((JsonObject)line.Body.DeepClone(), line.Origin, line.At))];
            if (back.Count == 0)
            {
                return;
            }

            // OrderBy is stable: lines of the same instant keep their order.
            List<KeptLine> merged = [.. back.Concat(_lines).OrderBy(line => line.At)];
            _lines.Clear();
            _lines.AddRange(merged);
            Trim(capacity);
        }
    }

    private async Task ReadBackAsync(TaskCompletionSource done, CancellationToken cancellationToken)
    {
        try
        {
            if (_tails is not null)
            {
                Restore(await _tails.ReadBackAsync(_gameId, _room, cancellationToken).ConfigureAwait(false));
            }
        }
        catch (OperationCanceledException)
        {
            // The host ends before the read came back: the room goes on without its tail.
        }
        finally
        {
            done.TrySetResult();
        }
    }

    // The lines the table keeps now: its own count, or more where the settings show a joining client more.
    private int Capacity() => Math.Max(_kept, _knobs?.Now(_gameId)?.HistoryLines ?? 0);

    // Under _lock: the oldest lines past the capacity go.
    private void Trim(int capacity)
    {
        if (_lines.Count > capacity)
        {
            _lines.RemoveRange(0, _lines.Count - capacity);
        }
    }

    private sealed record KeptLine(JsonObject Body, string Origin, DateTimeOffset At);
}
