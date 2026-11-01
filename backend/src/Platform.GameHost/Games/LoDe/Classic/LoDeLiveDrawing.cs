using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text;
using Games.LoDe;
using Platform.Core.Time;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>The two live feeds, as their pages read them: one connection a region for xskt, one reading at a time for Minh Ngọc.</summary>
internal interface ILoDeLiveFeeds
{
    /// <summary>xskt's messages until its connection ends. Throws when it cannot be read.</summary>
    IAsyncEnumerable<string> XsktAsync(Region region, CancellationToken cancellationToken);

    /// <summary>Minh Ngọc's script as it is now. Throws when it cannot be read.</summary>
    Task<string> MinhNgocAsync(Region region, CancellationToken cancellationToken);
}

/// <summary>The two live feeds over HTTP (docs/THIET-KE-LO-DE.md §5.2): bounded, and under a User-Agent that says who reads.</summary>
internal sealed class LoDeLiveFeeds(IHttpClientFactory clients, TimeProvider time) : ILoDeLiveFeeds
{
    /// <summary>The named HttpClient (LoDeClassicHosting): no timeout of its own, xskt's connection stays open; each reading has its own bound.</summary>
    public const string ClientName = "lode-live-feeds";

    public const string UserAgent = "lode-results/1.0 (+https://varder4.online; shows a draw to its viewers, as one browser would)";

    /// <summary>xskt pings every 15 s: a connection silent for this long is gone.</summary>
    private static readonly TimeSpan SilentFor = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan ScriptWithin = TimeSpan.FromSeconds(8);

    /// <summary>The most bytes of a line of xskt's or of Minh Ngọc's script: a whole region is under 4 KB.</summary>
    private const int MostBytes = 64 * 1024;

    public static Uri XsktOf(Region region) => new($"https://njs.xskt.com.vn/sse?channel={region switch
    {
        Region.North => "XSKTMB",
        Region.Central => "XSKTMT",
        Region.South => "XSKTMN",
        _ => throw new ArgumentOutOfRangeException(nameof(region), region, "Not a region of the lottery."),
    }}");

    public static Uri MinhNgocOf(Region region) => new($"https://server-live20.minhngoc.net.vn/xstt/{region switch
    {
        Region.North => "js_m2.js",
        Region.Central => "js_m3.js",
        Region.South => "js_m1.js",
        _ => throw new ArgumentOutOfRangeException(nameof(region), region, "Not a region of the lottery."),
    }}");

