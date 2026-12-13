using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Tests;

/// <summary>
/// A zone whose work loop is whoever queues its turn: a turn queued while none runs is taken at once, on the queuing thread, before
/// <see cref="Waiting"/> returns; one queued while a turn runs follows it, as on a socket's loop. Between two calls a narrator makes,
/// nothing then runs but what the first call itself queued: an order a socket keeps only by timing is kept or broken on every run.
/// </summary>
/// <param name="deaf">
/// A deaf zone takes no turn when told: what is told waits in its watcher, falling behind as a socket that stopped reading does, until
/// a turn the test runs (<see cref="Turn"/>).
/// </param>
internal sealed class InlineZone(bool deaf = false) : IZoneWatches
{
    private readonly Lock _turns = new();
    private readonly Lock _seen = new();
    private readonly List<JsonArray> _frames = [];
    private Task _last = Task.CompletedTask;

    // Under _seen: done as the next frames are taken.
    private TaskCompletionSource _next = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public WebSocketMessageType PushCodec => WebSocketMessageType.Text;

    /// <summary>Every frame taken so far, in the order its turns ran.</summary>
    public IReadOnlyList<JsonArray> Frames
    {
        get
        {
            lock (_seen)
            {
                return [.. _frames];
            }
        }
    }

    public void Watch(IZoneWatch watch)
    {
    }

    public void Unwatch(string plugin)
    {
    }

    public bool IsWatching(string plugin) => false;

    public IZoneWatch? Watching(string plugin) => null;

    public bool Waiting(IZoneWatch watch)
    {
        if (deaf)
        {
            return true;
        }

        Turn(async () =>
        {
            var frames = await watch.TakeAsync(CancellationToken.None);
            if (frames.Length > 0)
            {
                watch.Queued();
            }

            return frames;
        });
        return true;
    }

    /// <summary>A turn of the loop that is not a watch's, as the zone's 1950 answered: after the turn that runs, if any.</summary>
    public Task Turn(Func<ValueTask<Outgoing[]>> take)
    {
        lock (_turns)
        {
            _last = _last.IsCompleted
                ? TakeAsync(take)
                : _last.ContinueWith(_ => TakeAsync(take), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
            return _last;
        }
    }

    /// <summary>The frames taken so far, once <paramref name="done"/> holds of them.</summary>
    public async Task<IReadOnlyList<JsonArray>> UntilAsync(Func<IReadOnlyList<JsonArray>, bool> done, CancellationToken cancellationToken)
    {
        while (true)
        {
            IReadOnlyList<JsonArray> frames;
            Task next;
            lock (_seen)
            {
                frames = [.. _frames];
                next = _next.Task;
            }

            if (done(frames))
            {
                return frames;
            }

            await next.WaitAsync(cancellationToken);
        }
    }

    /// <summary>The cmd of a frame's body, or -1 when it carries none.</summary>
    public static long Cmd(JsonArray frame) =>
        frame.Count > 1 && frame[1] is JsonObject body && body["cmd"] is JsonValue cmd ? cmd.GetValue<long>() : -1;

    /// <summary>
    /// The words <paramref name="isWords"/> picks came after a table (<paramref name="tableCmd"/>) taken from <paramref name="since"/>
    /// on, never before it: the frames from that table to the words returned.
    /// </summary>
    public static IReadOnlyList<JsonArray> AssertAfterTable(IReadOnlyList<JsonArray> frames, int since, long tableCmd, Func<JsonArray, bool> isWords)
    {
        var all = frames.ToList();
        var words = all.FindIndex(frame => isWords(frame));
        Assert.True(words >= since, "No words taken after the mark.");
        var table = all.FindLastIndex(words, frame => Cmd(frame) == tableCmd);
        Assert.True(table >= since, $"The words came before the table: cmd {string.Join(", ", all.Skip(since).Select(Cmd))}.");
        return all.GetRange(table, words - table + 1);
    }

    /// <summary>
    /// The words <paramref name="isWords"/> picks, told while the zone's first table (<paramref name="tableCmd"/>, frame 0) was read, came
    /// after the NEXT table, never with the first one: the frames from that next table to the words returned.
    /// </summary>
    public static IReadOnlyList<JsonArray> AssertAfterNextTable(IReadOnlyList<JsonArray> frames, long tableCmd, Func<JsonArray, bool> isWords)
    {
        var all = frames.ToList();
        Assert.True(all.Count > 0 && Cmd(all[0]) == tableCmd, $"The held table did not go first: cmd {string.Join(", ", all.Select(Cmd))}.");
        var words = all.FindIndex(frame => isWords(frame));
        Assert.True(words > 0, "No words taken.");
        var tables = all.Take(words).Count(frame => Cmd(frame) == tableCmd);
        Assert.True(tables >= 2, $"The words came before the table read after them: cmd {string.Join(", ", all.Take(words + 1).Select(Cmd))}.");
        var table = all.FindLastIndex(words, frame => Cmd(frame) == tableCmd);
        return all.GetRange(table, words - table + 1);
    }

    private async Task TakeAsync(Func<ValueTask<Outgoing[]>> take)
    {
        var frames = await take();
        if (frames.Length == 0)
        {
            return;
        }

        TaskCompletionSource taken;
        lock (_seen)
        {
            _frames.AddRange(frames.Select(frame => JsonNode.Parse(frame.Bytes)!.AsArray()));
            taken = _next;
            _next = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        taken.SetResult();
    }
}
