using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>
/// The family's watch of one room (<see cref="XocDiaWatcher"/>): frames by the room's version — cut by the snapshot that shows
/// them — and chat lines by their own number, cut by the snapshot that lists them (its <c>cH</c>). A line waits in order with the
/// frames, is kept through a refresh and follows the snapshot, whatever the snapshot's version; only a watch that is behind drops it.
/// </summary>
public sealed class XocDiaWatcherTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_line_waiting_when_the_watch_is_refreshed_follows_its_snapshot()
    {
        var watch = new Watch();
        // Before the first snapshot: it follows it.
        watch.OfferLine(Line("first"));
        Assert.Equal(["snapshot@0", "line:first"], await TakeAsync(watch));

        watch.OfferLine(Line("hi"));
        watch.Stale();
        watch.SnapshotVersion = 5;
        Assert.Equal(["snapshot@5", "line:hi"], await TakeAsync(watch));
        Assert.Empty(watch.Fell);
    }

    [Fact]
    public async Task A_snapshot_cuts_the_frames_it_shows_and_never_a_line_whatever_its_version()
    {
        var watch = new Watch();
        Assert.Equal(["snapshot@0"], await TakeAsync(watch));

        watch.Offer(1, Frame("bet@1"));
        watch.OfferLine(Line("hi"));
        watch.Offer(2, Frame("bet@2"));
        watch.Stale();
        watch.SnapshotVersion = 3;
        Assert.Equal(["snapshot@3", "line:hi"], await TakeAsync(watch));

        // Told after the snapshot's version: it follows.
        watch.Offer(4, Frame("bet@4"));
        Assert.Equal(["bet@4"], await TakeAsync(watch));
    }

    [Fact]
    public async Task A_snapshot_cuts_the_lines_it_lists_and_the_later_ones_follow_it()
    {
        var watch = new Watch();
        // Two lines and a notice said before the first snapshot, which lists the room's chat up to the first.
        watch.OfferLine(Line("listed"), said: 7);
        watch.OfferLine(Line("notice"));
        watch.OfferLine(Line("later"), said: 8);
        watch.SnapshotSaid = 7;
        Assert.Equal(["snapshot@0", "line:notice", "line:later"], await TakeAsync(watch));

        // No refresh: a line's number cuts nothing.
        watch.OfferLine(Line("next"), said: 9);
        Assert.Equal(["line:next"], await TakeAsync(watch));
    }

    [Fact]
    public async Task A_watch_that_is_behind_drops_its_lines_with_its_frames()
    {
        var watch = new Watch();
        Assert.Equal(["snapshot@0"], await TakeAsync(watch));

        // Too much waiting: lines count.
        for (var i = 0; i < XocDiaWatcher.MaxWaitingFrames; i++)
        {
            watch.OfferLine(Line($"n{i}"));
        }

        watch.OfferLine(Line("one too many"));
        watch.SnapshotVersion = 9;
        Assert.Equal(["snapshot@9"], await TakeAsync(watch));
        Assert.Equal(["overflow"], watch.Fell);

        // Its turn not queued: the socket's queue is full.
        watch.Turns = false;
        watch.OfferLine(Line("unheard"));
        watch.Turns = true;
        watch.SnapshotVersion = 10;
        Assert.Equal(["snapshot@10"], await TakeAsync(watch));
        Assert.Equal(["overflow", "queue-full"], watch.Fell);
    }

    [Fact]
    public async Task Without_a_refresh_frames_and_lines_come_in_the_order_told_and_a_line_last_moves_no_version()
    {
        var watch = new Watch();
        Assert.Equal(["snapshot@0"], await TakeAsync(watch));

        watch.Offer(1, Frame("bet@1"));
        watch.Offer(2, Frame("bet@2"));
        watch.OfferLine(Line("hi"));
        Assert.Equal(["bet@1", "bet@2", "line:hi"], await TakeAsync(watch));

        // The zone stands at version 2, the line last taken notwithstanding: a frame of 2 again is shown already.
        watch.Offer(2, Frame("bet@2 again"));
        watch.Offer(3, Frame("bet@3"));
        Assert.Equal(["bet@3"], await TakeAsync(watch));
    }

    private static XocDiaTold Frame(string name) => new([0, name]);

    private static XocDiaTold Line(string text) => new([0, "line:" + text]);

    private static async Task<List<string>> TakeAsync(Watch watch) =>
        [.. (await watch.TakeAsync(Ct)).Select(outgoing => JsonNode.Parse(Encoding.UTF8.GetString(outgoing.Bytes))!.AsArray()[1]!.GetValue<string>())];

    /// <summary>A room's watch as a test drives it: its snapshot named by the version it is read at; its turns queued unless told.</summary>
    private sealed class Watch : XocDiaWatcher
    {
        private readonly Turning _turning;

        public Watch()
            : this(new Turning())
        {
        }

        private Watch(Turning turning)
            : base("test", 42, "watcher", WebSocketMessageType.Text, _ => turning.On) => _turning = turning;

        public long SnapshotVersion { get; set; }

        /// <summary>The number of the last chat line its snapshot lists.</summary>
        public long SnapshotSaid { get; set; }

        public List<string> Fell { get; } = [];

        /// <summary>Whether the socket queues the watch's turns.</summary>
        public bool Turns
        {
            get => _turning.On;
            set => _turning.On = value;
        }

        protected override Task<XocDiaSnapshot> SnapshotAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new XocDiaSnapshot(Frame($"snapshot@{SnapshotVersion}"), SnapshotVersion, SnapshotSaid));

        protected override void FellBehind(string reason) => Fell.Add(reason);

        protected override void SnapshotFailed(Exception exception) => throw new InvalidOperationException("No snapshot fails here.", exception);

        protected override Task PauseAsync(TimeSpan pause) => Task.CompletedTask;

        protected override void Left()
        {
        }

        private sealed class Turning
        {
            public bool On { get; set; } = true;
        }
    }
}