    public async IAsyncEnumerable<string> XsktAsync(Region region, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var silence = new CancellationTokenSource(SilentFor, time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, silence.Token);
        using var request = new HttpRequestMessage(HttpMethod.Get, XsktOf(region));
        using var response = await clients.CreateClient(ClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, bounded.Token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(bounded.Token);
        var line = new StringBuilder();
        var chunk = new byte[4096];
        int read;
        while ((read = await stream.ReadAsync(chunk, bounded.Token)) > 0)
        {
            silence.CancelAfter(SilentFor);
            // ASCII is all a message has that matters: digits, codes and JSON's marks.
            line.Append(Encoding.ASCII.GetString(chunk, 0, read));
            if (line.Length > MostBytes)
            {
                throw new InvalidDataException($"An xskt line over {MostBytes} bytes.");
            }

            int end;
            while ((end = line.ToString().IndexOf('\n', StringComparison.Ordinal)) >= 0)
            {
                var text = line.ToString(0, end).TrimEnd('\r');
                line.Remove(0, end + 1);
                if (text.StartsWith("data:", StringComparison.Ordinal))
                {
                    yield return text["data:".Length..].Trim();
                }
            }
        }
    }

    public async Task<string> MinhNgocAsync(Region region, CancellationToken cancellationToken)
    {
        using var budget = new CancellationTokenSource(ScriptWithin, time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        using var request = new HttpRequestMessage(HttpMethod.Get, MinhNgocOf(region));
        using var response = await clients.CreateClient(ClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, bounded.Token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(bounded.Token);
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await stream.ReadAsync(chunk, bounded.Token)) > 0)
        {
            if (buffer.Length + read > MostBytes)
            {
                throw new InvalidDataException($"A script over {MostBytes} bytes.");
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}

/// <summary>
/// A draw as it happens, for the live box (docs/THIET-KE-LO-DE.md §5.2): while a region is in its reading window AND someone has the
/// live box open, the two live feeds are read as one viewer's browser reads them, and the box shows what both show the same
/// (<see cref="LiveBoard.Of"/>). In memory and for the display only: nothing of this reaches a kept sheet or a ticket; if a feed
/// fails, a station is simply not shown until its whole sheet is kept, as before. A number once shown stays while a feed is away or
/// resets: a board only gives way to one with as many numbers or more.
/// </summary>
internal sealed partial class LoDeLiveDrawing(
    ILoDeLiveFeeds feeds, LoDeClassicOptions options, BusinessCalendar calendar, TimeProvider time, ILogger<LoDeLiveDrawing> logger) : BackgroundService
{
    /// <summary>Minh Ngọc's page reads its script every 5 s at the slowest (<c>delay</c> in the script itself: 5000, or 1500 while it draws).</summary>
    internal TimeSpan ReadEvery { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How soon a region's window, a first viewer or the last one leaving is noticed.</summary>
    internal TimeSpan LookEvery { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>After xskt's connection ends. Its page comes back after 3 s.</summary>
    internal TimeSpan ReconnectAfter { get; init; } = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();

    private int _viewers;

    private DateOnly _day;

    private IReadOnlyDictionary<string, LiveSheet> _xskt = ImmutableDictionary<string, LiveSheet>.Empty;

    private IReadOnlyDictionary<string, LiveSheet> _minhNgoc = ImmutableDictionary<string, LiveSheet>.Empty;

    private ImmutableDictionary<string, LiveBoard> _boards = ImmutableDictionary<string, LiveBoard>.Empty;

    /// <summary>A viewer of the live box, until disposed: the feeds are read only while there is one.</summary>
    public IDisposable Watch()
    {
        Interlocked.Increment(ref _viewers);
        return new Viewer(this);
    }

    /// <summary>What the box shows of <paramref name="day"/>, by station code.</summary>
    public IReadOnlyDictionary<string, LiveBoard> BoardsOf(DateOnly day)
    {
        lock (_gate)
        {
            return day == _day ? _boards : ImmutableDictionary<string, LiveBoard>.Empty;
        }
    }

    internal void TakeXskt(DateOnly day, IReadOnlyDictionary<string, LiveSheet> sheets)
    {
        lock (_gate)
        {
            StartDay(day);
            _xskt = sheets;
            Agree();
        }
    }

    internal void TakeMinhNgoc(DateOnly day, IReadOnlyDictionary<string, LiveSheet> sheets)
    {
        lock (_gate)
        {
            StartDay(day);
            _minhNgoc = sheets;
            Agree();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                if (WantedRegion() is not { } region)
                {
                    await Task.Delay(LookEvery, time, stoppingToken);
                    continue;
                }

                await ReadWhileWantedAsync(region, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stops.
        }
    }

    private Region? WantedRegion()
    {
        if (Volatile.Read(ref _viewers) == 0)
        {
            return null;
        }

        var now = time.GetUtcNow();
        return options.DrawingAt(now, calendar.BusinessDayOf(now), calendar);
    }

    private async Task ReadWhileWantedAsync(Region region, CancellationToken stoppingToken)
    {
        using var reading = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        lock (_gate)
        {
            // Another region's feeds say nothing of this one's.
            _xskt = ImmutableDictionary<string, LiveSheet>.Empty;
            _minhNgoc = ImmutableDictionary<string, LiveSheet>.Empty;
        }

        var xskt = ReadXsktAsync(region, reading.Token);
        var minhNgoc = ReadMinhNgocAsync(region, reading.Token);
        try
        {
            while (WantedRegion() == region)
            {
                await Task.Delay(LookEvery, time, stoppingToken);
            }
        }
        finally
        {
            await reading.CancelAsync();
            await Task.WhenAll(xskt, minhNgoc).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task ReadXsktAsync(Region region, CancellationToken stop)
    {
        var failing = false;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await foreach (var message in feeds.XsktAsync(region, stop))
                {
                    TakeXskt(Today(), XsktLiveReader.Read(region, message));
                    failing = false;
                }
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                if (!failing)
                {
                    Log.FeedUnread(logger, "xskt", region, $"{ex.GetType().Name}: {ex.Message}");
                }

                failing = true;
            }

            await Task.Delay(ReconnectAfter, time, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task ReadMinhNgocAsync(Region region, CancellationToken stop)
    {
        var failing = false;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                TakeMinhNgoc(Today(), MinhNgocLiveReader.Read(region, await feeds.MinhNgocAsync(region, stop)));
                failing = false;
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                if (!failing)
                {
                    Log.FeedUnread(logger, "Minh Ngọc", region, $"{ex.GetType().Name}: {ex.Message}");
                }

                failing = true;
            }

            await Task.Delay(ReadEvery, time, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private DateOnly Today() => calendar.BusinessDayOf(time.GetUtcNow());

    private void StartDay(DateOnly day)
    {
        if (day != _day)
        {
            _day = day;
            _boards = ImmutableDictionary<string, LiveBoard>.Empty;
        }
    }

    private void Agree()
    {
        foreach (var (station, one) in _xskt)
        {
            if (_minhNgoc.TryGetValue(station, out var other)
                && LiveBoard.Of(one, other) is { } board
                && (!_boards.TryGetValue(station, out var shown) || board.Count >= shown.Count))
            {
                _boards = _boards.SetItem(station, board);
            }
        }
    }

    private sealed class Viewer(LoDeLiveDrawing drawing) : IDisposable
    {
        private int _left;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _left, 1) == 0)
            {
                Interlocked.Decrement(ref drawing._viewers);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề live box: {Feed}'s live feed of the {Region} did not read: {Failure}; it is read again, and the box shows the whole sheets meanwhile")]
        public static partial void FeedUnread(ILogger logger, string feed, Region region, string failure);
    }
}
