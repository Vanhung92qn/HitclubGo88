using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Games.LoDe;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Time;
using Platform.GameHost.Games.LoDe.Classic;

namespace Platform.GameHost.Tests.LoDe.Classic;

/// <summary>
/// When the live box reads the two feeds (<see cref="LoDeLiveDrawing"/>): only in a region's window and only while someone watches —
/// a viewer's browser, not a crawler — and a feed that fails costs the numbers it would have shown, nothing more.
/// </summary>
public sealed class LoDeLiveDrawingTests
{
    // Saturday 31 October 2026, Asia/Ho_Chi_Minh: the South's window is 16:15-17:00, and the morning is nobody's.
    private static readonly DateOnly Day = new(2026, 10, 31);

    private static readonly DateTimeOffset SouthDrawing = new(2026, 10, 31, 16, 20, 0, TimeSpan.FromHours(7));

    private static readonly DateTimeOffset Morning = new(2026, 10, 31, 9, 0, 0, TimeSpan.FromHours(7));

    private const string XsktMessage = """{"kqxs":"HCM,LA,BP,HG:39725;2|||"}""";

    private const string MinhNgocScript = """kqxs.mn={run:1,tinh:"1,19,21,20",ntime:1,delay:1500,kq:{1:{lv:"10E7",8:"39",7:"725",6:["++++","****","****"],5:"****",4:["*****","*****","*****","*****","*****","*****","*****"],3:["*****","*****"],2:"*****",1:"*****",0:"******"}}};""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task In_a_region_s_window_with_a_viewer_both_feeds_are_read_and_the_box_shows_what_they_share()
    {
        var feeds = new ScriptedFeeds { Script = MinhNgocScript };
        feeds.Say(XsktMessage);
        using var running = await StartAsync(feeds, SouthDrawing);

        using var viewer = running.Drawing.Watch();

        await EventuallyAsync(() => running.Drawing.BoardsOf(Day).ContainsKey("tphcm"));
        Assert.Equal(["39"], running.Drawing.BoardsOf(Day)["tphcm"].NumbersOf(Prize.Eighth));
        Assert.Equal(["725"], running.Drawing.BoardsOf(Day)["tphcm"].NumbersOf(Prize.Seventh));
        Assert.Equal(Region.South, feeds.XsktRegion);
        Assert.Equal(Region.South, feeds.MinhNgocRegion);
    }

    [Fact]
    public async Task Nobody_watching_the_feeds_are_not_read_even_in_a_window_and_they_stop_when_the_last_viewer_leaves()
    {
        var feeds = new ScriptedFeeds { Script = MinhNgocScript };
        using var running = await StartAsync(feeds, SouthDrawing);

        await Task.Delay(TimeSpan.FromMilliseconds(100), Ct);
        Assert.Equal(0, feeds.XsktOpened);
        Assert.Equal(0, feeds.MinhNgocReads);

        var one = running.Drawing.Watch();
        var two = running.Drawing.Watch();
        await EventuallyAsync(() => feeds.MinhNgocReads > 0 && feeds.XsktOpened > 0);
        // One connection for all its viewers.
        Assert.Equal(1, feeds.XsktOpened);

        one.Dispose();
        // Disposed twice, it left once: the other is still watching.
        one.Dispose();
        var reads = feeds.MinhNgocReads;
        await EventuallyAsync(() => feeds.MinhNgocReads > reads);

        two.Dispose();
        await EventuallyAsync(() => feeds.XsktClosed == 1);
        await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);
        reads = feeds.MinhNgocReads;
        await Task.Delay(TimeSpan.FromMilliseconds(100), Ct);
        Assert.Equal(reads, feeds.MinhNgocReads);
    }

    [Fact]
    public async Task Outside_every_window_the_feeds_are_not_read_whoever_watches()
    {
        var feeds = new ScriptedFeeds { Script = MinhNgocScript };
        using var running = await StartAsync(feeds, Morning);

        using var viewer = running.Drawing.Watch();

        await Task.Delay(TimeSpan.FromMilliseconds(150), Ct);
        Assert.Equal(0, feeds.XsktOpened);
        Assert.Equal(0, feeds.MinhNgocReads);
    }

    [Fact]
    public async Task A_feed_that_fails_or_loses_its_shape_shows_nothing_and_is_read_again()
    {
        var feeds = new ScriptedFeeds { Script = "<html>an error page</html>" };
        feeds.Say("not json");
        using var running = await StartAsync(feeds, SouthDrawing);
        using var viewer = running.Drawing.Watch();

        await EventuallyAsync(() => feeds.XsktOpened >= 2 && feeds.MinhNgocReads >= 2);
        Assert.Empty(running.Drawing.BoardsOf(Day));

        // Both come back: the box shows the draw, with no restart.
        feeds.Script = MinhNgocScript;
        feeds.Say(XsktMessage);
        await EventuallyAsync(() => running.Drawing.BoardsOf(Day).ContainsKey("tphcm"));
    }

    private static async Task EventuallyAsync(Func<bool> done)
    {
        var within = System.Diagnostics.Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(within.Elapsed < TimeSpan.FromSeconds(20), "not within 20 s");
            await Task.Delay(TimeSpan.FromMilliseconds(5), Ct);
        }
    }

    private static async Task<Running> StartAsync(ScriptedFeeds feeds, DateTimeOffset now)
    {
        var drawing = new LoDeLiveDrawing(
            feeds,
            LoDeClassicOptions.Production,
            BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId),
            new StoppedClock(now),
            NullLogger<LoDeLiveDrawing>.Instance)
        {
            ReadEvery = TimeSpan.FromMilliseconds(5),
            LookEvery = TimeSpan.FromMilliseconds(5),
            ReconnectAfter = TimeSpan.FromMilliseconds(5),
        };
        await drawing.StartAsync(Ct);
        return new Running(drawing);
    }

    private sealed class Running(LoDeLiveDrawing drawing) : IDisposable
    {
        public LoDeLiveDrawing Drawing { get; } = drawing;

        public void Dispose()
        {
            Drawing.StopAsync(CancellationToken.None).GetAwaiter().GetResult();
            Drawing.Dispose();
        }
    }

    /// <summary>A clock that does not move; its timers are real ones.</summary>
    private sealed class StoppedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>Feeds a test speaks for: xskt's connection stays open and says what it is told, or ends when what it was told does not read.</summary>
    internal sealed class ScriptedFeeds : ILoDeLiveFeeds
    {
        private readonly Channel<string> _messages = Channel.CreateUnbounded<string>();

        private int _xsktOpened;

        private int _xsktClosed;

        private int _minhNgocReads;

        public volatile string Script = """kqxs.mn={run:0,tinh:"1",ntime:1,delay:5001};""";

        public int XsktOpened => Volatile.Read(ref _xsktOpened);

        public int XsktClosed => Volatile.Read(ref _xsktClosed);

        public int MinhNgocReads => Volatile.Read(ref _minhNgocReads);

        public Region? XsktRegion { get; private set; }

        public Region? MinhNgocRegion { get; private set; }

        public void Say(string message) => _messages.Writer.TryWrite(message);

        public async IAsyncEnumerable<string> XsktAsync(Region region, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            XsktRegion = region;
            Interlocked.Increment(ref _xsktOpened);
            try
            {
                await foreach (var message in _messages.Reader.ReadAllAsync(cancellationToken))
                {
                    yield return message;
                }
            }
            finally
            {
                Interlocked.Increment(ref _xsktClosed);
            }
        }

        public Task<string> MinhNgocAsync(Region region, CancellationToken cancellationToken)
        {
            MinhNgocRegion = region;
            Interlocked.Increment(ref _minhNgocReads);
            return Task.FromResult(Script);
        }
    }
}
